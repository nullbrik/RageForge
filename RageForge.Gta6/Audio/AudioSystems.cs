/* RAGEFORGE - Audio Curves Categories Synths Mixer And Config */

using System.Buffers.Binary;

namespace RageForge.Gta6.Audio;

public sealed record AudioCurve(string Hash, byte Class, string Kind, uint Flags, float MinInput, float MaxInput, float[] Values, float[][] Points, float[][] Controls, (string Key, float Value)[] Keys)
{
    public float? Eval(float x)
    {
        float span = MaxInput - MinInput;
        float T() => MathF.Abs(span) < 1e-12f ? 0f : Math.Clamp((x - MinInput) / span, 0f, 1f);
        switch (Kind)
        {
            case "constant": return Values[0];
            case "linear":
                return MathF.Abs(span) < 1e-12f ? Values[0] : Values[0] + T() * (Values[1] - Values[0]);
            case "piecewise_linear" or "piecewise_bezier":
                if (Points.Length == 0) return null;
                if (x <= Points[0][0]) return Points[0][1];
                for (int i = 0; i + 1 < Points.Length; i++)
                {
                    var a = Points[i];
                    var b = Points[i + 1];
                    if (x > b[0]) continue;
                    float s = b[0] - a[0];
                    float t = MathF.Abs(s) < 1e-12f ? 0f : Math.Clamp((x - a[0]) / s, 0f, 1f);
                    if (Kind == "piecewise_bezier" && i < Controls.Length)
                    {
                        float u = 1 - t;
                        return u * u * a[1] + 2 * u * t * Controls[i][1] + t * t * b[1];
                    }
                    return a[1] + t * (b[1] - a[1]);
                }
                return Points[^1][1];
            case "value_table" or "step":
                if (Values.Length == 0) return null;
                return Values[Math.Min((int)MathF.Round(T() * (Values.Length - 1)), Values.Length - 1)];
            default: return null;
        }
    }
}

public sealed record AudioCategory(string Hash, uint Flags, short VolumeMb, short PitchCents, ushort LowPassHz, ushort HighPassHz, ushort DistanceRolloffPercent, ushort OcclusionPercent, List<string> Children)
{
    public string? Parent { get; set; }
}

public sealed record SynthVariable(string Hash, float Value, float Variance);

public sealed record SynthPreset(string Hash, uint Flags, List<SynthVariable> Variables);

public sealed record SynthAsset(string Hash, uint Flags, uint Outputs, uint Inputs, uint Buffers, byte[] OutputBuffers, int ProgramBytes, uint StateBlocks, float[] Constants, List<(string Hash, float Initial)> Variables);

public sealed record MixOverride(string Target, short VolumeMb, ushort LowPassHz, ushort HighPassHz, short PitchCents, float[] Scalars);

public sealed record MixPatch(string Hash, uint Flags, ushort FadeInMs, ushort FadeOutMs, string Base, List<MixOverride> Categories, List<MixOverride> Submixes);

public sealed record MixBinding(uint Patch, uint Group, string Condition);

public sealed record MixScene(string Hash, uint Flags, uint Enter, uint Exit, List<MixBinding> Primary, uint[] Groups, List<MixBinding> Secondary);

public sealed record MixGroup(string Hash, uint Flags, uint Parent, uint Aux, List<(string, string)> Entries);

public sealed record ConfigEntry(string Kind, string Hash, uint Id, Dictionary<string, object> Values);

public sealed class AudioSystemsDump
{
    public SortedDictionary<string, int> Summary { get; } = new(StringComparer.Ordinal);
    public List<AudioCurve> Curves { get; } = [];
    public List<AudioCategory> Categories { get; } = [];
    public List<string> CategoryRoots { get; } = [];
    public List<SynthPreset> SynthPresets { get; } = [];
    public List<SynthAsset> SynthAssets { get; } = [];
    public List<MixPatch> MixPatches { get; } = [];
    public List<MixScene> MixScenes { get; } = [];
    public List<MixGroup> MixGroups { get; } = [];
    public List<ConfigEntry> Config { get; } = [];

    public void Count(string key, int n = 1) => Summary[key] = Summary.GetValueOrDefault(key) + n;

    public void Add(AudioMetaFile m)
    {
        switch (m.Schema)
        {
            case AudioSchema.Curves: Count("curves_files"); AudioSystems.Curves(m, this); break;
            case AudioSchema.Categories: Count("categories_files"); AudioSystems.Categories(m, this); break;
            case AudioSchema.ModularSynth: Count("modular_synth_files"); AudioSystems.Synth(m, this); break;
            case AudioSchema.Mixer: Count("dynamic_mixer_files"); AudioSystems.Mixer(m, this); break;
            case AudioSchema.Config: Count("config_files"); AudioSystems.Config(m, this); break;
        }
    }
}

public static class AudioSystems
{
    private static uint U32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt32LittleEndian(b[o..]);
    private static ushort U16(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadUInt16LittleEndian(b[o..]);
    private static short I16(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadInt16LittleEndian(b[o..]);
    private static float F32(ReadOnlySpan<byte> b, int o) => BinaryPrimitives.ReadSingleLittleEndian(b[o..]);
    private static string H(uint v) => v.ToString("x8");
    private static int Count4(ReadOnlySpan<byte> d, int at) => (int)Math.Min(U32(d, at), 1 << 20);
    private static float[] Floats(ReadOnlySpan<byte> d, int at, int n)
    {
        var r = new float[n];
        for (int i = 0; i < n; i++) r[i] = F32(d, at + 4 * i);
        return r;
    }
    private static float[][] Pairs(ReadOnlySpan<byte> d, int at, int n)
    {
        var r = new float[n][];
        for (int i = 0; i < n; i++) r[i] = [F32(d, at + 8 * i), F32(d, at + 8 * i + 4)];
        return r;
    }

    public static void Curves(AudioMetaFile m, AudioSystemsDump dump)
    {
        foreach (var o in m.Objects)
        {
            var d = m.Body(o);
            if (d.Length < 8) { dump.Count("curves_failed"); continue; }
            uint flags = U32(d, 1);
            string h = H(o.Hash);
            AudioCurve Make(string kind, float min, float max, float[] values, float[][]? pts = null, float[][]? ctl = null, (string, float)[]? keys = null) =>
                new(h, o.Class, kind, flags, min, max, values, pts ?? [], ctl ?? [], keys ?? []);
            AudioCurve? c = null;
            switch (o.Class)
            {
                case 1 when d.Length == 20: c = Make("linear_rise", F32(d, 8), F32(d, 12), [F32(d, 16)]); break;
                case 2 when d.Length == 32: c = Make("linear", F32(d, 8), F32(d, 12), Floats(d, 16, 4)); break;
                case 3 when d.Length == 32: c = Make("linear_db", 0, 0, Floats(d, 8, 6)); break;
                case 4 when d.Length >= 20 && d.Length == 20 + 8 * Count4(d, 16): c = Make("piecewise_linear", F32(d, 8), F32(d, 12), [], Pairs(d, 20, Count4(d, 16))); break;
                case 5 when d.Length == 20: c = Make("exponential", F32(d, 8), F32(d, 12), [U32(d, 16)]); break;
                case 6 when d.Length >= 20 && d.Length == 20 + 4 * Count4(d, 16): c = Make("value_table", F32(d, 8), F32(d, 12), Floats(d, 20, Count4(d, 16))); break;
                case 7 when d.Length == 24: c = Make("equal_power", F32(d, 8), F32(d, 12), Floats(d, 16, 2)); break;
                case 8 when d.Length == 20: c = Make("decay", F32(d, 8), F32(d, 12), [F32(d, 16)]); break;
                case 10 when d.Length == 36: c = Make("distance_attenuation", 0, 0, Floats(d, 8, 7)); break;
                case 13 when d.Length == 16: c = Make("constant", F32(d, 8), F32(d, 8), [F32(d, 12)]); break;
                case 15 when d.Length >= 20 && d.Length == 20 + 4 * Count4(d, 16): c = Make("step", F32(d, 8), F32(d, 12), Floats(d, 20, Count4(d, 16))); break;
                case 16 when d.Length >= 12 && d.Length == 12 + 8 * Count4(d, 8):
                    {
                        int n = Count4(d, 8);
                        var keys = new (string, float)[n];
                        for (int i = 0; i < n; i++) keys[i] = (H(U32(d, 12 + 8 * i)), F32(d, 16 + 8 * i));
                        c = Make("keyed_table", 0, 0, [], keys: keys);
                        break;
                    }
                case 17 when d.Length >= 24:
                    {
                        int np = Count4(d, 16);
                        long bez = 20 + 8L * np;
                        if (bez + 4 > d.Length) break;
                        int nb = Count4(d, (int)bez);
                        if (d.Length != bez + 4 + 8L * nb) break;
                        c = Make("piecewise_bezier", F32(d, 8), F32(d, 12), [], Pairs(d, 20, np), Pairs(d, (int)bez + 4, nb));
                        break;
                    }
            }
            if (c is null) dump.Count("curves_failed");
            else
            {
                dump.Curves.Add(c);
                dump.Count("curves_decoded");
                dump.Count($"curve_class_{o.Class}");
            }
        }
    }

    public static void Categories(AudioMetaFile m, AudioSystemsDump dump)
    {
        var parentOf = new Dictionary<string, string>();
        var local = new List<AudioCategory>();
        foreach (var o in m.Objects)
        {
            var d = m.Body(o);
            if (o.Class != 0 || d.Length < 78 || d.Length != 78 + 4 * d[77]) { dump.Count("categories_failed"); continue; }
            var children = new List<string>();
            for (int i = 0; i < d[77]; i++)
            {
                string ch = H(U32(d, 78 + 4 * i));
                parentOf[ch] = H(o.Hash);
                children.Add(ch);
            }
            local.Add(new AudioCategory(H(o.Hash), U32(d, 1), I16(d, 8), I16(d, 10), U16(d, 12), U16(d, 14), U16(d, 24), U16(d, 34), children));
        }
        foreach (var c in local)
        {
            if (parentOf.TryGetValue(c.Hash, out var p)) c.Parent = p;
            else dump.CategoryRoots.Add(c.Hash);
        }
        dump.Categories.AddRange(local);
        dump.Count("categories_decoded", local.Count);
    }

    public static void Synth(AudioMetaFile m, AudioSystemsDump dump)
    {
        foreach (var o in m.Objects)
        {
            var d = m.Body(o);
            if (d.Length < 6) { dump.Count("synth_failed"); continue; }
            uint flags = U32(d, 1);
            switch (o.Class)
            {
                case 1:
                    {
                        int n = d[5], end = 6 + 12 * n;
                        if (end > d.Length || d.Length - end > 3) { dump.Count("synth_failed"); break; }
                        var vars = new List<SynthVariable>(n);
                        for (int i = 0; i < n; i++) vars.Add(new SynthVariable(H(U32(d, 6 + 12 * i)), F32(d, 10 + 12 * i), F32(d, 14 + 12 * i)));
                        dump.SynthPresets.Add(new SynthPreset(H(o.Hash), flags, vars));
                        break;
                    }
                case 3:
                    {
                        if (d.Length < 41) { dump.Count("synth_failed"); break; }
                        long program = U32(d, 21);
                        long p = 37 + program;
                        if (p + 4 > d.Length) { dump.Count("synth_failed"); break; }
                        long nc = U32(d, (int)p);
                        p += 4;
                        if (p + 4 * nc + 4 > d.Length) { dump.Count("synth_failed"); break; }
                        var constants = Floats(d, (int)p, (int)nc);
                        p += 4 * nc;
                        long nv = U32(d, (int)p);
                        p += 4;
                        if (p + 8 * nv > d.Length) { dump.Count("synth_failed"); break; }
                        var vars = new List<(string, float)>((int)nv);
                        for (int i = 0; i < nv; i++) vars.Add((H(U32(d, (int)p + 8 * i)), F32(d, (int)p + 8 * i + 4)));
                        dump.SynthAssets.Add(new SynthAsset(H(o.Hash), flags, U32(d, 5), U32(d, 9), U32(d, 13), d.Slice(17, 4).ToArray(), (int)program, U32(d, 25), constants, vars));
                        break;
                    }
                case 2: dump.Count("synth_sample_buffers"); break;
                default: dump.Count("synth_other"); break;
            }
        }
    }

    private static MixOverride? Override(ReadOnlySpan<byte> d, int off, bool hex)
    {
        if (off + 28 > d.Length) return null;
        uint t = U32(d, off);
        return new MixOverride(hex ? H(t) : t.ToString(), I16(d, off + 4), U16(d, off + 6), U16(d, off + 8), I16(d, off + 10), Floats(d, off + 12, 4));
    }

    private static List<MixBinding> Bindings(ReadOnlySpan<byte> d, int at, int n)
    {
        var r = new List<MixBinding>(n);
        for (int i = 0; i < n; i++) r.Add(new MixBinding(U32(d, at + 12 * i), U32(d, at + 12 * i + 4), H(U32(d, at + 12 * i + 8))));
        return r;
    }

    public static void Mixer(AudioMetaFile m, AudioSystemsDump dump)
    {
        foreach (var o in m.Objects)
        {
            var d = m.Body(o);
            if (d.Length < 5) { dump.Count("mix_failed"); continue; }
            uint flags = U32(d, 1);
            switch (o.Class)
            {
                case 1:
                    {
                        if (d.Length < 72) { dump.Count("mix_failed"); break; }
                        int nc = d[70], sub = 71 + 28 * nc;
                        if (sub >= d.Length) { dump.Count("mix_failed"); break; }
                        int ns = d[sub], end = sub + 1 + 28 * ns;
                        if (end > d.Length || d.Length - end > 3) { dump.Count("mix_failed"); break; }
                        var cats = new List<MixOverride>();
                        for (int i = 0; i < nc; i++) if (Override(d, 71 + 28 * i, true) is { } x) cats.Add(x);
                        var subs = new List<MixOverride>();
                        for (int i = 0; i < ns; i++) if (Override(d, sub + 1 + 28 * i, false) is { } x) subs.Add(x);
                        dump.MixPatches.Add(new MixPatch(H(o.Hash), flags, U16(d, 5), U16(d, 7), H(U32(d, 25)), cats, subs));
                        break;
                    }
                case 3:
                    {
                        if (d.Length < 21) { dump.Count("mix_failed"); break; }
                        int n1 = d[18], p = 19 + 12 * n1;
                        if (p + 2 > d.Length) { dump.Count("mix_failed"); break; }
                        var primary = Bindings(d, 19, n1);
                        int ng = d[p++];
                        if (p + 4 * ng + 1 > d.Length) { dump.Count("mix_failed"); break; }
                        var groups = new uint[ng];
                        for (int i = 0; i < ng; i++) groups[i] = U32(d, p + 4 * i);
                        p += 4 * ng;
                        int n2 = d[p++], end = p + 12 * n2;
                        if (end > d.Length || d.Length - end > 3) { dump.Count("mix_failed"); break; }
                        dump.MixScenes.Add(new MixScene(H(o.Hash), flags, U32(d, 9), U32(d, 13), primary, groups, Bindings(d, p, n2)));
                        break;
                    }
                case 13:
                    {
                        if (d.Length < 17) { dump.Count("mix_failed"); break; }
                        long n = U32(d, 13), end = 17 + 8 * n;
                        if (end > d.Length || d.Length - end > 3) { dump.Count("mix_failed"); break; }
                        var entries = new List<(string, string)>((int)n);
                        for (int i = 0; i < n; i++) entries.Add((H(U32(d, 17 + 8 * i)), H(U32(d, 21 + 8 * i))));
                        dump.MixGroups.Add(new MixGroup(H(o.Hash), flags, U32(d, 5), U32(d, 9), entries));
                        break;
                    }
                default: dump.Count($"mix_other_class_{o.Class}"); break;
            }
        }
    }

    public static void Config(AudioMetaFile m, AudioSystemsDump dump)
    {
        if (AudioBankList.Read(m) is { } list) dump.Count("config_bank_list_entries", list.Count);
        foreach (var o in m.Objects)
        {
            var d = m.Body(o);
            if (d.Length < 8) { dump.Count("config_failed"); continue; }
            uint id = (uint)(d[1] | d[2] << 8 | d[3] << 16);
            var a = d.ToArray();
            string h = H(o.Hash);
            ConfigEntry? e = o.Class switch
            {
                2 when d.Length == 12 => new("float_constant", h, id, new() { ["value"] = F32(d, 8) }),
                8 when d.Length == 44 => new("config_pair", h, id, new() { ["hash_a"] = H(U32(d, 20)), ["hash_b"] = H(U32(d, 32)) }),
                13 when d.Length == 48 => new("hash_list", h, id, new() { ["hashes"] = Enumerable.Range(0, (int)Math.Min(U32(d, 8), 8)).Select(i => U32(a, 12 + 4 * i)).Where(x => x != 0xffff_fffe).Select(H).ToArray() }),
                16 when d.Length == 28 => new("submix_route", h, id, new() { ["flags"] = U32(d, 8), ["target_index"] = U32(d, 12), ["aux"] = U32(d, 20) }),
                17 when d.Length == 72 => new("compressor", h, id, new() { ["params"] = Floats(d, 12, 15) }),
                19 when d.Length == 80 => new("eq", h, id, new() { ["params"] = Floats(d, 12, 17) }),
                29 when d.Length == 128 => new("reverb", h, id, new() { ["params"] = Floats(d, 12, 29) }),
                26 when d.Length >= 12 && d.Length == 12 + 8L * U32(d, 8) => new("weighted_table", h, id, new() { ["entries"] = Enumerable.Range(0, (int)U32(d, 8)).Select(i => new object[] { H(U32(a, 12 + 8 * i)), F32(a, 16 + 8 * i) }).ToArray() }),
                _ => null,
            };
            if (e is not null) { dump.Config.Add(e); dump.Count("config_entries"); }
            else if (o.Class == 26) dump.Count("config_failed");
            else if (o.Class != 27) dump.Count($"config_other_class_{o.Class}");
        }
    }
}
