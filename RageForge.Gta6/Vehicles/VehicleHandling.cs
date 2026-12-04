/* RAGEFORGE - Vehicle Handling */

using System.Globalization;
using System.Text;
using System.Text.Json.Nodes;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record HandlingRecord(uint Name, uint Base, string Source, JsonArray Components);

public sealed class VehicleHandling
{
    public const uint NameMember = 0x93db5464;
    public const uint BaseMember = 0x49a01a86;
    public const uint ComponentsMember = 0x41c8dec7;

    private static readonly (string Field, string Label)[] Labels =
    [
        ("fMass", "Chassis"), ("fGearRatios", "Drivetrain"), ("fOilVolume", "Engine"), ("fPetrolTankVolume", "Fuel"), ("fSteeringLock", "Wheels"),
        ("fSuspensionCompDamp", "Suspension"), ("fThrust", "Flying"), ("fLiftMult", "Flying"), ("fCollisionDamageMult", "Damage"), ("fInAirSteerMult", "Bike"),
        ("fGearDoorFrontOpen", "Landing gear"),
    ];

    public required IReadOnlyDictionary<uint, HandlingRecord> Records { get; init; }

    public static IEnumerable<HandlingRecord> Read(PsoFile pso, string source)
    {
        var json = new MetaJson(pso);
        foreach (var def in pso.Structs.Values)
        {
            if (MetaReader.Member(def, NameMember) is null || MetaReader.Member(def, ComponentsMember) is null) continue;
            foreach (var o in json.All(def.Name))
            {
                var components = o[FieldNames.Of(ComponentsMember)] as JsonArray ?? [];
                o.Remove(FieldNames.Of(ComponentsMember));
                yield return new HandlingRecord(MetaJson.U(o[FieldNames.Of(NameMember)]) ?? 0, MetaJson.U(o[FieldNames.Of(BaseMember)]) ?? 0, source, components);
            }
        }
    }

    public static VehicleHandling Load(IReadOnlyList<IndexEntry> index, string gameRoot)
    {
        var records = new Dictionary<uint, HandlingRecord>();
        byte[] marker = BitConverter.GetBytes(ComponentsMember);
        foreach (var e in index.Where(e => e.Kind == ResourceKind.Pso && e.Archive is "data.rpf" or "packs.rpf"))
        {
            byte[] data;
            try { data = e.ReadAll(Path.Combine(gameRoot, e.Archive)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException) { continue; }
            if (data.AsSpan().IndexOf(marker) < 0 || PsoFile.Parse(data) is not { } pso) continue;
            foreach (var r in Read(pso, e.Name))
                records.TryAdd(r.Name, r);
        }
        return new VehicleHandling { Records = records };
    }

    public IEnumerable<HandlingRecord> Chain(uint name)
    {
        var seen = new HashSet<uint>();
        while (name != 0 && seen.Add(name) && Records.TryGetValue(name, out var r))
        {
            yield return r;
            name = r.Base;
        }
    }

    public static string Label(JsonObject component)
    {
        foreach (var (field, label) in Labels)
            if (component.ContainsKey(field)) return label;
        return component["_struct"]?.ToString() ?? "component";
    }

    public float? Find(uint name, string field)
    {
        foreach (var r in Chain(name))
            foreach (var c in r.Components.OfType<JsonObject>())
                if (c[field] is JsonValue v && MetaJson.F(v) is { } f) return f;
        return null;
    }

    public string Describe(uint name, Func<uint, string?>? nameOf = null)
    {
        var sb = new StringBuilder();
        foreach (var r in Chain(name))
        {
            sb.Append(CultureInfo.InvariantCulture, $"handling {nameOf?.Invoke(r.Name) ?? MetaJson.Hex(r.Name)}");
            if (r.Base != 0) sb.Append(CultureInfo.InvariantCulture, $" (base {nameOf?.Invoke(r.Base) ?? MetaJson.Hex(r.Base)})");
            sb.AppendLine();
            foreach (var c in r.Components.OfType<JsonObject>())
            {
                sb.AppendLine(CultureInfo.InvariantCulture, $"  [{Label(c)}]");
                foreach (var (key, value) in c)
                {
                    if (key == "_struct" || value is null) continue;
                    string text = value is JsonValue ? value.ToJsonString() : value is JsonArray a && a.All(x => x is JsonValue) ? a.ToJsonString() : "{...}";
                    if (text.Length > 120) text = text[..117] + "...";
                    sb.AppendLine(CultureInfo.InvariantCulture, $"    {key} = {text}");
                }
            }
        }
        return sb.ToString();
    }
}
