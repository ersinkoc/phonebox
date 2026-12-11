#if WINDOWS
using System.IO.MemoryMappedFiles;

namespace PhoneBox.Agent;

/// <summary>Reads the per-process framerate table published by RivaTuner Statistics Server.</summary>
internal sealed class RtssFpsReader : IDisposable
{
    private const string MapName = "RTSSSharedMemoryV2";
    private const int HeaderSize = 72;
    private const int AppPidOffset = 0;
    private const int AppNameOffset = 4;
    private const int AppNameBytes = 260;
    private const int AppFrameTimeOffset = 280;
    private const int MaxFps = 1000;

    private MemoryMappedFile? _map;
    private MemoryMappedViewAccessor? _view;

    public ActiveAppFpsInfo? Read()
    {
        try
        {
            if (_view is null && !Connect()) return null;
            var view = _view!;
            if (view.Capacity < HeaderSize || view.ReadInt32(0) != 0x52545353)
            {
                Disconnect();
                return null;
            }

            var version = view.ReadInt32(4);
            var entrySize = view.ReadInt32(8);
            var entriesOffset = view.ReadInt32(12);
            var entryCount = view.ReadInt32(16);
            var foregroundPid = FrontWindow.CurrentApp()?.Pid ?? 0;
            if (version < 0x00020000 || entrySize < AppFrameTimeOffset + sizeof(int) ||
                entriesOffset < HeaderSize || entryCount is < 0 or > 4096 ||
                (long)entriesOffset + (long)entrySize * entryCount > view.Capacity)
            {
                Disconnect();
                return null;
            }

            if (foregroundPid == 0) return null;
            for (var i = 0; i < entryCount; i++)
            {
                var offset = (long)entriesOffset + (long)i * entrySize;
                if (view.ReadInt32(offset + AppPidOffset) != foregroundPid) continue;

                var frameTimeUs = view.ReadInt32(offset + AppFrameTimeOffset);
                if (frameTimeUs is <= 0 or > 1_000_000) return null;
                var fps = 1_000_000d / frameTimeUs;
                if (!double.IsFinite(fps) || fps is <= 0 or > MaxFps) return null;

                var nameBytes = new byte[AppNameBytes];
                view.ReadArray(offset + AppNameOffset, nameBytes, 0, nameBytes.Length);
                var process = System.Text.Encoding.ASCII.GetString(nameBytes).TrimEnd('\0');
                return new ActiveAppFpsInfo(Math.Round(fps, 1), Path.GetFileNameWithoutExtension(process));
            }
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or ObjectDisposedException)
        {
            Disconnect();
            return null;
        }
    }

    private bool Connect()
    {
        try
        {
            _map = MemoryMappedFile.OpenExisting(MapName, MemoryMappedFileRights.Read);
            _view = _map.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Disconnect();
            return false;
        }
    }

    private void Disconnect()
    {
        _view?.Dispose();
        _view = null;
        _map?.Dispose();
        _map = null;
    }

    public void Dispose() => Disconnect();
}
#endif
