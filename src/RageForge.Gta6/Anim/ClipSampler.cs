/* RAGEFORGE - Clip Sampler */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Anim;

public sealed record SampledChannel(int Bone, bool Rotation, float[] Times, Vector4[] Values);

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
