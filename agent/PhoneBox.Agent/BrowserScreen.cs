using System.Collections.Concurrent;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace PhoneBox.Agent;

/// <summary>
/// Captures fast JPEG snapshots of the full physical monitor containing the cursor for the paired browser's
/// live PC view inside the desktop mouse sheet. Uses Per-Monitor DPI awareness, pooled GDI+ buffers,
/// and fast pixel-hash change detection so streaming over local LAN stays smooth with minimal CPU/bandwidth.
/// </summary>
public static class BrowserScreen
{
    private const long LanTokenTtlMs = 10 * 60_000;
    private const int MaxLanTokens = 32;
    private static readonly ConcurrentDictionary<string, long> LanTokens = new(StringComparer.Ordinal);

    /// <summary>Issues a short-lived direct-LAN WebSocket token for trackpad and screen streaming.</summary>
    public static string IssueLanToken()
    {
        var now = Environment.TickCount64;
        foreach (var kv in LanTokens)
        {
            if (now - kv.Value > LanTokenTtlMs)
                LanTokens.TryRemove(kv.Key, out _);
        }
        while (LanTokens.Count >= MaxLanTokens)
        {
            var oldest = LanTokens.OrderBy(k => k.Value).FirstOrDefault();
            if (oldest.Key is null) break;
            LanTokens.TryRemove(oldest.Key, out _);
        }
        var bytes = RandomNumberGenerator.GetBytes(24);
        var token = Convert.ToBase64String(bytes).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        LanTokens[token] = now;
        return token;
    }

    /// <summary>Validates and refreshes a direct-LAN WebSocket token in constant time.</summary>
    public static bool ValidateLanToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token) || token.Length < 16 || token.Length > 64) return false;
        var now = Environment.TickCount64;
        var given = Encoding.UTF8.GetBytes(token);
        string? matched = null;
        foreach (var kv in LanTokens)
        {
            if (now - kv.Value > LanTokenTtlMs)
            {
                LanTokens.TryRemove(kv.Key, out _);
                continue;
            }
            var candidate = Encoding.UTF8.GetBytes(kv.Key);
            if (candidate.Length == given.Length && CryptographicOperations.FixedTimeEquals(candidate, given))
                matched = kv.Key;
        }
        if (matched is null) return false;
        LanTokens[matched] = now;
        return true;
    }

#if WINDOWS
    private static readonly nint PerMonitorAwareV2 = -4;

    [StructLayout(LayoutKind.Sequential)]
    private struct PointStruct { public int X, Y; }

    [DllImport("user32.dll")]
    private static extern nint SetThreadDpiAwarenessContext(nint context);

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out PointStruct pt);

    private sealed record BoundsBox(DisplayRect Rect);
    private static volatile BoundsBox? _lastBounds;

    private static readonly object CaptureGate = new();
    private static System.Drawing.Bitmap? _rawBitmap;
    private static System.Drawing.Bitmap? _scaledBitmap;
    private static System.Drawing.Graphics? _rawGraphics;
    private static System.Drawing.Graphics? _scaledGraphics;
    private static MemoryStream? _jpegStream;
    private static ImageCodecInfo? _jpegCodec;
    private static System.Drawing.Pen? _cursorOutline;
    private static System.Drawing.SolidBrush? _cursorFill;
    private static byte[] _hashBuf = [];
#endif

    public static (int X, int Y)? MapNormalizedToScreen(double nx, double ny)
    {
#if WINDOWS
        if (!double.IsFinite(nx) || !double.IsFinite(ny)) return null;
        nx = Math.Clamp(nx, 0.0, 1.0);
        ny = Math.Clamp(ny, 0.0, 1.0);
        var b = _lastBounds?.Rect;
        if (b is null || b.Value.Width <= 0 || b.Value.Height <= 0)
        {
            var displays = DisplayLayout.All();
            if (displays.Count > 0) b = displays[0];
            else
            {
                var fallback = System.Windows.Forms.Screen.PrimaryScreen?.Bounds;
                if (fallback is null || fallback.Value.Width <= 0 || fallback.Value.Height <= 0) return null;
                b = new DisplayRect(fallback.Value.X, fallback.Value.Y, fallback.Value.Width, fallback.Value.Height);
            }
        }
        var r = b.Value;
        return (
            r.X + (int)Math.Round(nx * Math.Max(r.Width - 1, 1)),
            r.Y + (int)Math.Round(ny * Math.Max(r.Height - 1, 1))
        );
#else
        return null;
#endif
    }

    public static byte[]? CaptureJpeg(int maxWidth = 960, int quality = 62)
    {
        ulong ignored = 0;
        return CaptureJpegIfChanged(maxWidth, quality, ref ignored, force: true);
    }

    /// <summary>
    /// Captures the active monitor as JPEG, returning <c>null</c> when <paramref name="force"/> is false
    /// and the sampled frame + cursor position hash matches <paramref name="lastHash"/>.
    /// </summary>
    public static byte[]? CaptureJpegIfChanged(int maxWidth, int quality, ref ulong lastHash, bool force = false)
    {
#if WINDOWS
        var clampW = Math.Clamp(maxWidth, 240, 1920);
        var clampQ = (long)Math.Clamp(quality, 25, 85);
        nint prevDpi = 0;
        lock (CaptureGate)
        {
            try
            {
                prevDpi = SetThreadDpiAwarenessContext(PerMonitorAwareV2);
                GetCursorPos(out var cursor);

                var displays = DisplayLayout.All();
                DisplayRect? bounds = null;
                foreach (var d in displays)
                {
                    if (cursor.X >= d.X && cursor.X < d.X + d.Width && cursor.Y >= d.Y && cursor.Y < d.Y + d.Height)
                    {
                        bounds = d;
                        break;
                    }
                }
                bounds ??= displays.Count > 0 ? displays[0] : null;
                if (bounds is null)
                {
                    var fallback = System.Windows.Forms.Screen.PrimaryScreen?.Bounds;
                    if (fallback is null || fallback.Value.Width <= 0 || fallback.Value.Height <= 0) return null;
                    bounds = new DisplayRect(fallback.Value.X, fallback.Value.Y, fallback.Value.Width, fallback.Value.Height);
                }

                var b = bounds.Value;
                if (b.Width <= 0 || b.Height <= 0) return null;
                _lastBounds = new BoundsBox(b);

                var targetW = Math.Min(clampW, b.Width);
                var targetH = Math.Max(1, (int)Math.Round(b.Height * (targetW / (double)b.Width)));

                if (_rawBitmap is null || _rawBitmap.Width != b.Width || _rawBitmap.Height != b.Height)
                {
                    _rawGraphics?.Dispose();
                    _rawBitmap?.Dispose();
                    _rawBitmap = new System.Drawing.Bitmap(b.Width, b.Height, PixelFormat.Format32bppRgb);
                    _rawGraphics = System.Drawing.Graphics.FromImage(_rawBitmap);
                }

                _rawGraphics!.CopyFromScreen(b.X, b.Y, 0, 0, new System.Drawing.Size(b.Width, b.Height), System.Drawing.CopyPixelOperation.SourceCopy);

                if (_scaledBitmap is null || _scaledBitmap.Width != targetW || _scaledBitmap.Height != targetH)
                {
                    _scaledGraphics?.Dispose();
                    _scaledBitmap?.Dispose();
                    _scaledBitmap = new System.Drawing.Bitmap(targetW, targetH, PixelFormat.Format24bppRgb);
                    _scaledGraphics = System.Drawing.Graphics.FromImage(_scaledBitmap);
                }

                var g = _scaledGraphics!;
                g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceCopy;
                g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Low;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighSpeed;
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.None;
                g.DrawImage(_rawBitmap, 0, 0, targetW, targetH);

                var cx = (float)((cursor.X - b.X) * (targetW / (double)b.Width));
                var cy = (float)((cursor.Y - b.Y) * (targetH / (double)b.Height));

                var hash = ComputeFrameHash(_scaledBitmap, (int)Math.Round(cx), (int)Math.Round(cy), targetW, targetH, (int)clampQ);
                if (!force && hash == lastHash) return null;

                if (cx >= 0 && cy >= 0 && cx <= targetW && cy <= targetH)
                {
                    _cursorOutline ??= new System.Drawing.Pen(System.Drawing.Color.Black, 3f);
                    _cursorFill ??= new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(117, 234, 214));
                    g.CompositingMode = System.Drawing.Drawing2D.CompositingMode.SourceOver;
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    g.DrawEllipse(_cursorOutline, cx - 5, cy - 5, 10, 10);
                    g.FillEllipse(_cursorFill, cx - 4, cy - 4, 8, 8);
                }

                _jpegCodec ??= ImageCodecInfo.GetImageEncoders()
                    .FirstOrDefault(c => c.FormatID == ImageFormat.Jpeg.Guid);
                if (_jpegCodec is null) return null;

                using var enc = new EncoderParameters(1);
                enc.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, clampQ);

                _jpegStream ??= new MemoryStream(128 * 1024);
                _jpegStream.SetLength(0);
                _jpegStream.Position = 0;
                _scaledBitmap.Save(_jpegStream, _jpegCodec, enc);
                lastHash = hash;
                return _jpegStream.ToArray();
            }
            catch
            {
                return null;
            }
            finally
            {
                if (prevDpi != 0) SetThreadDpiAwarenessContext(prevDpi);
            }
        }
#else
        return null;
#endif
    }

#if WINDOWS
    private static ulong ComputeFrameHash(System.Drawing.Bitmap bmp, int cx, int cy, int w, int h, int q)
    {
        const ulong offset = 14695981039346656037UL;
        const ulong prime = 1099511628211UL;
        var hash = offset;
        hash = (hash ^ (uint)w) * prime;
        hash = (hash ^ (uint)h) * prime;
        hash = (hash ^ (uint)q) * prime;
        hash = (hash ^ (uint)cx) * prime;
        hash = (hash ^ (uint)cy) * prime;

        var rect = new System.Drawing.Rectangle(0, 0, w, h);
        var data = bmp.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
        try
        {
            var stride = Math.Abs(data.Stride);
            if (_hashBuf.Length < stride) _hashBuf = new byte[stride];
            var rows = Math.Min(24, h);
            var rowStep = Math.Max(1, h / rows);
            var colStep = Math.Max(3, (stride / 32) * 3);
            for (var y = 0; y < h; y += rowStep)
            {
                Marshal.Copy(data.Scan0 + y * data.Stride, _hashBuf, 0, stride);
                for (var x = 0; x + 2 < stride; x += colStep)
                {
                    hash = (hash ^ _hashBuf[x]) * prime;
                    hash = (hash ^ _hashBuf[x + 1]) * prime;
                    hash = (hash ^ _hashBuf[x + 2]) * prime;
                }
            }
        }
        finally
        {
            bmp.UnlockBits(data);
        }
        return hash;
    }
#endif
}
