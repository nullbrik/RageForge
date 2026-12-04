/* RAGEFORGE - Clip */

namespace RageForge.Rage.Animation;

public enum TrackValue : byte
{
    Quaternion,
    Vector3,
    Vector2,
    Float,
}

public enum TrackRole : byte
{
    BoneTranslation,
    BoneRotation,
    BoneScale,
    MoverTranslation,
    MoverRotation,
    Camera,
    Facial,
    Other,
}

public sealed record Track(uint Bone, TrackRole Role, uint Kind, TrackValue Value, float[][] Frames)
{
    public static int Width(TrackValue value) => value switch
    {
        TrackValue.Quaternion => 4,
        TrackValue.Vector3 => 3,
        TrackValue.Vector2 => 2,
        _ => 1,
    };

    public float[] Frame(int frame) => Frames.Length == 0 ? [] : Frames[Math.Clamp(frame, 0, Frames.Length - 1)];
}

public sealed record ClipAnimation(uint Hash, string Name, int FrameCount, float Duration, IReadOnlyList<Track> Tracks);

public sealed record ClipWindow(ClipAnimation Animation, float Start, float End, float Rate, float Offset);

public sealed record Clip(uint Hash, string Name, float Duration, IReadOnlyList<ClipWindow> Windows);

public interface IClipDictionary
{
    string Name { get; }
    IReadOnlyList<Clip> Clips { get; }
}

public static class ClipDictionaries
{
    public static Clip? Find(this IClipDictionary dictionary, uint hash) => dictionary.Clips.FirstOrDefault(c => c.Hash == hash);
}
