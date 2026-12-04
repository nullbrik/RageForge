/* RAGEFORGE - Facial Controls */

using System.Numerics;
using RageForge.Core.Hashing;

namespace RageForge.Gta6.Peds;

public sealed record FacialTrack(uint Control, float[] Times, Vector2[] Values);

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

    public static List<FacialTrack> Sample(Anim.Clip clip)
    {
        var channels = new Dictionary<uint, (List<float> Times, List<Vector2> Values)>();
        foreach (var group in clip.Bindings.GroupBy(b => b.Offset).OrderBy(g => g.Key))
        {
            var binding = group.OrderByDescending(b => b.Animation.Tracks.Count).First();
            var animation = binding.Animation;
            int frames = animation.Tracks.Count > 0 ? animation.Tracks.Max(t => t.Frames.Length) : 0;
            if (frames == 0) continue;
            float step = frames > 1 ? animation.Duration / (frames - 1) : 0f;
            foreach (var track in animation.Tracks)
            {
                if (track.Kind != FacialTranslation || track.Value is not (Anim.TrackValue.Float or Anim.TrackValue.Vector2)) continue;
                if (!channels.TryGetValue(track.Bone, out var c)) channels[track.Bone] = c = ([], []);
                for (int f = 0; f < track.Frames.Length; f++)
                {
                    float t = f * step;
                    if (t < binding.Start - 1e-4f || t > binding.End + 1e-4f) continue;
                    float time = (t - binding.Start) / binding.Rate + binding.Offset;
                    if (c.Times.Count > 0 && time <= c.Times[^1] + 1e-5f) continue;
                    var v = track.Frames[f];
                    c.Times.Add(time);
                    c.Values.Add(new Vector2(v.Length > 0 ? v[0] : 0, track.Value == Anim.TrackValue.Vector2 && v.Length > 1 ? v[1] : 0));
                }
            }
        }
        return [.. channels.Where(c => c.Value.Times.Count > 0).Select(c => new FacialTrack(c.Key, [.. c.Value.Times], [.. c.Value.Values]))];
    }

    public static Vector2 At(FacialTrack track, float time)
    {
        var t = track.Times;
        if (time <= t[0]) return track.Values[0];
        if (time >= t[^1]) return track.Values[^1];
        int hi = Array.BinarySearch(t, time);
        if (hi >= 0) return track.Values[hi];
        hi = ~hi;
        float k = (time - t[hi - 1]) / MathF.Max(t[hi] - t[hi - 1], 1e-9f);
        return Vector2.Lerp(track.Values[hi - 1], track.Values[hi], k);
    }

    public static Dictionary<uint, Vector2> At(IEnumerable<FacialTrack> tracks, float time) => tracks.ToDictionary(t => t.Control, t => At(t, time));
}
