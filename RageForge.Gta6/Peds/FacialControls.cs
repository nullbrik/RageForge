/* RAGEFORGE - Facial Controls */

using RageForge.Core.Hashing;

namespace RageForge.Gta6.Peds;

public static class FacialControls
{
    public static readonly uint FacialTranslation = Joaat.Hash("facialtranslation");
    public static readonly uint FacialRotation = Joaat.Hash("facialrotation");

    private static readonly string[] Regions =
    [
        "brow_in", "cheek_raiser", "eye", "eye_squint", "eyelid", "eyepupil", "innerbrow_raiserlowerer",
        "lipcorner_depressor", "lipcorner_dimpler", "lipcorner_puller", "lipcorner_sharppuller", "lipcorner_stretcher",
        "lowerlip_depressor", "lowerlip_funnel", "lowerlip_press", "lowerlip_pucker", "lowerlip_suck", "lowerlip_suckblow",
        "lowerlip_tightener", "lowerlip_together_part", "lowerlipchin_raiser", "mouth_suckpuff", "nasolabial_crease",
        "neck_stretcher", "nose_dilatorcompressor", "nose_wrinkler", "outerbrow_raiser", "upperlip_funnel", "upperlip_press",
        "upperlip_pucker", "upperlip_raiser", "upperlip_suck", "upperlip_suckblow", "upperlip_tightener",
        "upperlip_together_part", "upperlipchin_raiser",
    ];

    private static readonly string[] Centre =
    [
        "face_jaw", "face_jaw_forwardback", "face_mouth", "face_neck_swallow", "face_tongue00", "face_tongue01", "face_tongue02",
        "face_tongue03", "face_tongue_root", "face_tongueaim", "face_tongueextension", "face_tonguefold", "face_tonguepress",
        "face_tonguethickness", "face_tonguethicknesstip", "face_tonguetipcurl", "face_tonguetwist", "face_tonguewidth",
    ];

    public static IReadOnlyList<string> Names { get; } =
        [.. Centre.Concat(Regions.Select(r => "face_l_" + r)).Concat(Regions.Select(r => "face_r_" + r)).Order(StringComparer.Ordinal)];

    private static readonly Dictionary<uint, string> ById = Names.ToDictionary(Joaat.Hash);

    public static string? Name(uint id) => ById.GetValueOrDefault(id);

    public static string Label(uint id) => Name(id) ?? id.ToString("x8");

    public static List<string> Of(Anim.Clip clip) =>
        [.. clip.Bindings.SelectMany(b => b.Animation.Tracks).Where(t => t.Kind == FacialTranslation).Select(t => Label(t.Bone)).Distinct().Order(StringComparer.Ordinal)];
}
