/* RAGEFORGE - Particle Effect Dictionaries */

using System.Numerics;
using System.Text;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.World;

public sealed record KeyframeProperty(int At, uint Id, string? Name, IReadOnlyList<(float Time, Vector4 Value)> Keys)
{
    public Vector4 Sample(float t)
    {
        if (Keys.Count == 0) return default;
        if (t <= Keys[0].Time) return Keys[0].Value;
        for (int i = 1; i < Keys.Count; i++)
            if (t <= Keys[i].Time)
            {
                float span = Keys[i].Time - Keys[i - 1].Time;
                return span <= 1e-9f ? Keys[i].Value : Vector4.Lerp(Keys[i - 1].Value, Keys[i].Value, (t - Keys[i - 1].Time) / span);
            }
        return Keys[^1].Value;
    }
}

public sealed record ParticleEvent(string? Emitter, string? Particle);

public sealed record ParticleEffectRule(string Name, float Unknown18, IReadOnlyList<ParticleEvent> Events, IReadOnlyList<KeyframeProperty> Properties);

public sealed record ParticleEmitterRule(string Name, IReadOnlyList<KeyframeProperty> Properties);

public sealed record ParticleBehaviour(string? Class, IReadOnlyList<KeyframeProperty> Properties);

public sealed record ParticleRule(string Name, int? KeyframeTexture, IReadOnlyList<ParticleBehaviour> Behaviours, IReadOnlyList<(int Slot, ulong Hash)> Textures, int? Frames);

public sealed record ParticleDictionary(string Source, string? Name, IReadOnlyList<string> RuleNames, IReadOnlyList<string> OtherStrings, IReadOnlyList<ParticleEffectRule> Effects,
    IReadOnlyList<ParticleEmitterRule> Emitters, IReadOnlyList<ParticleRule> Particles, IReadOnlyList<Vector4[][]> Keyframes, ulong Bytes);

public static class Particles
{
    public const string KeyframeTexture = "keyframeTexture";
    public const uint AnimateTextureProperty = 0x2946e76f;
    public const int RulesTable = 0x28;
    public const int ParticleKeyframeTexture = 0x388;
    public const int ParticleBehaviours = 0x188;
    public const int ParticleTextureSlots = 0x300;
    public const int ParticleTextureSlotCount = 13;

    public static readonly IReadOnlyList<string> PropertyNames =
    [
        "ptxEffectRule:m_colourTintMinKFP", "ptxEffectRule:m_colourTintMaxKFP", "ptxEffectRule:m_zoomScalarKFP", "ptxEffectRule:m_dataSphereKFP", "ptxEffectRule:m_dataCapsuleKFP",
        "ptxEmitterRule:m_spawnRateOverTimeKFP", "ptxEmitterRule:m_spawnRateOverDistKFP", "ptxEmitterRule:m_particleLifeKFP", "ptxEmitterRule:m_playbackRateScalarKFP",
        "ptxEmitterRule:m_speedScalarKFP", "ptxEmitterRule:m_sizeScalarKFP", "ptxEmitterRule:m_accnScalarKFP", "ptxEmitterRule:m_dampeningScalarKFP",
        "ptxEmitterRule:m_matrixWeightScalarKFP", "ptxEmitterRule:m_inheritVelocityKFP", "ptxu_Acceleration:m_xyzMinKFP", "ptxu_Acceleration:m_xyzMaxKFP",
        "ptxu_Size:m_whdMinKFP", "ptxu_Size:m_whdMaxKFP", "ptxu_Size:m_tblrScalarKFP", "ptxu_Size:m_tblrVelScalarKFP", "ptxu_Colour:m_emissiveIntensityKFP",
        "ptxu_Rotation:m_initialAngleMinKFP", "ptxu_Rotation:m_initialAngleMaxKFP", "ptxu_Rotation:m_angleMinKFP", "ptxu_Rotation:m_angleMaxKFP", "ptxu_Dampening:m_xyzMinKFP",
        "ptxu_Dampening:m_xyzMaxKFP", "ptxu_MatrixWeight:m_mtxWeightKFP", "ptxu_ZCull:m_heightKFP", "ptxu_ZCull:m_fadeDistKFP", "ptxu_AnimateTexture:m_animRateKFP",
        "ptxu_Decal:m_dimensionsKFP", "ptxd_Trail:m_texInfoKFP", "ptxu_Light:m_rgbMinKFP", "ptxu_Light:m_rgbMaxKFP", "ptxu_Light:m_intensityKFP", "ptxu_Light:m_rangeKFP",
        "ptxu_Light:m_coronaRgbMinKFP", "ptxu_Light:m_coronaRgbMaxKFP", "ptxu_Light:m_coronaIntensityKFP", "ptxu_Light:m_coronaSizeKFP", "ptxu_Attractor:m_strengthKFP",
        "ptxu_FogVolume:m_rgbTintMinKFP", "ptxu_FogVolume:m_rgbTintMaxKFP", "ptxu_FogVolume:m_densityRangeKFP", "ptxu_FogVolume:m_rotationMinKFP", "ptxu_FogVolume:m_scaleMinKFP",
        "ptxu_FogVolume:m_scaleMaxKFP", "ptxu_Velocity:m_angleKFP",
    ];

    private static readonly Dictionary<uint, string> Known = PropertyNames.GroupBy(Joaat.Hash).ToDictionary(g => g.Key, g => g.First());

    public static string? PropertyName(uint id) => Known.GetValueOrDefault(id);

    public static List<string> Strings(ReadOnlySpan<byte> sys, int min = 4)
    {
        var result = new List<string>();
        int start = -1;
        for (int i = 0; i < sys.Length; i++)
        {
            byte c = sys[i];
            if (c is >= 0x20 and < 0x7f)
            {
                if (start < 0) start = i;
                continue;
            }
            if (c == 0 && start >= 0 && i - start >= min) result.Add(Encoding.ASCII.GetString(sys[start..i]));
            start = -1;
        }
        return result;
    }

    private static bool RuleLike(string s) =>
        s.Length >= 6 && char.IsAsciiLetter(s[0]) && s.All(c => char.IsAsciiLetterOrDigit(c) || c == '_') && s.Count(c => c == '_') >= 2;

    public static (string? Name, List<string> Rules, List<string> Other) Names(IReadOnlyList<string> strings)
    {
        var candidates = strings.Where(s => RuleLike(s) || s.Length >= 4 && s.Contains('_') && s.All(c => char.IsAsciiLetterLower(c) || char.IsAsciiDigit(c) || c == '_')).Distinct().ToList();
        string? name = candidates
            .Select(s => (Count: candidates.Count(o => o.Length > s.Length + 1 && o.StartsWith(s, StringComparison.Ordinal) && o[s.Length] == '_'), Name: s))
            .Where(x => x.Count > 0).OrderByDescending(x => x.Count).ThenBy(x => x.Name.Length).Select(x => x.Name).FirstOrDefault();
        var rules = new List<string>();
        var other = new List<string>();
        foreach (var s in strings)
        {
            if (s == KeyframeTexture || s == name) continue;
            (RuleLike(s) ? rules : other).Add(s);
        }
        return (name, rules, other);
    }

    public static KeyframeProperty? Property(RageResource r, int q, int at)
    {
        uint id = r.U32(q + 0x30);
        if (id == 0 || r.U32(q + 0x34) != id || r.U64(q + 0x20) != 0 || r.U64(q + 0x28) != 0 || r.U64(q + 0x38) != 0) return null;
        uint c = r.U32(q + 0x18);
        int n = (int)(c & 0xffff), cap = (int)(c >> 16);
        if (n != cap || n > 256) return null;
        var keys = new List<(float, Vector4)>(n);
        if (n > 0)
        {
            if (r.SysOff(r.U64(q + 0x10)) is not { } kp) return null;
            for (int k = 0; k < n; k++)
            {
                int e = kp + 0x20 * k;
                keys.Add((r.F32(e), new Vector4(r.F32(e + 0x10), r.F32(e + 0x14), r.F32(e + 0x18), r.F32(e + 0x1c))));
            }
        }
        return new KeyframeProperty(at, id, PropertyName(id), keys);
    }

    private static List<(uint Hash, int Offset)> Table(RageResource r, int d)
    {
        var result = new List<(uint, int)>();
        int n = (int)(r.U32(d + 0x28) & 0xffff);
        if (r.SysOff(r.U64(d + 0x20)) is not { } ha || r.SysOff(r.U64(d + 0x30)) is not { } pa) return result;
        for (int i = 0; i < Math.Min(n, 4096); i++)
            if (r.SysOff(r.U64(pa + 8 * i)) is { } o) result.Add((r.U32(ha + 4 * i), o));
        return result;
    }

    public static Vector4[][]? KeyframeRows(RageResource r, int tp)
    {
        if (tp + 0x48 > r.Sys.Length || r.Sys[tp + 0x3f] != 10 || r.GfxOff(r.U64(tp + 0x18)) is not { } goff) return null;
        uint w = r.U16(tp + 0x38), h = r.U16(tp + 0x3a);
        if (w is 0 or > 1024 || h is 0 or > 1024) return null;
        var src = r.Gfx.AsSpan(goff);
        byte[] lin;
        if (r.Sys[tp + 0x40] != 0)
        {
            var layout = Gfx10Layout.Create(Swizzle.S4K, w, h, Math.Max(1u, r.Sys[tp + 0x42]), 8) ?? Gfx10Layout.Create(Swizzle.S4K, w, h, 1, 8);
            if (layout is null) return null;
            if ((ulong)src.Length < layout.Total)
            {
                var padded = new byte[layout.Total];
                src.CopyTo(padded);
                lin = layout.UntileSlice(padded, 0, 0);
            }
            else lin = layout.UntileSlice(src, 0, 0);
        }
        else lin = src[..(int)Math.Min(src.Length, w * h * 8)].ToArray();
        if (lin.Length < w * h * 8) return null;
        var rows = new Vector4[h][];
        for (int y = 0; y < h; y++)
        {
            rows[y] = new Vector4[w];
            for (int x = 0; x < w; x++)
            {
                int o = (int)(y * w + x) * 8;
                float H(int k) => (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(lin, o + 2 * k));
                rows[y][x] = new Vector4(H(0), H(1), H(2), H(3));
            }
        }
        return rows;
    }

    public static ParticleDictionary? Read(string source, RageResource r)
    {
        var strings = Strings(r.Sys);
        if (!strings.Contains(KeyframeTexture)) return null;
        var byHash = new Dictionary<uint, string>();
        foreach (var s in strings) byHash.TryAdd(Joaat.Hash(s), s);
        List<(uint, int)> Tab(int k) => r.SysOff(r.U64(RulesTable + 8 * k)) is { } d ? Table(r, d) : [];
        var (effectTable, emitterTable, particleTable) = (Tab(0), Tab(1), Tab(2));
        if (effectTable.Count == 0 && emitterTable.Count == 0 && particleTable.Count == 0) return null;
        string Name(uint h) => byHash.GetValueOrDefault(h) ?? h.ToString("x8");
        var byOffset = new Dictionary<int, string>();
        foreach (var (h, o) in emitterTable.Concat(particleTable)) byOffset.TryAdd(o, Name(h));
        var effects = effectTable.Select(x =>
        {
            var (h, o) = x;
            int n = (int)(r.U32(o + 0x40) & 0xffff);
            var events = new List<ParticleEvent>();
            if (r.SysOff(r.U64(o + 0x38)) is { } ev)
                for (int i = 0; i < Math.Min(n, 256); i++)
                    if (r.SysOff(r.U64(ev + 8 * i)) is { } e)
                    {
                        string? Rule(int k) => r.SysOff(r.U64(e + k)) is { } p ? byOffset.GetValueOrDefault(p) : null;
                        events.Add(new ParticleEvent(Rule(0x50), Rule(0x58)));
                    }
            return new ParticleEffectRule(Name(h), r.F32(o + 0x18), events, [.. Enumerable.Range(0, 5).Select(i => Property(r, o + 0xb8 + 0x40 * i, 0xb8 + 0x40 * i)).OfType<KeyframeProperty>()]);
        }).ToList();
        var emitters = emitterTable.Select(x => new ParticleEmitterRule(Name(x.Item1), [.. Enumerable.Range(0, 10).Select(i => Property(r, x.Item2 + 0x40 + 0x40 * i, 0x40 + 0x40 * i)).OfType<KeyframeProperty>()])).ToList();
        var keyframeOffsets = new List<int>();
        var keyframes = new List<Vector4[][]>();
        var particles = particleTable.Select(x =>
        {
            var (h, o) = x;
            int? texture = null;
            if (r.SysOff(r.U64(o + ParticleKeyframeTexture)) is { } tp)
            {
                int k = keyframeOffsets.IndexOf(tp);
                if (k < 0 && KeyframeRows(r, tp) is { } rows)
                {
                    keyframeOffsets.Add(tp);
                    keyframes.Add(rows);
                    k = keyframes.Count - 1;
                }
                texture = k >= 0 ? k : null;
            }
            int nb = (int)(r.U32(o + ParticleBehaviours + 8) & 0xffff);
            var behaviours = new List<ParticleBehaviour>();
            int? frames = null;
            if (r.SysOff(r.U64(o + ParticleBehaviours)) is { } bl)
                for (int i = 0; i < Math.Min(nb, 64); i++)
                {
                    if (r.SysOff(r.U64(bl + 8 * i)) is not { } b) continue;
                    var props = Enumerable.Range(0, 8).Select(k => Property(r, b + 0x40 * k, 0x40 * k)).OfType<KeyframeProperty>().ToList();
                    if (props.Count > 0) behaviours.Add(new ParticleBehaviour(props.Select(p => p.Name).FirstOrDefault(n => n is not null)?.Split(':')[0], props));
                    if (frames is null && r.U32(b + 0x30) == AnimateTextureProperty && r.U32(b + 0x34) == AnimateTextureProperty && r.U32(b + 0x4c) is var last && last < 4096) frames = (int)last + 1;
                }
            var textures = Enumerable.Range(0, ParticleTextureSlotCount).Select(i => (Slot: ParticleTextureSlots + 8 * i, Hash: r.U64(o + ParticleTextureSlots + 8 * i))).Where(t => t.Hash != 0).ToList();
            return new ParticleRule(Name(h), texture, behaviours, textures, frames);
        }).ToList();
        var (name, rules, other) = Names(strings);
        return new ParticleDictionary(source, name, rules, other, effects, emitters, particles, keyframes, (ulong)(r.Sys.Length + r.Gfx.Length));
    }

    public static List<ParticleDictionary> Load(IReadOnlyList<IndexEntry> index, string gameRoot, IReadOnlyCollection<string>? archives = null)
    {
        var key = Encoding.ASCII.GetBytes(KeyframeTexture + "\0");
        var found = new System.Collections.Concurrent.ConcurrentBag<(string, ulong, ParticleDictionary)>();
        var groups = index.Where(e => e.Kind is ResourceKind.Resource or ResourceKind.RageObj && (archives is null ? e.Archive.Equals("data.rpf", StringComparison.OrdinalIgnoreCase) : archives.Contains(e.Archive, StringComparer.OrdinalIgnoreCase)))
            .GroupBy(e => e.Archive);
        foreach (var g in groups)
        {
            string path = Path.Combine(gameRoot, g.Key);
            Parallel.ForEach(g, () => RageResource.OpenShared(path), (e, _, f) =>
            {
                try
                {
                    var sys = e.Load(f, false);
                    if (sys.Sys.AsSpan().IndexOf(key) < 0) return f;
                    if (Read(e.Display, e.Load(f, true)) is { } d) found.Add((e.Archive, e.Offset, d));
                }
                catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
                {
                }
                return f;
            }, f => f.Dispose());
        }
        return [.. found.OrderBy(x => x.Item1, StringComparer.Ordinal).ThenBy(x => x.Item2).Select(x => x.Item3)];
    }
}
