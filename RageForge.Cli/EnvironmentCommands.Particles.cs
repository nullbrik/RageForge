/* RAGEFORGE - Particle Commands */

using System.Text.Json;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class EnvironmentCommands
{
    public static int ParticleData(string root, IReadOnlyList<IndexEntry> index, string output, string? filter)
    {
        var dictionaries = Particles.Load(index, root);
        if (filter is not null)
            dictionaries = [.. dictionaries.Where(d => (d.Name ?? d.Source).Contains(filter, StringComparison.OrdinalIgnoreCase))];
        string folder = Path.Combine(output, "dictionaries");
        Directory.CreateDirectory(folder);
        foreach (var d in dictionaries)
            File.WriteAllText(Path.Combine(folder, Safe(d.Name ?? d.Source) + ".json"), JsonSerializer.Serialize(d, DataOptions));
        using (var wFile = File.Create(Path.Combine(output, "particles.json"))) using (var w = Json(wFile))
        {
            w.WriteStartArray();
            foreach (var d in dictionaries)
            {
                w.WriteStartObject();
                w.WriteString("source", d.Source);
                if (d.Name is { } n) w.WriteString("name", n);
                w.WriteNumber("effects", d.Effects.Count);
                w.WriteNumber("emitters", d.Emitters.Count);
                w.WriteNumber("particles", d.Particles.Count);
                w.WriteNumber("keyframe_textures", d.Keyframes.Count);
                w.WriteNumber("bytes", d.Bytes);
                w.WriteStartArray("effect_names");
                foreach (var e in d.Effects) w.WriteStringValue(e.Name);
                w.WriteEndArray();
                w.WriteEndObject();
            }
            w.WriteEndArray();
        }
        var props = dictionaries.SelectMany(d => d.Effects.SelectMany(e => e.Properties).Concat(d.Emitters.SelectMany(e => e.Properties)).Concat(d.Particles.SelectMany(p => p.Behaviours.SelectMany(b => b.Properties)))).ToList();
        Console.WriteLine($"{dictionaries.Count:N0} particle dictionaries, {dictionaries.Sum(d => d.Effects.Count):N0} effects, {dictionaries.Sum(d => d.Emitters.Count):N0} emitter rules, "
            + $"{dictionaries.Sum(d => d.Particles.Count):N0} particle rules ({dictionaries.Sum(d => d.Particles.Count(p => p.Frames is not null)):N0} flipbooks), "
            + $"{dictionaries.Sum(d => d.Keyframes.Count):N0} keyframe textures, {props.Count:N0} keyframe properties ({props.Count(p => p.Name is not null):N0} named), "
            + $"{dictionaries.SelectMany(d => d.Particles.SelectMany(p => p.Textures)).Select(t => t.Hash).Distinct().Count():N0} distinct texture references -> {output}");
        return 0;
    }
}
