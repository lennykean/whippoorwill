using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.Graphics.Direct3D;
using Windows.Win32.Graphics.Direct3D11;
using Windows.Win32.Graphics.Dwm;
using Windows.Win32.Graphics.Dxgi;
using Windows.Win32.Graphics.Dxgi.Common;
using Windows.Win32.System.Com;
using Windows.Win32.System.WinRT.Direct3D11;
using Windows.Win32.System.WinRT.Graphics.Capture;

using WinRT;

namespace Whippoorwill.Win32;

internal sealed unsafe class Win32GraphicsCapture : IDisposable
{
    private const int FrameTimeoutMs = 1500;
    private static readonly Guid GraphicsCaptureItemIid = new("79C3F95B-31F7-4EC2-A464-632EF5D30760");

    private readonly Lock _gate = new();
    private ID3D11Device* _d3dDevice;
    private ID3D11DeviceContext* _d3dContext;
    private IDirect3DDevice? _winrtDevice;
    private bool _disposed;

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ResetDeviceLocked();
        }
    }

    internal byte[]? TryCaptureClientBgrx(nint handle, int clientWidth, int clientHeight)
    {
        if (handle == 0 || clientWidth <= 0 || clientHeight <= 0 || !GraphicsCaptureSession.IsSupported())
        {
            return null;
        }

        lock (_gate)
        {
            if (_disposed)
            {
                return null;
            }

            try
            {
                return CaptureLocked(new HWND(handle), clientWidth, clientHeight);
            }
            catch (Exception e) when (e is ExternalException or InvalidOperationException
                or UnauthorizedAccessException or ArgumentException)
            {
                ResetDeviceLocked();
                return null;
            }
        }
    }

    private static GraphicsCaptureItem? TryCreateCaptureItem(HWND hwnd)
    {
        using var factory = ActivationFactory.Get("Windows.Graphics.Capture.GraphicsCaptureItem");
        IGraphicsCaptureItemInterop* interop;
        if (((IUnknown*)factory.ThisPtr)->QueryInterface(out interop).Failed)
        {
            return null;
        }

        using var interopScope = new ComScope<IGraphicsCaptureItemInterop>(interop);
        var iid = GraphicsCaptureItemIid;
        void* item;
        if (interop->CreateForWindow(hwnd, &iid, &item).Failed)
        {
            return null;
        }

        using var itemScope = new ComScope<IUnknown>((IUnknown*)item);
        return GraphicsCaptureItem.FromAbi((nint)item);
    }

    private static (int OffsetX, int OffsetY) ResolveClientOffset(
        HWND hwnd,
        int frameWidth,
        int frameHeight,
        int clientWidth,
        int clientHeight)
    {
        RECT outerRect = default;
        var hasOuter = PInvoke.DwmGetWindowAttribute(
                hwnd,
                DWMWINDOWATTRIBUTE.DWMWA_EXTENDED_FRAME_BOUNDS,
                &outerRect,
                (uint)sizeof(RECT)) == 0 ||
            PInvoke.GetWindowRect(hwnd, out outerRect);

        var clientOrigin = Point.Empty;
        if (!hasOuter || !PInvoke.ClientToScreen(hwnd, ref clientOrigin))
        {
            return (0, 0);
        }

        var offsetX = Math.Clamp(clientOrigin.X - outerRect.left, 0, Math.Max(0, frameWidth - clientWidth));
        var offsetY = Math.Clamp(clientOrigin.Y - outerRect.top, 0, Math.Max(0, frameHeight - clientHeight));
        return (offsetX, offsetY);
    }

    private static ID3D11Texture2D* ExtractTexture(IDirect3DSurface surface)
    {
        var pointer = MarshalInterface<IDirect3DSurface>.FromManaged(surface);
        using var surfaceScope = new ComScope<IUnknown>((IUnknown*)pointer);
        IDirect3DDxgiInterfaceAccess* access;
        surfaceScope.Value->QueryInterface(out access).ThrowOnFailure();
        using var accessScope = new ComScope<IDirect3DDxgiInterfaceAccess>(access);
        var iid = ID3D11Texture2D.IID_Guid;
        void* texture;
        access->GetInterface(&iid, &texture).ThrowOnFailure();
        return (ID3D11Texture2D*)texture;
    }

    private static bool WaitForFrame(Direct3D11CaptureFramePool framePool, GraphicsCaptureSession session)
    {
        // A late callback can signal readiness but must never access the frame pool.
        var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnFrameArrived(Direct3D11CaptureFramePool sender, object args)
        {
            ready.TrySetResult(true);
        }

        framePool.FrameArrived += OnFrameArrived;
        try
        {
            session.StartCapture();
            return ready.Task.Wait(FrameTimeoutMs);
        }
        finally
        {
            framePool.FrameArrived -= OnFrameArrived;
        }
    }

    private static void ConfigureSession(GraphicsCaptureSession session)
    {
        session.IsCursorCaptureEnabled = false;
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 20348))
        {
            return;
        }

        try
        {
            session.IsBorderRequired = false;
        }
        catch (Exception e) when (e is UnauthorizedAccessException or COMException)
        {
            // Windows can require the capture border.
        }
    }

    private static byte[]? ReadMappedRows(D3D11_MAPPED_SUBRESOURCE mapped, int width, int height)
    {
        if (mapped.pData is null || mapped.RowPitch < (long)width * 4 ||
            mapped.RowPitch > int.MaxValue || (long)width * height > Array.MaxLength / 4)
        {
            return null;
        }

        var rowBytes = checked(width * 4);
        var pixels = new byte[checked(rowBytes * height)];
        var src = (byte*)mapped.pData;
        var pitch = (int)mapped.RowPitch;
        fixed (byte* dst = pixels)
        {
            for (var y = 0; y < height; y++)
            {
                Buffer.MemoryCopy(src + ((long)y * pitch), dst + ((long)y * rowBytes), rowBytes, rowBytes);
            }
        }

        return pixels;
    }

    private byte[]? CaptureLocked(HWND hwnd, int clientWidth, int clientHeight)
    {
        if (!EnsureDeviceLocked())
        {
            return null;
        }

        var item = TryCreateCaptureItem(hwnd);
        if (item is null)
        {
            return null;
        }

        var size = item.Size;
        if (size.Width < clientWidth || size.Height < clientHeight)
        {
            return null;
        }

        using var framePool = Direct3D11CaptureFramePool.CreateFreeThreaded(
            _winrtDevice!,
            DirectXPixelFormat.B8G8R8A8UIntNormalized,
            1,
            size);
        using var session = framePool.CreateCaptureSession(item);
        ConfigureSession(session);
        if (!WaitForFrame(framePool, session))
        {
            return null;
        }

        using var frame = framePool.TryGetNextFrame();
        if (frame is null)
        {
            return null;
        }

        var contentSize = frame.ContentSize;
        var availableWidth = Math.Min(size.Width, contentSize.Width);
        var availableHeight = Math.Min(size.Height, contentSize.Height);
        if (availableWidth < clientWidth || availableHeight < clientHeight)
        {
            return null;
        }

        var (offsetX, offsetY) = ResolveClientOffset(
            hwnd,
            availableWidth,
            availableHeight,
            clientWidth,
            clientHeight);
        return CopyRegionToBgrx(frame.Surface, offsetX, offsetY, clientWidth, clientHeight);
    }

    private byte[]? CopyRegionToBgrx(
        IDirect3DSurface surface,
        int offsetX,
        int offsetY,
        int width,
        int height)
    {
        var dimensions = surface.Description;
        if (offsetX < 0 || offsetY < 0 || offsetX + (long)width > dimensions.Width ||
            offsetY + (long)height > dimensions.Height)
        {
            return null;
        }

        using var source = new ComScope<ID3D11Texture2D>(ExtractTexture(surface));
        var desc = new D3D11_TEXTURE2D_DESC
        {
            Width = (uint)width,
            Height = (uint)height,
            MipLevels = 1,
            ArraySize = 1,
            Format = DXGI_FORMAT.DXGI_FORMAT_B8G8R8A8_UNORM,
            SampleDesc = new DXGI_SAMPLE_DESC { Count = 1, Quality = 0 },
            Usage = D3D11_USAGE.D3D11_USAGE_STAGING,
            BindFlags = 0,
            CPUAccessFlags = D3D11_CPU_ACCESS_FLAG.D3D11_CPU_ACCESS_READ,
            MiscFlags = 0
        };

        ID3D11Texture2D* staging;
        _d3dDevice->CreateTexture2D(&desc, null, &staging).ThrowOnFailure();
        using var stagingScope = new ComScope<ID3D11Texture2D>(staging);
        var sourceBox = new D3D11_BOX
        {
            left = (uint)offsetX,
            top = (uint)offsetY,
            front = 0,
            right = (uint)(offsetX + width),
            bottom = (uint)(offsetY + height),
            back = 1
        };
        _d3dContext->CopySubresourceRegion(
            (ID3D11Resource*)staging, 0, 0, 0, 0, (ID3D11Resource*)source.Value, 0, &sourceBox);

        D3D11_MAPPED_SUBRESOURCE mapped;
        _d3dContext->Map((ID3D11Resource*)staging, 0, D3D11_MAP.D3D11_MAP_READ, 0, &mapped).ThrowOnFailure();
        try
        {
            return ReadMappedRows(mapped, width, height);
        }
        finally
        {
            _d3dContext->Unmap((ID3D11Resource*)staging, 0);
        }
    }

    private bool EnsureDeviceLocked()
    {
        if (_winrtDevice is not null)
        {
            return true;
        }

        ID3D11Device* device;
        ID3D11DeviceContext* context;
        if (PInvoke.D3D11CreateDevice(
            null,
            D3D_DRIVER_TYPE.D3D_DRIVER_TYPE_HARDWARE,
            HMODULE.Null,
            D3D11_CREATE_DEVICE_FLAG.D3D11_CREATE_DEVICE_BGRA_SUPPORT,
            null,
            0,
            7,
            &device,
            null,
            &context).Failed)
        {
            return false;
        }

        _d3dDevice = device;
        _d3dContext = context;

        IDXGIDevice* dxgiDevice;
        device->QueryInterface(out dxgiDevice).ThrowOnFailure();
        using var dxgiScope = new ComScope<IDXGIDevice>(dxgiDevice);
        Windows.Win32.System.WinRT.IInspectable* inspectable;
        PInvoke.CreateDirect3D11DeviceFromDXGIDevice(dxgiDevice, &inspectable).ThrowOnFailure();
        using var inspectableScope = new ComScope<IUnknown>((IUnknown*)inspectable);
        _winrtDevice = MarshalInterface<IDirect3DDevice>.FromAbi((nint)inspectable);
        return true;
    }

    private void ResetDeviceLocked()
    {
        _winrtDevice?.Dispose();
        _winrtDevice = null;
        new ComScope<ID3D11DeviceContext>(_d3dContext).Dispose();
        _d3dContext = null;
        new ComScope<ID3D11Device>(_d3dDevice).Dispose();
        _d3dDevice = null;
    }
}
