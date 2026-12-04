/* RAGEFORGE - Shader Presets */

using System.Buffers.Binary;
using System.Text;
using RageForge.Gta6.Names;

namespace RageForge.Gta6.Shaders;

public sealed record ShaderPreset(string RawPath, string Path, string Category, uint PresetHash, string Shader, uint ShaderHash, byte DrawBucket);

public static class ShaderPresets
{
    public static bool Is(ReadOnlySpan<byte> d) => d.Length >= 8 && d.StartsWith("SPS1"u8);

    public static List<ShaderPreset> Parse(ReadOnlySpan<byte> d)
    {
        if (!Is(d)) throw new InvalidDataException("missing SPS1 magic");
        uint count = BinaryPrimitives.ReadUInt32LittleEndian(d[4..]);
        if (count > 100_000) throw new InvalidDataException($"implausible preset count {count}");
        int p = 8;
        var list = new List<ShaderPreset>((int)count);
        string Text(ReadOnlySpan<byte> s, ref int at, uint i)
        {
            if (at >= s.Length) throw new InvalidDataException($"preset {i} truncated at {at}");
            int n = s[at++];
            if (at + n > s.Length) throw new InvalidDataException($"preset {i} string truncated at {at}");
            var bytes = s.Slice(at, n);
            at += n;
            return Encoding.ASCII.GetString(bytes.Length > 0 && bytes[^1] == 0 ? bytes[..^1] : bytes);
        }
        for (uint i = 0; i < count; i++)
        {
            string raw = Text(d, ref p, i);
            string shader = Text(d, ref p, i);
            if (p >= d.Length) throw new InvalidDataException($"preset {i} has no draw bucket");
            byte bucket = d[p++];
            string path = raw.Length > 1 && char.IsAsciiDigit(raw[0]) && char.IsAsciiLetter(raw[1]) ? raw[1..] : raw;
            int slash = path.IndexOf('/');
            string category = slash > 0 ? path[..slash] : "root";
            string stem = path[(path.LastIndexOf('/') + 1)..];
            if (stem.EndsWith(".sps", StringComparison.OrdinalIgnoreCase)) stem = stem[..^4];
            list.Add(new ShaderPreset(raw, path, category, NameDictionary.ExactHash(stem.ToLowerInvariant()), shader, NameDictionary.ExactHash(shader.ToLowerInvariant()), bucket));
        }
        if (p != d.Length) throw new InvalidDataException($"trailing bytes: {p} of {d.Length} read");
        return list;
    }
}
