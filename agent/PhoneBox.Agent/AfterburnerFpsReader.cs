#if WINDOWS
using System.IO.MemoryMappedFiles;

namespace PhoneBox.Agent;

/// <summary>Reads MSI Afterburner's documented MAHM shared-memory framerate source, when it is available.</summary>
internal sealed class AfterburnerFpsReader : IDisposable
{
    private const string MapName = "MAHMSharedMemory";
    private const int Signature = 0x4D41484D; // 'MAHM'
    private const int HeaderMinimumSize = 32;
    private const int EntryMinimumSize = 1324; // five MAX_PATH byte strings and six 32-bit values
    private const int FramerateSourceId = 0x50;
    private const int FramerateValueOffset = 1300;
    private const int GpuIndexOffset = 1316;
    private const int SourceIdOffset = 1320;
    private const int GlobalSourceGpu = -1;

    private MemoryMappedFile? _map;
    private MemoryMappedViewAccessor? _view;

    public ActiveAppFpsInfo? Read()
    {
        try
        {
            if (_view is null && !Connect()) return null;
            var view = _view!;
            if (view.Capacity < HeaderMinimumSize || view.ReadInt32(0) != Signature)
            {
                Disconnect();
                return null;
            }

            var version = view.ReadInt32(4);
            var headerSize = view.ReadInt32(8);
            var count = view.ReadInt32(12);
            var entrySize = view.ReadInt32(16);
            if (version < 0x00020000 || headerSize < HeaderMinimumSize || count is < 0 or > 4096 || entrySize < EntryMinimumSize ||
                (long)headerSize + (long)count * entrySize > view.Capacity)
            {
                Disconnect();
                return null;
            }

            float? fps = null;
            for (var i = 0; i < count; i++)
            {
                var offset = (long)headerSize + (long)i * entrySize;
                if (view.ReadInt32(offset + SourceIdOffset) != FramerateSourceId ||
                    view.ReadInt32(offset + GpuIndexOffset) != GlobalSourceGpu) continue;
                var value = view.ReadSingle(offset + FramerateValueOffset);
                if (float.IsFinite(value) && value is > 0 and <= 1000) fps = value;
                break;
            }

            if (fps is null) return null;
            var app = FrontWindow.CurrentApp()?.Process;
            return new ActiveAppFpsInfo(Math.Round(fps.Value, 1), app);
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
