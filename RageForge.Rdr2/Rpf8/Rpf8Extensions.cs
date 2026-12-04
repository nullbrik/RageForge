/* RAGEFORGE - RPF8 Extensions */

namespace RageForge.Rdr2.Rpf8;

public static class Rpf8Extensions
{
    private static readonly string[] Low =
    [
        "rpf", "ymf", "ydr", "yft", "ydd", "ytd", "ybn", "ybd", "ypd", "ybs", "ysd", "ymt", "ysc", "ycs",
    ];

    private static readonly string[] High =
    [
        "mrf", "cut", "gfx", "ycd", "yld", "ypmd", "ypm", "yed", "ypt", "ymap", "ytyp", "ych", "yldb", "yjd", "yad",
        "ynv", "yhn", "ypl", "ynd", "yvr", "ywr", "ynh", "yfd", "yas",
    ];

    public const int HighBase = 64;

    public static string? Name(byte id) => id switch
    {
        >= 1 and < 14 => Low[id],
        >= HighBase and < HighBase + 24 => High[id - HighBase],
        _ => null,
    };

    public static int? Id(string extension)
    {
        var e = extension.TrimStart('.').ToLowerInvariant();
        int low = Array.IndexOf(Low, e);
        if (low >= 1) return low;
        int high = Array.IndexOf(High, e);
        return high >= 0 ? HighBase + high : null;
    }

    public static bool IsNestedArchive(Rpf8Entry e) =>
        e.Config == 0 && e.ExtensionId == 0 && e.KeyId == Rpf8Entry.PlainKey && e.Compressor == 0 && !e.IsResource;

    public static string Of(Rpf8Entry e) =>
        IsNestedArchive(e) ? "rpf" : Name(e.ExtensionId) ?? "bin";

    public static bool HashIncludesExtension(byte id) => id == Rpf8Entry.RawExtension;
}
