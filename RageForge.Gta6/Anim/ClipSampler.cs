/* RAGEFORGE - Clip Sampler */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Anim;

public sealed record SampledChannel(int Bone, bool Rotation, float[] Times, Vector4[] Values);

public sealed record SampledTrack(uint Bone, uint Kind, TrackValue Value, float[] Times, Vector4[] Values);

public sealed record CameraLens(float? FieldOfView, float? FNumber, float? FocusDistance);

public static class ClipSampler
{
    public const uint CameraTranslation = 0x6ddef121;
    public const uint CameraRotation = 0xd9ad1a74;
    public const uint MoverTranslation = 0x7e58c0a0;
    public const uint MoverRotation = 0x103ca38a;

    public static List<SampledChannel> SampleMover(Clip clip, int bone) =>
        Sample(clip, t => t.Kind == MoverRotation && t.Value == TrackValue.Quaternion ? (bone, true)
            : t.Kind == MoverTranslation && t.Value == TrackValue.Vector3 ? (bone, false) : (null, false));

    public static int Coverage(Clip clip, Skeleton skeleton) =>
        clip.Bindings.SelectMany(b => b.Animation.Tracks).Select(t => t.Bone).Distinct().Count(b => skeleton.IndexOf(b) is not null);

    public static bool IsCamera(Clip clip) =>
        clip.Bindings.SelectMany(b => b.Animation.Tracks).Any(t => t.Kind is CameraTranslation or CameraRotation);

    public static List<SampledChannel> Sample(Clip clip, Skeleton skeleton) =>
        Sample(clip, t => t.Kind == ClipDictionary.BoneRotation && t.Value == TrackValue.Quaternion ? (skeleton.IndexOf(t.Bone), true)
            : t.Kind == ClipDictionary.BoneTranslation && t.Value == TrackValue.Vector3 ? (skeleton.IndexOf(t.Bone), false) : (null, false));

    public static List<SampledChannel> SampleCamera(Clip clip) =>
        Sample(clip, t => t.Kind == CameraRotation && t.Value == TrackValue.Quaternion ? (0, true)
            : t.Kind == CameraTranslation && t.Value == TrackValue.Vector3 ? (0, false) : (null, false));

    public static List<SampledTrack> SampleTracks(Clip clip, Func<AnimTrack, bool> keep)
    {
        var tracks = new Dictionary<(uint, uint), (TrackValue Value, List<float> Times, List<Vector4> Values)>();
        foreach (var group in clip.Bindings.GroupBy(b => b.Offset).OrderBy(g => g.Key))
        {
            var filled = new HashSet<(uint, uint)>();
            foreach (var binding in group.OrderByDescending(b => b.Animation.Tracks.Count))
            {
                var animation = binding.Animation;
                int frames = animation.Tracks.Count > 0 ? animation.Tracks.Max(t => t.Frames.Length) : 0;
                if (frames == 0) continue;
                float step = frames > 1 ? animation.Duration / (frames - 1) : 0f;
                foreach (var track in animation.Tracks)
                {
                    if (!keep(track) || !filled.Add((track.Bone, track.Kind))) continue;
                    if (!tracks.TryGetValue((track.Bone, track.Kind), out var t)) tracks[(track.Bone, track.Kind)] = t = (track.Value, [], []);
                    for (int f = 0; f < track.Frames.Length; f++)
                    {
                        float at = f * step;
                        if (at < binding.Start - 1e-4f || at > binding.End + 1e-4f) continue;
                        float time = (at - binding.Start) / binding.Rate + binding.Offset;
                        if (t.Times.Count > 0 && time <= t.Times[^1] + 1e-5f) continue;
                        t.Times.Add(time);
                        t.Values.Add(new Vector4(track.Frames[f][0], track.Frames[f][1], track.Frames[f][2], track.Frames[f][3]));
                    }
                }
            }
        }
        return [.. tracks.Where(t => t.Value.Times.Count > 0).Select(t => new SampledTrack(t.Key.Item1, t.Key.Item2, t.Value.Value, [.. t.Value.Times], [.. t.Value.Values]))];
    }

    public static List<SampledTrack> SampleLens(Clip clip) =>
        SampleTracks(clip, t => t.Kind is TrackKinds.CameraFieldOfView or TrackKinds.CameraFNumber or TrackKinds.CameraFocusDistance);

    public static List<SampledTrack> SampleScale(Clip clip) =>
        SampleTracks(clip, t => t.Kind == TrackKinds.BoneScale && t.Value == TrackValue.Vector3);

    public static List<SampledTrack> SampleFacial(Clip clip) =>
        SampleTracks(clip, t => t.Kind == TrackKinds.FacialTranslation && t.Value is TrackValue.Float or TrackValue.Vector2);

    public static Vector4 Evaluate(SampledTrack track, float time)
    {
        var times = track.Times;
        if (times.Length == 0) return default;
        if (time <= times[0]) return track.Values[0];
        if (time >= times[^1]) return track.Values[^1];
        int hi = Array.BinarySearch(times, time);
        if (hi >= 0) return track.Values[hi];
        hi = ~hi;
        int lo = hi - 1;
        float k = (time - times[lo]) / MathF.Max(times[hi] - times[lo], 1e-6f);
        if (track.Value != TrackValue.Quaternion) return Vector4.Lerp(track.Values[lo], track.Values[hi], k);
        var a = new Quaternion(track.Values[lo].X, track.Values[lo].Y, track.Values[lo].Z, track.Values[lo].W);
        var b = new Quaternion(track.Values[hi].X, track.Values[hi].Y, track.Values[hi].Z, track.Values[hi].W);
        var q = Quaternion.Normalize(Quaternion.Slerp(a, b, k));
        return new Vector4(q.X, q.Y, q.Z, q.W);
    }

    public static CameraLens? Lens(IReadOnlyList<SampledTrack> lens, float time)
    {
        float? Of(uint kind) => lens.FirstOrDefault(t => t.Kind == kind) is { } t ? Evaluate(t, time).X : null;
        var (fov, f, focus) = (Of(TrackKinds.CameraFieldOfView), Of(TrackKinds.CameraFNumber), Of(TrackKinds.CameraFocusDistance));
        return fov is null && f is null && focus is null ? null : new CameraLens(fov, f, focus);
    }

    public static Dictionary<uint, Vector2> FacialPose(IReadOnlyList<SampledTrack> facial, float time)
    {
        var pose = new Dictionary<uint, Vector2>();
        foreach (var t in facial)
        {
            var v = Evaluate(t, time);
            pose[t.Bone] = new Vector2(v.X, t.Value == TrackValue.Vector2 ? v.Y : 0);
        }
        return pose;
    }

    private static List<SampledChannel> Sample(Clip clip, Func<AnimTrack, (int? Bone, bool Rotation)> target)
    {
        var channels = new Dictionary<(int, bool), (List<float> Times, List<Vector4> Values)>();
        foreach (var group in clip.Bindings.GroupBy(b => b.Offset).OrderBy(g => g.Key))
        {
            var binding = group.OrderByDescending(b => b.Animation.Tracks.Count).First();
            var animation = binding.Animation;
            int frames = animation.Tracks.Count > 0 ? animation.Tracks.Max(t => t.Frames.Length) : 0;
            if (frames == 0) continue;
            float step = frames > 1 ? animation.Duration / (frames - 1) : 0f;
            foreach (var track in animation.Tracks)
            {
                if (target(track) is not ({ } bone, var rotation)) continue;
                if (!channels.TryGetValue((bone, rotation), out var channel)) channels[(bone, rotation)] = channel = ([], []);
                for (int f = 0; f < track.Frames.Length; f++)
                {
                    float t = f * step;
                    if (t < binding.Start - 1e-4f || t > binding.End + 1e-4f) continue;
                    float time = (t - binding.Start) / binding.Rate + binding.Offset;
                    if (channel.Times.Count > 0 && time <= channel.Times[^1] + 1e-5f) continue;
                    channel.Times.Add(time);
                    channel.Values.Add(new Vector4(track.Frames[f][0], track.Frames[f][1], track.Frames[f][2], track.Frames[f][3]));
                }
            }
        }
        return [.. channels.Where(c => c.Value.Times.Count > 0).Select(c => new SampledChannel(c.Key.Item1, c.Key.Item2, [.. c.Value.Times], [.. c.Value.Values]))];
    }
}
