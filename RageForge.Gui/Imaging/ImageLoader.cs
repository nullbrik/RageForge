/* RAGEFORGE - Image Loader */

using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace RageForge.Gui.Imaging;

public static class ImageLoader
{
    public static byte[] LoadRgba(string path, int width, int height)
    {
        using var stream = File.OpenRead(path);
        using var source = new Bitmap(stream);
        using var scaled = source.PixelSize.Width == width && source.PixelSize.Height == height
            ? new Bitmap(File.OpenRead(path))
            : source.CreateScaledBitmap(new PixelSize(width, height), BitmapInterpolationMode.HighQuality);
        var format = scaled.Format ?? PixelFormat.Bgra8888;
        var alpha = scaled.AlphaFormat ?? AlphaFormat.Premul;
        using var target = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), format, alpha);
        var rgba = new byte[width * height * 4];
        using (var fb = target.Lock())
        {
            scaled.CopyPixels(fb);
            for (int y = 0; y < height; y++)
                Marshal.Copy(fb.Address + y * fb.RowBytes, rgba, y * width * 4, width * 4);
        }
        bool bgra = format == PixelFormat.Bgra8888;
        bool premul = alpha == AlphaFormat.Premul;
        for (int i = 0; i < rgba.Length; i += 4)
        {
            if (bgra)
                (rgba[i], rgba[i + 2]) = (rgba[i + 2], rgba[i]);
            byte a = rgba[i + 3];
            if (premul && a is > 0 and < 255)
            {
                rgba[i] = (byte)Math.Min(255, rgba[i] * 255 / a);
                rgba[i + 1] = (byte)Math.Min(255, rgba[i + 1] * 255 / a);
                rgba[i + 2] = (byte)Math.Min(255, rgba[i + 2] * 255 / a);
            }
        }
        return rgba;
    }
}
