/* RAGEFORGE - Animation Track Kinds */

using RageForge.Core.Hashing;

namespace RageForge.Gta6.Anim;

public static class TrackKinds
{
    public const uint BoneScale = 0x7aaa9f60;
    public const uint GenericControl = 0x2deefadd;
    public const uint FacialTranslation = 0x364d3bdb;
    public const uint GenericTranslation = 0xf5c3a5b6;
    public const uint CameraTranslation = 0x6ddef121;
    public const uint CameraRotation = 0xd9ad1a74;
    public const uint CameraFieldOfView = 0x4a5a04f4;
    public const uint CameraFNumber = 0x3b231411;
    public const uint CameraFocusDistance = 0x40243fdf;
    public const uint MoverRotation = 0x103ca38a;

    private static readonly string[] Known =
    [
        "boneTranslation", "boneRotation", "boneScale", "genericControl", "cameraTranslation", "cameraRotation",
        "facialTranslation", "facialRotation", "facialScale", "facialControl", "genericTranslation", "genericRotation",
        "cameraFieldOfView", "cameraFNumber", "cameraFocusDistance", "cameraDepthOfField", "visemes", "shaderSlideU",
    ];

    private static readonly Dictionary<uint, string> Names = BuildNames();

    private static Dictionary<uint, string> BuildNames()
    {
        var map = Known.ToDictionary(Joaat.Hash, n => n);
        map[ClipSampler.MoverTranslation] = "moverTranslation";
        map[MoverRotation] = "moverRotation";
        return map;
    }

    public static string Name(uint kind) => Names.TryGetValue(kind, out var n) ? n : $"0x{kind:x8}";

    public static bool IsCamera(uint kind) => kind is CameraTranslation or CameraRotation or CameraFieldOfView or CameraFNumber or CameraFocusDistance;
}
