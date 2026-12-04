/* RAGEFORGE - GTA VI Media Exporter */

using RageForge.Core.Audio;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Export;

public sealed record MediaExport(int Written, int Failed);

public static class Gta6MediaExporter
{
    public static MediaExport ExportStoreTextures(TtpfStore store, IEnumerable<TtpfTexture> textures, string outDir, bool dds, Action<string> log, CancellationToken ct = default)
    {
        int written = 0, failed = 0;
        Directory.CreateDirectory(outDir);
        foreach (var t in textures)
        {
            ct.ThrowIfCancellationRequested();
            if (!t.Decodable)
            {
                log($"  ! {t.HashHex}: {t.FormatName} layout not supported");
                failed++;
                continue;
            }
            try
            {
                var image = TtpfDecoder.Decode(store, t);
                File.WriteAllBytes(Path.Combine(outDir, t.HashHex + ".png"), PngWriter.Write(image.Rgba, image.Width, image.Height));
                written++;
                if (!dds) continue;
                if (TtpfDecoder.ReadBlocks(store, t, 0) is { } chain)
                {
                    File.WriteAllBytes(Path.Combine(outDir, t.HashHex + ".dds"), DdsWriter.WriteDxgi(t.DxgiFormat, chain.Width, chain.Height, chain.Levels));
                    written++;
                }
                else
                    log($"  ! {t.HashHex}: {t.FormatName} cannot be written as DDS");
            }
            catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException or ArgumentException or IndexOutOfRangeException)
            {
                log($"  ! {t.HashHex}: {ex.Message}");
                failed++;
            }
        }
        return new MediaExport(written, failed);
    }

    public static MediaExport ExportDictionaryTextures(RageResource resource, string outDir, Action<string> log, CancellationToken ct = default)
    {
        int written = 0, failed = 0;
        Directory.CreateDirectory(outDir);
        foreach (var t in TextureDictionary.Read(resource).Values.OrderBy(t => t.Name, StringComparer.OrdinalIgnoreCase))
        {
            ct.ThrowIfCancellationRequested();
            if (t.Decode() is not { Width: > 0 } image)
            {
                log($"  ! {t.Name}: {TtpfFormats.DxgiName(t.Dxgi)} not decoded");
                failed++;
                continue;
            }
            try
            {
                File.WriteAllBytes(Path.Combine(outDir, GltfWriter.SafeName(t.Name) + ".png"), PngWriter.Write(image.Rgba, image.Width, image.Height));
                written++;
            }
            catch (IOException ex)
            {
                log($"  ! {t.Name}: {ex.Message}");
                failed++;
            }
        }
        return new MediaExport(written, failed);
    }

    public static IReadOnlyList<DecodedAudio> DecodeAudio(byte[] data) => AwcDecoder.Decode(data);

    public static int WriteWav(IReadOnlyList<DecodedAudio> tracks, string stem, string outDir)
    {
        Directory.CreateDirectory(outDir);
        string safe = GltfWriter.SafeName(stem);
        for (int i = 0; i < tracks.Count; i++)
            File.WriteAllBytes(Path.Combine(outDir, tracks.Count == 1 ? $"{safe}.wav" : $"{safe}_{i:D2}.wav"), WavWriter.Write(tracks[i]));
        return tracks.Count;
    }
}
