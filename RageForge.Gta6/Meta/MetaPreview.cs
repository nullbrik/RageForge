/* RAGEFORGE - Meta Preview */

using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Scripts;
using RageForge.Gta6.Shaders;
using RageForge.Gta6.Ui;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Meta;

public static class MetaPreview
{
    private const int MaxChars = 512 * 1024;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true, NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private static string Clip(string s) => s.Length > MaxChars ? s[..MaxChars] + "\n..." : s;

    public static (string Info, string Text)? Pso(byte[] data)
    {
        if (PsoFile.Parse(data) is { } pso)
        {
            if (ScriptDocument.ToXml(pso) is var (xml, st))
                return ($"Script data document    root {st.Root}    {st.Elements:N0} elements    {st.Attributes:N0} attributes", Clip(xml));
            var doc = PsoDocument.ToJson(pso);
            return ($"PSO (little-endian)    {pso.Structs.Count} structs    {pso.Blocks.Count} blocks    {pso.Enums.Count} enums", Clip(doc.ToJsonString(Options)));
        }
        if (LegacyPso.Parse(data) is { } legacy)
            return ($"PSO (big-endian)    {legacy.Structs.Count} structs    {legacy.Blocks.Count} blocks    {legacy.Enums.Count} enums", Clip(PsoDocument.Named(legacy.ToJson()).ToJsonString(Options)));
        return null;
    }

    public static (string Info, string Text)? Meta(RageResource r)
    {
        if (!PsoDocument.IsMeta(r)) return null;
        var meta = new MetaReader(r);
        var doc = PsoDocument.MetaDump(meta, false);
        string root = meta.RootBlock() is var (h, _) ? MetaJson.Hex(h) : "none";
        return ($"Meta resource    root {root}    {meta.Structs.Count()} structs    {meta.Blocks.Count} blocks", Clip(doc.ToJsonString(Options)));
    }

    public static (string Info, string Text)? Movie(byte[] data)
    {
        if (ScaleformMovie.Parse(data) is not { } m) return null;
        var sb = new StringBuilder();
        sb.AppendLine($"Stage        {m.Width} x {m.Height}");
        sb.AppendLine($"Frames       {m.FrameCount} at {m.FrameRate:0.##} fps");
        sb.AppendLine($"Root class   {m.RootClass ?? "-"}");
        sb.AppendLine($"Tags         {m.Tags.Count:N0}");
        if (m.Error is not null) sb.AppendLine($"Stopped at   {m.Error}");
        var fonts = ScaleformFonts.Read(m);
        if (fonts.Count > 0)
        {
            sb.AppendLine().AppendLine($"Fonts ({fonts.Count})");
            foreach (var f in fonts) sb.AppendLine($"  {f.Name,-40} {f.Glyphs.Count,5} glyphs{(f.Bold ? "  bold" : "")}{(f.Italic ? "  italic" : "")}");
        }
        sb.AppendLine().AppendLine($"Classes ({m.Classes.Count})");
        foreach (var c in m.Classes)
            sb.AppendLine($"  {c.Name}{(c.SuperClass is { } s ? $" : {s}" : "")}{(c.IsInterface ? "  (interface)" : "")}");
        if (m.Symbols.Count > 0)
        {
            sb.AppendLine().AppendLine($"Symbols ({m.Symbols.Count})");
            foreach (var s in m.Symbols) sb.AppendLine($"  {s.Id,5}  {s.Name}");
        }
        if (m.Exports.Count > 0)
        {
            sb.AppendLine().AppendLine($"Exports ({m.Exports.Count})");
            foreach (var s in m.Exports) sb.AppendLine($"  {s.Id,5}  {s.Name}");
        }
        return ($"Scaleform movie {m.Magic} v{m.Version}    {m.Width} x {m.Height}    {m.Classes.Count} classes    {fonts.Count} fonts", Clip(sb.ToString()));
    }

    public static (string Info, string Text)? Binary(byte[] data)
    {
        if (!ShaderPresets.Is(data)) return null;
        try
        {
            var list = ShaderPresets.Parse(data);
            var sb = new StringBuilder();
            foreach (var p in list) sb.AppendLine($"{p.DrawBucket}  {p.Shader,-32} {p.Path}");
            return ($"Shader presets (SPS1)    {list.Count:N0} presets    {list.Select(p => p.Shader).Distinct().Count()} shaders", Clip(sb.ToString()));
        }
        catch (InvalidDataException) { return null; }
    }
}
