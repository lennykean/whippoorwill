using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;
using System.Threading;

using Whippoorwill.Abstractions;

using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.System.Com;
using Windows.Win32.System.Variant;
using Windows.Win32.UI.Accessibility;
using Windows.Win32.UI.WindowsAndMessaging;

namespace Whippoorwill.Win32;

/// <summary>Shares one UI Automation client across inspections.</summary>
internal sealed unsafe class UiaTree
{
    /// <summary>Bounds traversal through nested browser frames.</summary>
    private const int MaxSteps = 32;

    private static readonly UIA_PROPERTY_ID[] Properties =
    [
        UIA_PROPERTY_ID.UIA_NativeWindowHandlePropertyId,
        UIA_PROPERTY_ID.UIA_IsPasswordPropertyId,
        UIA_PROPERTY_ID.UIA_BoundingRectanglePropertyId,
        UIA_PROPERTY_ID.UIA_ControlTypePropertyId,
        UIA_PROPERTY_ID.UIA_NamePropertyId,
        UIA_PROPERTY_ID.UIA_AutomationIdPropertyId,
        UIA_PROPERTY_ID.UIA_IsEnabledPropertyId,
        UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId,
        UIA_PROPERTY_ID.UIA_IsTogglePatternAvailablePropertyId,
        UIA_PROPERTY_ID.UIA_ToggleToggleStatePropertyId,
        UIA_PROPERTY_ID.UIA_SelectionItemIsSelectedPropertyId
    ];

    private readonly Lock _gate = new();
    private Client? _client;

    internal bool CanInvokeWithoutFocus => GetClient()?.CanInvokeWithoutFocus == true;

    /// <summary>Walks controls lazily to avoid materializing long lists.</summary>
    internal IEnumerable<(UiaElement Element, int Depth)> Read(
        nint window,
        int maxDepth,
        bool withValues,
        Action? onNavigationFailure = null)
    {
        if (Find(window, withValues) is not { } root)
        {
            yield break;
        }

        yield return (root, 0);
        var path = new Stack<UiaElement>([root]);
        var isNew = true;
        while (path.TryPeek(out var last))
        {
            UiaElement? found = null;
            if (isNew && path.Count <= maxDepth && !last.IsPassword)
            {
                found = Move(last, NavigateDirection.NavigateDirection_FirstChild, withValues, onNavigationFailure);
            }

            if (found is null)
            {
                path.Pop();
                found = path.Count > 0
                    ? Move(last, NavigateDirection.NavigateDirection_NextSibling, withValues, onNavigationFailure)
                    : null;
            }

            isNew = found is not null;
            if (found is not null)
            {
                yield return (found, path.Count);
                path.Push(found);
            }
        }
    }

    /// <summary>Fetches the visible subtree in one call. The provider may still scan every control.</summary>
    internal IEnumerable<(UiaElement Element, int Depth)> ReadVisible(nint window, int maxDepth)
    {
        IUIAutomationElement* found = null;
        if (GetClient() is { } client)
        {
            _ = client.Automation->ElementFromHandleBuildCache(new HWND(window), client.VisibleTreeRequest, &found);
        }

        return found is null ? [] : ReadCached(new UiaElement(found), 0, maxDepth);
    }

    internal UiaElement? Refresh(UiaElement element)
    {
        IUIAutomationElement* found = null;
        _ = element.Pointer->BuildUpdatedCache(_client!.Request, &found);
        GC.KeepAlive(element);
        return found is null ? null : new UiaElement(found);
    }

    internal bool AreSame(UiaElement one, UiaElement other)
    {
        BOOL same;
        var compared = _client!.Automation->CompareElements(one.Pointer, other.Pointer, &same);
        GC.KeepAlive(one);
        GC.KeepAlive(other);
        return compared.Succeeded && same;
    }

    internal UiaElement? FindDocument(nint window)
    {
        return Read(window, 1, withValues: false)
            .Select(item => item.Element).FirstOrDefault(element => element.Role == "Document");
    }

    /// <summary>Finds the focused control in a browser window, even in the background.</summary>
    internal UiaElement? FindFocused(nint window)
    {
        return Follow(window, null);
    }

    /// <summary>Hit-tests a browser window independently of windows covering it.</summary>
    internal UiaElement? FindAt(nint window, PixelPoint screenPoint)
    {
        return Follow(window, screenPoint);
    }

    /// <summary>Returns associated controls such as an editor's suggestion list.</summary>
    internal List<UiaElement> FindControlledBy(UiaElement element)
    {
        IUIAutomationElementArray* found = null;
        _ = element.Pointer->get_CurrentControllerFor(&found);
        GC.KeepAlive(element);
        return UiaElement.TakeAll(found);
    }

    /// <summary>Checks raw ancestry because a suggestion panel can be absent from the control view.</summary>
    internal bool ControlsSuggestion(UiaElement editor, UiaElement suggestion)
    {
        var panels = FindControlledBy(editor);
        IUIAutomationTreeWalker* walker;
        if (panels.Count == 0 || _client!.Automation->get_RawViewWalker(&walker).Failed || walker is null)
        {
            return false;
        }

        using var scope = new ComScope<IUIAutomationTreeWalker>(walker);
        var current = suggestion;
        for (var depth = 0; depth < MaxSteps; depth++)
        {
            if (panels.Exists(panel => AreSame(panel, current)))
            {
                return true;
            }

            if (current.Window != 0)
            {
                break;
            }

            IUIAutomationElement* parent = null;
            var result = walker->GetParentElementBuildCache(current.Pointer, _client.Request, &parent);
            GC.KeepAlive(current);
            if (result.Failed || parent is null)
            {
                return false;
            }

            current = new UiaElement(parent);
        }

        return false;
    }

    internal IEnumerable<UiaElement> FindPathToWindow(UiaElement start)
    {
        const NavigateDirection up = NavigateDirection.NavigateDirection_Parent;
        for (var current = start; current is not null; current = Move(current, up))
        {
            yield return current;
            if (current.Window != 0)
            {
                yield break;
            }
        }
    }

    internal UiaElement? Move(
        UiaElement element,
        NavigateDirection direction,
        bool withValues = false,
        Action? onNavigationFailure = null)
    {
        var walker = _client!.Walker;
        var from = element.Pointer;
        var request = withValues ? _client.RequestWithValues : _client.Request;
        IUIAutomationElement* found = null;
        var result = direction switch
        {
            NavigateDirection.NavigateDirection_Parent => walker->GetParentElementBuildCache(from, request, &found),
            NavigateDirection.NavigateDirection_NextSibling =>
                walker->GetNextSiblingElementBuildCache(from, request, &found),
            NavigateDirection.NavigateDirection_PreviousSibling =>
                walker->GetPreviousSiblingElementBuildCache(from, request, &found),
            NavigateDirection.NavigateDirection_FirstChild =>
                walker->GetFirstChildElementBuildCache(from, request, &found),
            _ => walker->GetLastChildElementBuildCache(from, request, &found)
        };
        GC.KeepAlive(element);
        if (result.Failed)
        {
            onNavigationFailure?.Invoke();
        }

        return found is null ? null : new UiaElement(found);
    }

    private static IEnumerable<(UiaElement Element, int Depth)> ReadCached(
        UiaElement element,
        int depth,
        int maxDepth)
    {
        yield return (element, depth);
        if (depth >= maxDepth || element.IsPassword)
        {
            yield break;
        }

        foreach (var child in element.GetCachedChildren())
        {
            foreach (var found in ReadCached(child, depth + 1, maxDepth))
            {
                yield return found;
            }
        }
    }

    /// <summary>Follows legacy accessibility links to the focus or hit within a background window.</summary>
    private UiaElement? Follow(nint window, PixelPoint? screenPoint)
    {
        const uint content = unchecked((uint)OBJECT_IDENTIFIER.OBJID_CLIENT);
        if (GetClient() is not { } client ||
            PInvoke.AccessibleObjectFromWindow(new HWND(window), content, IAccessible.IID_Guid, out var root).Failed ||
            root is null)
        {
            return null;
        }

        var current = (IAccessible*)root;
        var childId = 0;
        for (var step = 0; step < MaxSteps; step++)
        {
            VARIANT found = default;
            var result = screenPoint is { } point
                ? current->accHitTest(point.X, point.Y, &found)
                : current->get_accFocus(&found);
            using var scope = *(ComVariant*)&found;
            if (screenPoint is null && (result.Value != 0 ||
                scope.VarType is not (VarEnum.VT_DISPATCH or VarEnum.VT_I4)))
            {
                current->Release();
                return null;
            }

            if (scope.VarType != VarEnum.VT_DISPATCH)
            {
                childId = screenPoint is null ? scope.As<int>() : 0;
                break;
            }

            if (screenPoint is null && step + 1 == MaxSteps)
            {
                current->Release();
                return null;
            }

            var child = found.Anonymous.Anonymous.Anonymous.pdispVal;
            if (child is null || child->QueryInterface(out IAccessible* next).Failed || next is null)
            {
                current->Release();
                return null;
            }

            current->Release();
            current = next;
        }

        IUIAutomationElement* element = null;
        _ = client.Automation->ElementFromIAccessibleBuildCache(current, childId, client.Request, &element);
        current->Release();
        return element is null ? null : new UiaElement(element);
    }

    private UiaElement? Find(nint window, bool withValues)
    {
        if (GetClient() is not { } client)
        {
            return null;
        }

        IUIAutomationElement* found = null;
        var request = withValues ? client.RequestWithValues : client.Request;
        _ = client.Automation->ElementFromHandleBuildCache(new HWND(window), request, &found);
        return found is null ? null : new UiaElement(found);
    }

    /// <summary>Retries client initialization after a transient failure.</summary>
    private Client? GetClient()
    {
        lock (_gate)
        {
            try
            {
                return _client ??= new Client();
            }
            catch (Exception e) when (e is ExternalException or TimeoutException or InvalidOperationException)
            {
                return null;
            }
        }
    }

    private sealed class Client
    {
        internal readonly IUIAutomation* Automation;
        internal readonly IUIAutomationTreeWalker* Walker;

        internal Client()
        {
            PInvoke.CoCreateInstance(typeof(CUIAutomation8).GUID, null, CLSCTX.CLSCTX_INPROC_SERVER, out Automation)
                .ThrowOnFailure();

            // Keep reads available if Windows cannot disable automatic focus for Invoke.
            if (Automation->QueryInterface(out IUIAutomation2* settings).Succeeded)
            {
                using var scope = new ComScope<IUIAutomation2>(settings);
                CanInvokeWithoutFocus = settings->put_AutoSetFocus(false).Succeeded;
            }

            fixed (IUIAutomationTreeWalker** walker = &Walker)
            {
                Automation->get_ControlViewWalker(walker).ThrowOnFailure();
            }

            UIA_PROPERTY_ID[] propertiesWithValues =
            [
                .. Properties,
                UIA_PROPERTY_ID.UIA_IsValuePatternAvailablePropertyId,
                UIA_PROPERTY_ID.UIA_ValueValuePropertyId
            ];
            Request = CreateRequest(Properties);
            RequestWithValues = CreateRequest(propertiesWithValues);
            VisibleTreeRequest = CreateRequest(propertiesWithValues);
            VisibleTreeRequest->put_TreeScope(TreeScope.TreeScope_Subtree).ThrowOnFailure();
            VisibleTreeRequest->put_TreeFilter(CreateFilterForVisibleControls()).ThrowOnFailure();
        }

        internal bool CanInvokeWithoutFocus { get; }

        internal IUIAutomationCacheRequest* Request { get; }

        internal IUIAutomationCacheRequest* RequestWithValues { get; }

        internal IUIAutomationCacheRequest* VisibleTreeRequest { get; }

        private IUIAutomationCondition* CreateCondition(UIA_PROPERTY_ID property, bool expected)
        {
            IUIAutomationCondition* condition;
            var value = ComVariant.Create(expected);
            Automation->CreatePropertyCondition(property, *(VARIANT*)&value, &condition).ThrowOnFailure();
            return condition;
        }

        private IUIAutomationCondition* CreateFilterForVisibleControls()
        {
            IUIAutomationCondition* controls;
            IUIAutomationCondition* both;
            Automation->get_ControlViewCondition(&controls).ThrowOnFailure();
            var visible = CreateCondition(UIA_PROPERTY_ID.UIA_IsOffscreenPropertyId, false);
            Automation->CreateAndCondition(controls, visible, &both).ThrowOnFailure();
            return both;
        }

        private IUIAutomationCacheRequest* CreateRequest(UIA_PROPERTY_ID[] properties)
        {
            IUIAutomationCacheRequest* request;
            Automation->CreateCacheRequest(&request).ThrowOnFailure();
            foreach (var property in properties)
            {
                request->AddProperty(property).ThrowOnFailure();
            }

            return request;
        }
    }
}
