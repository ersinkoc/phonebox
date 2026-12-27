using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace PhoneBox.Agent;

internal static class WindowsBitmap
{
    internal static string? LastFailure;
    [DllImport("gdi32.dll")]
    private static extern int GetObject(nint h, int c, ref BITMAP pv);
    [DllImport("gdi32.dll")]
    private static extern nint CreateCompatibleDC(nint hdc);
    [DllImport("gdi32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteDC(nint hdc);
    [DllImport("gdi32.dll")]
    private static extern nint SelectObject(nint hdc, nint hgdiobj);
    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(nint hdc, nint hbmp, uint start, uint lines, byte[] bits, ref BITMAPINFOHEADER bmi, uint usage);

    internal static byte[]? BitmapToPng(nint bitmap)
    {
        LastFailure = null;
        var info = new BITMAP();
        if (GetObject(bitmap, Marshal.SizeOf(info), ref info) == 0) { LastFailure = "GetObject"; return null; }
        if (info.width <= 0 || info.height <= 0) { LastFailure = "dimensions"; return null; }
        var dc = CreateCompatibleDC(nint.Zero);
        if (dc == nint.Zero) { LastFailure = "CreateDC"; return null; }
        nint old = 0;
        try
        {
            old = SelectObject(dc, bitmap);
            if (old == nint.Zero) { LastFailure = "SelectObject"; return null; }
            var width = info.width;
            var height = Math.Abs(info.height);
            var stride = (width * 4 + 3) & ~3;
            var pixels = new byte[stride * height];
            var bmi = new BITMAPINFOHEADER
            {
                biSize = 40,
                biWidth = width,
                biHeight = -height,
                biPlanes = 1,
                biBitCount = 32
            };
            if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref bmi, 0) == 0)
            {
                bmi.biHeight = height;
                if (GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref bmi, 0) == 0)
                {
                    LastFailure = "GetDIBitsBottomUp";
                    return null;
                }
                return PngFromBgra(pixels, width, height, stride, true);
            }
            LastFailure = null;
            return PngFromBgra(pixels, width, height, stride, false);
        }
        finally
        {
            if (old != nint.Zero) SelectObject(dc, old);
            DeleteDC(dc);
        }
    }

    internal static Bitmap BitmapFromBgra(byte[] bgra, int width, int height, int stride, bool bottomUp)
    {
        var image = new Bitmap(width, height, PixelFormat.Format32bppPArgb);
        var bits = image.LockBits(new Rectangle(0, 0, width, height), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
        var row = new byte[width * 4];
        try
        {
            for (var y = 0; y < height; y++)
            {
                var sourceY = bottomUp ? height - 1 - y : y;
                Buffer.BlockCopy(bgra, sourceY * stride, row, 0, row.Length);
                Marshal.Copy(row, 0, bits.Scan0 + y * bits.Stride, row.Length);
            }
        }
        finally { image.UnlockBits(bits); }
        return image;
    }

    internal static byte[] PngFromBgra(byte[] bgra, int width, int height, int stride, bool bottomUp)
    {
        using var image = BitmapFromBgra(bgra, width, height, stride, bottomUp);
        using var stream = new MemoryStream();
        image.Save(stream, ImageFormat.Png);
        return stream.ToArray();
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAP
    {
        public int type;
        public int width;
        public int height;
        public int widthBytes;
        public short planes;
        public short bits;
        public nint bitsPointer;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct BITMAPINFOHEADER
    {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
    }
}
