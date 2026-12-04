/* RAGEFORGE - Ped Schedules */

using System.Globalization;
using System.Numerics;
using System.Xml.Linq;
using RageForge.Gta6.Index;
using RageForge.Gta6.Names;
using RageForge.Gta6.Text;

namespace RageForge.Gta6.World;

public sealed record ScheduleVolume(string Type, Vector3 Position, Vector3 Orientation, Vector3 Scale, bool Pen);

public sealed record ScheduleVolumeGroup(string Name, List<ScheduleVolume> Volumes, int SpawnPositions, int ExtraVolumes);

public sealed record ScheduleRoute(string Name, Vector3 Start, float StartHeading, Vector3 End, float EndHeading, string? VehicleSet);

public sealed record ScheduleTask(string Type)
{
    public float? MinMinutes { get; init; }
    public float? MaxMinutes { get; init; }
    public string? Priority { get; init; }
    public string? PedRole { get; init; }
    public string? Scenario { get; init; }
    public string? Route { get; init; }
    public float? VehicleSpeed { get; init; }
    public string? Drunk { get; init; }
    public bool? NoSpawn { get; init; }
    public string? WaitForInterior { get; init; }
    public string? Condition { get; init; }
    public string? ScriptEvent { get; init; }
}

public sealed record ScheduleTaskGroup(string Name, string? Volume, List<ScheduleTask> Tasks);

public sealed record ScheduleTimeBlock(string Start, string? End, string? Tasks, float SpawnDistance, float SpawnInViewMinutes, float SpawnOutOfViewMinutes, bool SkipWhenFinished, string? VehicleSet, string? Weapon, string? AudioSettings);

public sealed record PedSchedule(string Name, int MaxUsers, string? Outfit, int? NoSpawnAfterFleeing, int? NoSpawnAfterDying, int[]? DayParts,
    List<ScheduleVolumeGroup> Volumes, List<ScheduleRoute> Routes, List<ScheduleTaskGroup> TaskGroups, List<ScheduleTimeBlock> TimeBlocks);

public sealed record SchedulePack(string Entry, string Format, string Name, List<PedSchedule> Schedules, List<ScheduleVolumeGroup> SharedVolumes, List<ScheduleRoute> SharedRoutes);

public static class PedSchedules
{
    public const uint PackStruct = 0x8cee47f4;
    public const uint ScheduleStruct = 0x6a0b0832;
    private const uint NameMember = 0xacec22be;
    private const uint VolumesMember = 0x3a7b1ad1;
    private const uint RoutesMember = 0x5b961ead;
    private const uint TasksMember = 0xd17401d0;
    private const uint TimeBlocksMember = 0x1848847b;
    private const uint SchedulesMember = 0xd2472999;

    private static readonly Dictionary<uint, string> StructNames = new()
    {
        [PackStruct] = "CPedSchedulePack", [ScheduleStruct] = "CPedScheduleInfo", [0x44b0d705] = "CVolumesInfo", [0xf253bb65] = "CVolumeInfo", [0xf6f994e2] = "CRouteInfo",
        [0xa0eb7031] = "CTimeOfDayScheduleInfo", [0x4bde9574] = "CTimeOfDayRanges", [0xbbdf9424] = "CTaskScheduleUseScenarioInfo", [0xc1562ceb] = "CTaskScheduleTravelInfo",
        [0x275b7a89] = "CScriptEvent", [0xcfb331ed] = "CAIConditionTimeOfDay", [0xfc9d87f5] = "CAIConditionDistanceToPlayer",
    };

    public static string VolumeType(int v) => v switch { 0 => "Box", 1 => "Sphere", 2 => "Cylinder", _ => "Unknown" };

    public static string Priority(int v) => v switch { 0 => "VeryLow", 1 => "Low", 2 => "Normal", 3 => "High", 4 => "VeryHigh", _ => $"priority{v}" };

    public static string PedRole(int v) => v switch
    {
        0 => "None", 1 => "Thug", 2 => "Guard", 3 => "PerimeterGuard", 5 => "Manager", 6 => "Nurse", 7 => "Doctor", 9 => "GangLeader", 10 => "GangMember",
        11 => "Staff", 12 => "GuardAnimal", 13 => "Resident", _ => $"role{v}",
    };

    public static string Drunk(int v) => v switch { -1 => "SPD_None", 0 => "SPD_UseScenarioPointFlag", 1 => "SPD_Sober", 2 => "SPD_Drunk", _ => $"drunk{v}" };

    private static string StructName(uint h) => StructNames.TryGetValue(h, out var n) ? n : NameDictionary.Current.Lookup(h) ?? h.ToString("x8");

    private static string? Hash(uint h) => h == 0 ? null : NameDictionary.Current.Lookup(h) ?? h.ToString("x8");

    public static SchedulePack? ParsePso(string entry, byte[] data)
    {
        if (PsoFile.Parse(data) is not { } pso || !pso.Structs.ContainsKey(PackStruct)) return null;
        int pack = pso.Objects(PackStruct).DefaultIfEmpty(-1).First();
        if (pack < 0) return null;
        uint? U32(uint s, uint member, int o) => PsoAccess.Offset(pso, s, member) is { } f ? pso.U32(o + f) : null;
        float? F32(uint s, uint member, int o) => PsoAccess.Offset(pso, s, member) is { } f ? pso.F32(o + f) : null;
        string? Name(uint s, uint member, int o) => U32(s, member, o) is { } h ? Hash(h) : null;
        string? Guid(uint s, uint member, int o) => PsoAccess.Offset(pso, s, member) is { } f && pso.U64(o + f) is var v && v != 0 ? v.ToString("x16") : null;
        Vector3 V(uint s, uint member, int fallback, int o) => PsoAccess.V3(pso, o + PsoAccess.At(pso, s, member, fallback));

        ScheduleRoute Route(uint h, int o) => new(Name(h, NameMember, o) ?? "", V(h, 0xf29c03a4, 0x10, o), F32(h, 0xc9bf0db7, o) ?? 0, V(h, 0x6fc10890, 0x30, o), F32(h, 0x68c5d73f, o) ?? 0, Name(h, 0x8824c526, o));
        ScheduleVolume Volume(uint h, int o) => new(VolumeType(U32(h, 0x094b07ce, o) is { } t ? (int)t : -1), V(h, 0x0c928991, 0x10, o), V(h, 0x21dfa0ba, 0x20, o), V(h, 0x3cba3fe6, 0x30, o),
            PsoAccess.Offset(pso, h, 0x22dc2c8a) is { } p && PsoAccess.U8(pso, o + p) != 0);
        ScheduleVolumeGroup VolumeGroup(uint h, int o) => new(Name(h, NameMember, o) ?? "", [.. PsoAccess.Member(pso, h, VolumesMember, o).Select(v => Volume(v.Struct, v.At))],
            PsoAccess.Count(pso, h, 0xdfe3a794, o), PsoAccess.Count(pso, h, 0x0f007392, o));
        ScheduleTask Task(uint h, int o) => new(StructName(h))
        {
            MinMinutes = F32(h, 0x1b111453, o), MaxMinutes = F32(h, 0x844409fd, o),
            Priority = U32(h, 0x9f581bdd, o) is { } p ? Priority((int)p) : null,
            PedRole = U32(h, 0x224e2a1d, o) is { } role ? PedRole((int)role) : null,
            Scenario = Name(h, 0x044a8478, o), Route = Name(h, 0x11f8b538, o), VehicleSpeed = F32(h, 0xc5123927, o),
            Drunk = U32(h, 0x5d5b367a, o) is { } d ? Drunk((int)d) : null,
            NoSpawn = PsoAccess.Offset(pso, h, 0x8a5f2d90) is { } n ? PsoAccess.U8(pso, o + n) != 0 : null,
            WaitForInterior = Guid(h, 0xc94714b0, o),
            Condition = PsoAccess.Offset(pso, h, 0x86c3d806) is { } c && pso.Locate(pso.U64(o + c)) is { } target ? StructName(target.Struct) : null,
            ScriptEvent = Guid(h, 0x4cc68d2b, o),
        };
        ScheduleTaskGroup TaskGroup(uint h, int o) => new(Name(h, NameMember, o) ?? "", Name(h, 0x94605f04, o), [.. PsoAccess.Member(pso, h, TasksMember, o).Select(t => Task(t.Struct, t.At))]);
        ScheduleTimeBlock TimeBlock(uint h, int o) => new(PsoAccess.Text(pso, h, 0x90bdcfad, o) ?? "", PsoAccess.Text(pso, h, 0x7e9eb8bd, o), Name(h, 0x8f8d450d, o), F32(h, 0x5611f065, o) ?? 0,
            F32(h, 0x46486df3, o) ?? 0, F32(h, 0x1118dc05, o) ?? 0, PsoAccess.Offset(pso, h, 0x5c000805) is { } k && PsoAccess.U8(pso, o + k) != 0,
            Name(h, 0x8824c526, o), Name(h, 0x8fe72d7a, o), Name(h, 0xdb052711, o));
        PedSchedule Schedule(uint h, int o) => new(Name(h, NameMember, o) ?? "", U32(h, 0x44f1b77a, o) is { } m ? (int)m : 0, Name(h, 0xac7773e7, o),
            U32(h, 0x0c1e2a17, o) is { } f ? (int)f : null, U32(h, 0x7633446a, o) is { } d ? (int)d : null,
            PsoAccess.Offset(pso, h, 0x60977c68) is { } t && o + t + 4 <= pso.Data.Length ? [pso.Data[o + t], pso.Data[o + t + 1], pso.Data[o + t + 2], pso.Data[o + t + 3]] : null,
            [.. PsoAccess.Member(pso, h, VolumesMember, o).Select(v => VolumeGroup(v.Struct, v.At))],
            [.. PsoAccess.Member(pso, h, RoutesMember, o).Select(v => Route(v.Struct, v.At))],
            [.. PsoAccess.Member(pso, h, TasksMember, o).Select(v => TaskGroup(v.Struct, v.At))],
            [.. PsoAccess.Member(pso, h, TimeBlocksMember, o).Select(v => TimeBlock(v.Struct, v.At))]);

        return new SchedulePack(entry, "pso", Name(PackStruct, NameMember, pack) ?? "",
            [.. PsoAccess.Member(pso, PackStruct, SchedulesMember, pack).Select(s => Schedule(s.Struct, s.At))],
            [.. PsoAccess.Member(pso, PackStruct, VolumesMember, pack).Select(v => VolumeGroup(v.Struct, v.At))],
            [.. PsoAccess.Member(pso, PackStruct, RoutesMember, pack).Select(v => Route(v.Struct, v.At))]);
    }

    private static XElement? Child(XElement? e, string tag) => e?.Element(tag);

    private static string? Str(XElement? e, string tag)
    {
        if (Child(e, tag) is not { } c) return null;
        string? s = (c.Attribute("value")?.Value ?? (c.HasElements ? null : c.Value))?.Trim();
        return string.IsNullOrEmpty(s) ? null : s;
    }

    private static float? Float(XElement? e, string tag) => Str(e, tag) is { } s && float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : null;

    private static int? Int(XElement? e, string tag) => Str(e, tag) is { } s && double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) ? (int)v : null;

    private static bool? Bool(XElement? e, string tag) => Str(e, tag) is { } s ? s.Equals("true", StringComparison.OrdinalIgnoreCase) || s == "1" : null;

    private static Vector3? Vec(XElement? e, string tag)
    {
        if (Child(e, tag) is not { } c) return null;
        static float F(string? s) => float.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out float v) ? v : 0;
        if (c.Attribute("x") is { } x) return new Vector3(F(x.Value), F(c.Attribute("y")?.Value), F(c.Attribute("z")?.Value));
        var parts = (c.Attribute("value")?.Value ?? c.Value).Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return parts.Length >= 3 ? new Vector3(F(parts[0]), F(parts[1]), F(parts[2])) : null;
    }

    private static IEnumerable<XElement> Items(XElement? e, string tag) => Child(e, tag)?.Elements() ?? [];

    private static ScheduleVolumeGroup VolumeGroup(XElement n) => new(Str(n, "Name") ?? "",
        [.. Items(n, "Volumes").Select(v => new ScheduleVolume(Str(v, "VolumeType") ?? "Box", Vec(v, "Position") ?? default, Vec(v, "Orientation") ?? default, Vec(v, "Scale") ?? Vector3.One, Bool(v, "IsPenVolume") ?? false))],
        Child(n, "SpawnPositions") is { } sp ? sp.Value.Split('\n').Count(l => l.Trim().Length > 0) : 0, Items(n, "ExtraVolumes").Count());

    private static ScheduleRoute Route(XElement n) => new(Str(n, "Name") ?? "", Vec(n, "StartPosition") ?? default, Float(n, "StartHeading") ?? 0, Vec(n, "EndPosition") ?? default, Float(n, "EndHeading") ?? 0, Str(n, "VehicleSetName"));

    private static ScheduleTask Task(XElement n) => new(n.Attribute("type")?.Value ?? "Unknown")
    {
        MinMinutes = Float(n, "MinTimeMinutes"), MaxMinutes = Float(n, "MaxTimeMinutes"), Priority = Str(n, "Priority"), PedRole = Str(n, "PedRole"), Scenario = Str(n, "ScenarioName"),
        Route = Str(n, "RouteName"), VehicleSpeed = Float(n, "VehicleSpeed"), Drunk = Str(n, "SetPedDrunk"), NoSpawn = Bool(n, "NoSpawn"), WaitForInterior = Str(n, "WaitForInterior"),
        Condition = Child(n, "Condition")?.Attribute("type")?.Value is { Length: > 0 } c && !c.Equals("NULL", StringComparison.OrdinalIgnoreCase) ? c : null,
        ScriptEvent = Str(Child(n, "ScriptEvent"), "EventGuid"),
    };

    public static SchedulePack? ParseRbf(string entry, byte[] data)
    {
        if (!RbfDocument.Is(data)) return null;
        XElement root;
        try
        {
            root = XDocument.Parse(RbfDocument.ToXml(data)).Root!;
        }
        catch (Exception ex) when (ex is RbfException or System.Xml.XmlException)
        {
            return null;
        }
        if (root.Name.LocalName != "CPedSchedulePack") return null;
        var schedules = Items(root, "PedSchedules").Select(s => new PedSchedule(Str(s, "Name") ?? "", Int(s, "MaxUsers") ?? 0, Str(s, "OutfitName"),
            Int(s, "TimeMinutesDontSpawnAfterFleeing"), Int(s, "TimeMinutesDontSpawnAfterDying"),
            Child(s, "TimeOfDayRanges") is { } t ? [Int(t, "MorningStartHour") ?? 0, Int(t, "MiddayStartHour") ?? 0, Int(t, "EveningStartHour") ?? 0, Int(t, "NighttimeStartHour") ?? 0] : null,
            [.. Items(s, "Volumes").Select(VolumeGroup)], [.. Items(s, "Routes").Select(Route)],
            [.. Items(s, "Tasks").Select(g => new ScheduleTaskGroup(Str(g, "Name") ?? "", Str(g, "VolumeName"), [.. Items(g, "Tasks").Select(Task)]))],
            [.. Items(s, "TimeOfDaySchedules").Select(b => new ScheduleTimeBlock(Str(b, "StartTime") ?? "", Str(b, "EndTime"), Str(b, "TasksName"), Float(b, "SpawnDistance") ?? 0,
                Float(b, "SpawnInViewMin") ?? 0, Float(b, "SpawnOutOfViewMin") ?? 0, Bool(b, "SkipTodWhenFinished") ?? false, Str(b, "VehicleSetName"), Str(b, "ForcedEquippedWeapon"), Str(b, "ScenarioAudioSettings")))]));
        return new SchedulePack(entry, "rbf", Str(root, "Name") ?? "", [.. schedules], [.. Items(root, "Volumes").Select(VolumeGroup)], [.. Items(root, "Routes").Select(Route)]);
    }

    public static (List<SchedulePack> Packs, int Psos, int Rbfs) Load(IReadOnlyList<IndexEntry> index, string root)
    {
        var candidates = index.Where(e => e.Kind is Carve.ResourceKind.Pso or Carve.ResourceKind.Rbf && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        var found = new System.Collections.Concurrent.ConcurrentBag<SchedulePack>();
        var needle = BitConverter.GetBytes(PackStruct);
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                var pack = e.Kind == Carve.ResourceKind.Pso
                    ? data.AsSpan().IndexOf(needle) >= 0 ? ParsePso(e.Display, data) : null
                    : data.AsSpan().IndexOf("CPedSchedulePack"u8) >= 0 ? ParseRbf(e.Display, data) : null;
                if (pack is not null) found.Add(pack);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return ([.. found.OrderBy(p => p.Format, StringComparer.Ordinal).ThenBy(p => p.Name, StringComparer.Ordinal).ThenBy(p => p.Entry, StringComparer.Ordinal)],
            candidates.Count(e => e.Kind == Carve.ResourceKind.Pso), candidates.Count(e => e.Kind == Carve.ResourceKind.Rbf));
    }
}
