/* RAGEFORGE - Clip Sampler */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Anim;

public sealed record SampledChannel(int Bone, bool Rotation, float[] Times, Vector4[] Values);

public static class ClipSampler
{
    public static int Coverage(Clip clip, Skeleton skeleton) =>
        clip.Bindings.SelectMany(b => b.Animation.Tracks).Select(t => t.Bone).Distinct().Count(b => skeleton.IndexOf(b) is not null);

    public static List<SampledChannel> Sample(Clip clip, Skeleton skeleton)
    {
        var result = new List<SampledChannel>();
        if (clip.Bindings.Count == 0) return result;
        var binding = clip.Bindings.OrderByDescending(b => b.Animation.FrameCount / Math.Max(b.Animation.Duration, 1e-3f)).First();
        var animation = binding.Animation;
        int frames = animation.Tracks.Count > 0 ? animation.Tracks.Max(t => t.Frames.Length) : 0;
        if (frames == 0) return result;
        float step = frames > 1 ? animation.Duration / (frames - 1) : 0f;
        var picked = new List<int>();
        for (int f = 0; f < frames; f++)
        {
            float t = f * step;
            if (t >= binding.Start - 1e-4f && t <= binding.End + 1e-4f) picked.Add(f);
        }
        if (picked.Count == 0) return result;
        var times = picked.Select(f => (f * step - binding.Start) / binding.Rate + binding.Offset).ToArray();
        foreach (var track in animation.Tracks)
        {
            bool rotation = track.Kind == ClipDictionary.BoneRotation && track.Value == TrackValue.Quaternion;
            bool translation = track.Kind == ClipDictionary.BoneTranslation && track.Value == TrackValue.Vector3;
            if (!rotation && !translation || skeleton.IndexOf(track.Bone) is not { } bone) continue;
            var values = picked.Select(f => f < track.Frames.Length ? new Vector4(track.Frames[f][0], track.Frames[f][1], track.Frames[f][2], track.Frames[f][3]) : Vector4.UnitW).ToArray();
            result.Add(new SampledChannel(bone, rotation, times, values));
        }
        return result;
    }
}
