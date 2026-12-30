using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

/// <summary>
/// Captures a JPEG snapshot of the full physical monitor containing the cursor for the paired browser's
/// live PC view inside the desktop mouse sheet. Uses Per-Monitor DPI awareness so Windows display scaling
/// (125%, 150%, etc.) never crops the screen.
/// </summary>
public static class BrowserScreen
{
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
#if WINDOWS
        var clampW = Math.Clamp(maxWidth, 240, 1920);
        var clampQ = (long)Math.Clamp(quality, 25, 85);
        nint prevDpi = 0;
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

            using var raw = new System.Drawing.Bitmap(b.Width, b.Height, System.Drawing.Imaging.PixelFormat.Format32bppRgb);
            using (var gRaw = System.Drawing.Graphics.FromImage(raw))
                gRaw.CopyFromScreen(b.X, b.Y, 0, 0, new System.Drawing.Size(b.Width, b.Height), System.Drawing.CopyPixelOperation.SourceCopy);

            using var scaled = new System.Drawing.Bitmap(targetW, targetH, System.Drawing.Imaging.PixelFormat.Format24bppRgb);
            using (var g = System.Drawing.Graphics.FromImage(scaled))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.Bilinear;
                g.CompositingQuality = System.Drawing.Drawing2D.CompositingQuality.HighSpeed;
                g.DrawImage(raw, 0, 0, targetW, targetH);

                // Draw a crisp cursor marker so pointer position is clearly visible on the phone
                var cx = (float)((cursor.X - b.X) * (targetW / (double)b.Width));
                var cy = (float)((cursor.Y - b.Y) * (targetH / (double)b.Height));
                if (cx >= 0 && cy >= 0 && cx <= targetW && cy <= targetH)
                {
                    g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                    using var outline = new System.Drawing.Pen(System.Drawing.Color.Black, 3f);
                    using var fill = new System.Drawing.SolidBrush(System.Drawing.Color.FromArgb(117, 234, 214));
                    g.DrawEllipse(outline, cx - 5, cy - 5, 10, 10);
                    g.FillEllipse(fill, cx - 4, cy - 4, 8, 8);
                }
            }

            var codec = System.Drawing.Imaging.ImageCodecInfo.GetImageEncoders()
                .FirstOrDefault(c => c.FormatID == System.Drawing.Imaging.ImageFormat.Jpeg.Guid);
            if (codec is null) return null;
            using var enc = new System.Drawing.Imaging.EncoderParameters(1);
            enc.Param[0] = new System.Drawing.Imaging.EncoderParameter(System.Drawing.Imaging.Encoder.Quality, clampQ);
            using var ms = new MemoryStream();
            scaled.Save(ms, codec, enc);
            return ms.ToArray();
        }
        catch
        {
            return null;
        }
        finally
        {
            if (prevDpi != 0) SetThreadDpiAwarenessContext(prevDpi);
        }
#else
        return null;
#endif
    }
}
