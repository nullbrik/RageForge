/* RAGEFORGE - GTA VI Animation Adapter */

using RageForge.Gta6.Anim;
using RageForge.Rage.Animation;
using GameAnimation = RageForge.Gta6.Anim.Animation;
using GameClip = RageForge.Gta6.Anim.Clip;
using GameTrackValue = RageForge.Gta6.Anim.TrackValue;
using SharedClip = RageForge.Rage.Animation.Clip;
using SharedTrackValue = RageForge.Rage.Animation.TrackValue;

namespace RageForge.Gta6.Adapters;

public sealed class Gta6ClipDictionary : IClipDictionary
{
    public Gta6ClipDictionary(ClipDictionary dictionary)
    {
        Inner = dictionary;
        var animations = new Dictionary<GameAnimation, ClipAnimation>(ReferenceEqualityComparer.Instance);
        ClipAnimation Shared(GameAnimation a)
        {
            if (!animations.TryGetValue(a, out var shared))
                animations[a] = shared = ToAnimation(a);
            return shared;
        }
        Clips = dictionary.Clips.Select(c => ToClip(c, Shared)).ToList();
    }

    public ClipDictionary Inner { get; }
    public string Name => Inner.Name;
    public IReadOnlyList<SharedClip> Clips { get; }

    public static SharedClip ToClip(GameClip clip, Func<GameAnimation, ClipAnimation>? animation = null)
    {
        animation ??= ToAnimation;
        return new SharedClip(clip.Hash, clip.Name, clip.Duration,
            clip.Bindings.Select(b => new ClipWindow(animation(b.Animation), b.Start, b.End, b.Rate, b.Offset)).ToList());
    }

    public static ClipAnimation ToAnimation(GameAnimation a) =>
        new(a.Hash, a.Name, a.FrameCount, a.Duration, a.Tracks.Select(ToTrack).ToList());

    public static Track ToTrack(AnimTrack t) => new(t.Bone, RoleOf(t.Kind), t.Kind, ValueOf(t.Value), t.Frames);

    public static TrackRole RoleOf(uint kind)
    {
        if (kind == ClipDictionary.BoneTranslation) return TrackRole.BoneTranslation;
        if (kind == ClipDictionary.BoneRotation) return TrackRole.BoneRotation;
        if (kind == TrackKinds.BoneScale) return TrackRole.BoneScale;
        if (kind == ClipSampler.MoverTranslation) return TrackRole.MoverTranslation;
        if (kind == ClipSampler.MoverRotation) return TrackRole.MoverRotation;
        if (TrackKinds.IsCamera(kind)) return TrackRole.Camera;
        if (TrackKinds.Name(kind).StartsWith("facial", StringComparison.Ordinal)) return TrackRole.Facial;
        return TrackRole.Other;
    }

    public static SharedTrackValue ValueOf(GameTrackValue value) => value switch
    {
        GameTrackValue.Quaternion => SharedTrackValue.Quaternion,
        GameTrackValue.Vector3 => SharedTrackValue.Vector3,
        GameTrackValue.Vector2 => SharedTrackValue.Vector2,
        _ => SharedTrackValue.Float,
    };
}
