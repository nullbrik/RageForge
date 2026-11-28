/* RAGEFORGE - GTA V Categories */

namespace RageForge.Gta5;

public enum Gta5Category : byte
{
    Vehicles,
    Weapons,
    Peds,
    Props,
    Interiors,
    Map,
    TextureDicts,
    Animations,
    Audio,
    Video,
    Scripts,
    Particles,
    Navigation,
    Configs,
    UiText,
    Other,
}

public static class Gta5Categorizer
{
    private static readonly string[] AnimationExtensions = [".ycd", ".yed", ".yfd", ".ypdb", ".clip", ".cut"];
    private static readonly string[] ConfigExtensions = [".meta", ".xml", ".ymt", ".ymf", ".dat", ".ini", ".cfg", ".csv", ".txt", ".pso"];
    private static readonly string[] UiExtensions = [".gxt2", ".gfx", ".ttf", ".otf"];
    private static readonly string[] ModelExtensions = [".ydr", ".ydd", ".yft", ".ytd", ".ybn", ".yld"];
    private static readonly string[] MapExtensions = [".ymap", ".ytyp", ".ybn"];
    private static readonly string[] PedArchiveWords = ["componentpeds", "streamedpeds", "cutspeds", "pedprops", "\\peds.rpf", "\\peds\\"];
    private static readonly string[] PedComponentPrefixes = ["head_", "hair_", "uppr_", "lowr_", "feet_", "hand_", "teef_", "accs_", "task_", "decl_", "jbib_", "berd_", "p_head_", "p_eyes_", "p_ears_", "p_lwrist_", "p_rwrist_", "p_lhand_", "p_rhand_", "p_lfoot_"];
    private static readonly string[] PedPrefixes = ["a_m_", "a_f_", "a_c_", "s_m_", "s_f_", "u_m_", "u_f_", "g_m_", "g_f_", "cs_", "csb_", "ig_", "mp_m_", "mp_f_", "player_", "hc_"];

    public static string Label(Gta5Category c) => c switch
    {
        Gta5Category.Vehicles => "Vehicles",
        Gta5Category.Weapons => "Weapons",
        Gta5Category.Peds => "Peds",
        Gta5Category.Props => "Props",
        Gta5Category.Interiors => "Interiors",
        Gta5Category.Map => "World / Map",
        Gta5Category.TextureDicts => "Texture dicts",
        Gta5Category.Animations => "Animations",
        Gta5Category.Audio => "Audio",
        Gta5Category.Video => "Video",
        Gta5Category.Scripts => "Scripts",
        Gta5Category.Particles => "Particles",
        Gta5Category.Navigation => "Navigation",
        Gta5Category.Configs => "Configs (XML/meta)",
        Gta5Category.UiText => "UI & Text",
        _ => "Other",
    };

    public static Gta5Category Of(string path)
    {
        var p = path.ToLowerInvariant().Replace('/', '\\');
        int slash = p.LastIndexOf('\\');
        var name = p[(slash + 1)..];
        int dot = name.LastIndexOf('.');
        var ext = dot < 0 ? string.Empty : name[dot..];

        switch (ext)
        {
            case ".awc" or ".rel" or ".oac": return Gta5Category.Audio;
            case ".bik" or ".bk2": return Gta5Category.Video;
            case ".ysc": return Gta5Category.Scripts;
            case ".ypt": return Gta5Category.Particles;
            case ".ynv" or ".ynd": return Gta5Category.Navigation;
        }
        if (ext.Length > 4 && ext.StartsWith(".dat", StringComparison.Ordinal) && ext[4..].All(char.IsAsciiDigit)) return Gta5Category.Audio;
        if (AnimationExtensions.Contains(ext)) return Gta5Category.Animations;
        if (UiExtensions.Contains(ext)) return Gta5Category.UiText;
        if (ConfigExtensions.Contains(ext)) return Gta5Category.Configs;

        bool model = ModelExtensions.Contains(ext) || MapExtensions.Contains(ext);
        if (!model) return Gta5Category.Other;

        if (p.Contains("\\vehicles.rpf\\") || p.Contains("vehiclemods") || p.Contains("\\vehicles\\") || name.StartsWith("vehshare"))
            return Gta5Category.Vehicles;
        if (p.Contains("\\weapons.rpf\\") || p.Contains("\\weapons\\") || name.StartsWith("w_"))
            return Gta5Category.Weapons;
        if (PedArchiveWords.Any(p.Contains) || PedPrefixes.Any(name.StartsWith) || PedComponentPrefixes.Any(name.StartsWith) || (ext == ".ydd" && !p.Contains("\\levels\\")))
            return Gta5Category.Peds;
        if (p.Contains("\\interiors\\") || p.Contains("\\int_") || name.StartsWith("v_int") || name.StartsWith("int_"))
            return Gta5Category.Interiors;
        if (name.StartsWith("prop_") || name.StartsWith("p_") || p.Contains("\\props\\") || p.Contains("props.rpf"))
            return Gta5Category.Props;
        if (MapExtensions.Contains(ext) || p.Contains("\\levels\\"))
            return Gta5Category.Map;
        if (ext == ".ytd")
            return Gta5Category.TextureDicts;
        return Gta5Category.Other;
    }

    public static bool IsPedModel(string path)
    {
        var p = path.ToLowerInvariant();
        return p.EndsWith(".yft", StringComparison.Ordinal) && Of(p) == Gta5Category.Peds && !p.Contains("pedprops") && !p.Contains("\\p_");
    }

    public static bool IsAnimal(string name) => name.StartsWith("a_c_", StringComparison.OrdinalIgnoreCase);
}
