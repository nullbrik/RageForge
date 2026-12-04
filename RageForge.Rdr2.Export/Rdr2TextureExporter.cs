/* RAGEFORGE - RDR2 Texture Exporter */

using RageForge.Gta5.Writers;
using RageForge.Rdr2.Resources;

namespace RageForge.Rdr2.Export;

public static class Rdr2TextureExporter
{
    public static byte[] Dds(Rdr2Texture texture) =>
        DdsWriter.WriteDxgi(texture.Format, texture.Width, texture.Height, texture.Levels());

    public static byte[] Png(Rdr2Texture texture, uint maxSize = 0)
    {
        var image = texture.Decode(maxSize);
        return PngWriter.Write(image.Rgba, image.Width, image.Height);
    }

    public static string SafeName(string name) =>
        string.Join("_", name.Split(Path.GetInvalidFileNameChars(), StringSplitOptions.RemoveEmptyEntries));

    public static (int Written, int Failed) Export(IEnumerable<Rdr2Texture> textures, string outDir, bool png, bool dds, Action<string>? report = null)
    {
        Directory.CreateDirectory(outDir);
        int written = 0, failed = 0;
        foreach (var t in textures)
        {
            var name = SafeName(t.Name);
            try
            {
                if (png && t.Decodable)
                {
                    File.WriteAllBytes(Path.Combine(outDir, name + ".png"), Png(t));
                    written++;
                }
                if (dds || !t.Decodable)
                {
                    File.WriteAllBytes(Path.Combine(outDir, name + ".dds"), Dds(t));
                    written++;
                }
            }
            catch (Exception e) when (e is InvalidDataException or NotSupportedException or ArgumentException or IOException)
            {
                failed++;
                report?.Invoke($"{t.Name}: {e.Message}");
            }
        }
        return (written, failed);
    }
}
