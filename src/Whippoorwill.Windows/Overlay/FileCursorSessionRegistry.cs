using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;

using Whippoorwill.Abstractions;

namespace Whippoorwill.Windows.Overlay;

/// <summary>Coordinates cursor slots across processes, falling back to slot zero without a file.</summary>
internal sealed class FileCursorSessionRegistry : ICursorSessionRegistry
{
    private const int MaxSlots = 16;

    private readonly string _directory;

    public FileCursorSessionRegistry()
        : this(Path.Combine(WhippoorwillPaths.AppDataDirectory, "sessions"))
    {
    }

    internal FileCursorSessionRegistry(string directory)
    {
        _directory = directory;
    }

    public ICursorSessionLease Acquire(string agentName, int preferredSlot)
    {
        foreach (var slot in Enumerable.Range(0, MaxSlots).Prepend(preferredSlot))
        {
            try
            {
                Directory.CreateDirectory(_directory);
                var file = new FileStream(
                    Path.Combine(_directory, $"slot-{slot}.lock"),
                    FileMode.Create,
                    FileAccess.Write,
                    FileShare.Read | FileShare.Delete,
                    bufferSize: 256,
                    FileOptions.DeleteOnClose);
                var record = new SessionRecord(slot, agentName, Environment.ProcessId);
                JsonSerializer.Serialize(file, record, CursorJsonContext.Default.SessionRecord);
                file.Flush();
                return new Lease(this, file, slot, agentName);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // An unavailable cursor badge must not block input.
            }
        }

        return new Lease(this, null, 0, agentName);
    }

    public bool HasOtherProcess()
    {
        return ReadSessions().Exists(session => session.ProcessId != Environment.ProcessId);
    }

    private static SessionRecord? TryRead(string path)
    {
        try
        {
            using var file = new FileStream(
                path,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete);
            return JsonSerializer.Deserialize(file, CursorJsonContext.Default.SessionRecord);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    private static bool IsRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return true;
        }
        catch (ArgumentException)
        {
            return false;
        }
    }

    private List<SessionRecord> ReadSessions()
    {
        try
        {
            return Directory.EnumerateFiles(_directory, "slot-*.lock")
                .Select(TryRead)
                .OfType<SessionRecord>()
                .Where(session => IsRunning(session.ProcessId))
                .OrderBy(session => session.Slot)
                .ToList();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    internal sealed record SessionRecord(int Slot, string AgentName, int ProcessId);

    private sealed class Lease(FileCursorSessionRegistry registry, FileStream? file, int slot, string agentName)
        : ICursorSessionLease
    {
        public int Slot => slot;

        public string? ReadBadge()
        {
            var sessions = registry.ReadSessions();
            if (sessions.Count < 2)
            {
                return null;
            }

            var sameName = sessions.FindAll(session => session.AgentName == agentName);
            return sameName.Count < 2
                ? agentName
                : $"{agentName} ({sameName.FindIndex(session => session.Slot == slot) + 1})";
        }

        public void Dispose()
        {
            file?.Dispose();
        }
    }
}
