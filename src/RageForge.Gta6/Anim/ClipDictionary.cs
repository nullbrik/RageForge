/* RAGEFORGE - Clip Dictionary */

using System.Text;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.Anim;

public enum TrackValue : byte
{
    Quaternion,
    Vector3,
    Vector2,
    Float,
}

public sealed record AnimTrack(uint Bone, uint Kind, TrackValue Value, float[][] Frames);

public sealed record Animation(uint Hash, string Name, int FrameCount, float Duration, IReadOnlyList<AnimTrack> Tracks);

public sealed record ClipBinding(Animation Animation, float Start, float End, float Rate, float Offset);

public sealed record PendingWindow(uint Animation, float Start, float End, float Rate, float Offset);

public sealed record Clip(uint Hash, string Name, float Duration, IReadOnlyList<ClipBinding> Bindings, IReadOnlyList<PendingWindow> Pending);

public sealed class ClipDictionary
{
    public const uint BoneRotation = 0x98e1750c;
    public const uint BoneTranslation = 0xf791a95f;

    public required string Name { get; init; }
    public required IReadOnlyList<Animation> Animations { get; init; }
    public required IReadOnlyList<Clip> Clips { get; init; }

    public static bool Probe(RageResource r) =>
        r.Sys.Length > 0x88 && r.SysOff(r.U64(0x08)) is not null && r.SysOff(r.U64(0x48)) is not null && Text(r, 0x38) is { Length: > 0 and < 256 }
        && Zero(r, 0x10, 0x38);

    public ClipDictionary Join(IEnumerable<ClipDictionary> parts)
    {
        var byHash = new Dictionary<uint, Animation>();
        foreach (var a in Animations.Concat(parts.SelectMany(p => p.Animations)))
            byHash.TryAdd(a.Hash, a);
        var clips = Clips.Select(c =>
        {
            var bindings = c.Bindings.ToList();
            var left = new List<PendingWindow>();
            foreach (var w in c.Pending)
                if (byHash.TryGetValue(w.Animation, out var a)) bindings.Add(new ClipBinding(a, w.Start, w.End, w.Rate, w.Offset));
                else left.Add(w);
            return c with { Bindings = [.. bindings.OrderBy(b => b.Offset)], Pending = left };
        }).ToList();
        return new ClipDictionary { Name = Name, Animations = [.. byHash.Values], Clips = clips };
    }

    public static string? NameOf(RageResource r) => Probe(r) ? Text(r, 0x38) : null;

    public static List<uint> AnimationKeys(RageResource r)
    {
        var keys = new List<uint>();
        if (Probe(r) && r.SysOff(r.U64(0x48)) is { } buckets)
            foreach (var (key, at) in Map(r, buckets, r.U16(0x50)))
                if (Text(r, at + 0x30) is { } n && n.EndsWith(".anim", StringComparison.OrdinalIgnoreCase)) keys.Add(key);
        return keys;
    }

    private static bool Zero(RageResource r, int from, int to)
    {
        for (int o = from; o < to; o++)
            if (r.Sys[o] != 0) return false;
        return true;
    }

    private static string? Text(RageResource r, int field)
    {
        if (r.SysOff(r.U64(field)) is not { } at) return null;
        int end = at;
        while (end < r.Sys.Length && r.Sys[end] != 0 && end - at < 512) end++;
        return end < r.Sys.Length ? Encoding.UTF8.GetString(r.Sys, at, end - at) : null;
    }

    private static IEnumerable<(uint Key, int Value)> Map(RageResource r, int buckets, int count)
    {
        for (int b = 0; b < count; b++)
        {
            var node = r.SysOff(r.U64(buckets + 8 * b));
            for (int guard = 0; node is { } n && n + 24 <= r.Sys.Length && guard < 4096; guard++)
            {
                if (r.SysOff(r.U64(n + 8)) is { } value) yield return (r.U32(n), value);
                node = r.SysOff(r.U64(n + 16));
            }
        }
    }

    public static ClipDictionary? Parse(RageResource r)
    {
        if (!Probe(r)) return null;
        var animations = new List<Animation>();
        var byOffset = new Dictionary<int, Animation>();
        if (r.SysOff(r.U64(0x70)) is { } dictionaries)
            for (int i = 0; i < r.U16(0x78); i++)
            {
                if (r.SysOff(r.U64(dictionaries + 16 * i)) is not { } d || r.SysOff(r.U64(d + 0x48)) is not { } buckets) continue;
                foreach (var (key, at) in Map(r, buckets, r.U16(d + 0x50)))
                    if (ReadAnimation(r, at, key) is { } a)
                    {
                        byOffset[at] = a;
                        animations.Add(a);
                    }
            }
        var clips = new List<Clip>();
        if (r.SysOff(r.U64(0x48)) is { } clipBuckets)
            foreach (var (key, at) in Map(r, clipBuckets, r.U16(0x50)))
            {
                if (Text(r, at + 0x30) is { } animName && animName.EndsWith(".anim", StringComparison.OrdinalIgnoreCase))
                {
                    if (!byOffset.ContainsKey(at) && ReadAnimation(r, at, key) is { } a)
                    {
                        byOffset[at] = a;
                        animations.Add(a);
                    }
                    continue;
                }
                if (r.U32(at + 0x10) != 1) continue;
                var bindings = new List<ClipBinding>();
                var pending = new List<PendingWindow>();
                float duration = r.F32(at + 0x78);
                Animation? Resolve(int target)
                {
                    if (byOffset.TryGetValue(target, out var known)) return known;
                    if (ReadAnimation(r, target, 0) is not { } loaded) return null;
                    byOffset[target] = loaded;
                    animations.Add(loaded);
                    return loaded;
                }
                static float Rate(float rate) => MathF.Abs(rate) > 1e-6f ? rate : 1f;
                if (r.SysOff(r.U64(at + 0x68)) is { } holder)
                {
                    if (byOffset.TryGetValue(holder, out var single))
                    {
                        {
                            float start = r.F32(at + 0x90), end = r.F32(at + 0x94), rate = Rate(r.F32(at + 0x98));
                            if (duration <= 0) duration = (end - start) / rate;
                            bindings.Add(new ClipBinding(single, start, end, rate, 0));
                        }
                    }
                    else
                    {
                        float offset = 0;
                        for (int s = 0; s < r.U16(at + 0x70); s++)
                        {
                            int section = holder + 0x18 * s;
                            if (r.SysOff(r.U64(section)) is not { } windows) break;
                            for (int k = 0; k < r.U16(section + 8); k++)
                            {
                                int window = windows + 0x38 * k;
                                float start = r.F32(window + 0x28), end = r.F32(window + 0x2c), rate = Rate(r.F32(window + 0x30));
                                if (r.SysOff(r.U64(window)) is { } target && Resolve(target) is { } animation)
                                    bindings.Add(new ClipBinding(animation, start, end, rate, offset));
                                else if (r.U32(window + 8) is var animationKey and not 0)
                                    pending.Add(new PendingWindow(animationKey, start, end, rate, offset));
                            }
                            offset += r.F32(section + 0x10);
                        }
                    }
                }
                string name = Text(r, at + 0x28) is { } n ? Path.GetFileNameWithoutExtension(n.Replace("pack:/", "")) : $"clip_{key:x8}";
                clips.Add(new Clip(key, name, duration, bindings, pending));
            }
        return new ClipDictionary { Name = Text(r, 0x38) ?? "", Animations = animations, Clips = clips };
    }

    private static (byte[] Page, int Offset) Locate(RageResource r, ulong pointer)
    {
        if (r.SysOff(pointer) is { } inSys) return (r.Sys, inSys);
        if (r.GfxOff(pointer) is { } inGfx) return (r.Gfx, inGfx);
        long beyond = (long)(pointer - 0x5000_0000) - r.Sys.Length;
        return pointer >> 28 == 5 && beyond >= 0 && beyond < r.Gfx.Length ? (r.Gfx, (int)beyond) : (r.Sys, -1);
    }

    private static Animation? ReadAnimation(RageResource r, int at, uint key)
    {
        int frames = r.U16(at + 0x24);
        float duration = r.F32(at + 0x28);
        string name = Text(r, at + 0x30) ?? $"anim_{key:x8}";
        if (r.SysOff(r.U64(at + 0x50)) is not { } blocks || r.SysOff(r.U64(at + 0x60)) is not { } trackTable)
            return new Animation(key, name, 0, duration, []);
        int blockCount = r.U16(at + 0x58), trackCount = r.U16(at + 0x68);
        if (trackCount > 4096 || trackTable + 12L * trackCount > r.Sys.Length) return null;
        var tracks = new (uint Bone, uint Kind, TrackValue Value, List<float[]> Frames)[trackCount];
        for (int t = 0; t < trackCount; t++)
        {
            int p = trackTable + 12 * t;
            var value = r.U32(p + 8) switch { 0 => TrackValue.Quaternion, 2 => TrackValue.Vector3, 3 => TrackValue.Vector2, _ => TrackValue.Float };
            tracks[t] = (r.U32(p), r.U32(p + 4), value, new List<float[]>(frames));
        }
        for (int k = 0; k < blockCount; k++)
        {
            ulong pointer = r.U64(blocks + 8 * k);
            var (page, block) = Locate(r, pointer);
            if (SequenceBlock.Decode(page, block, trackCount) is not { } decoded) return null;
            for (int f = k == 0 ? 0 : 1; f < decoded.Frames; f++)
                for (int t = 0; t < trackCount; t++)
                {
                    float Slot(int i, float fallback) => 4 * t + i < decoded.Slots.Length ? decoded.Slots[4 * t + i][f] : fallback;
                    tracks[t].Frames.Add([Slot(0, 0), Slot(1, 0), Slot(2, 0), Slot(3, tracks[t].Value == TrackValue.Quaternion ? 1 : 0)]);
                }
        }
        return new Animation(key, name, frames, duration, [.. tracks.Select(t => new AnimTrack(t.Bone, t.Kind, t.Value, [.. t.Frames]))]);
    }
}
