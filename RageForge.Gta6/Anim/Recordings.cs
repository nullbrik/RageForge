/* RAGEFORGE - Recordings */

using System.Collections.Concurrent;
using System.Numerics;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Anim;

public sealed record Waypoint(float[] Position, float Heading, float Speed, float LeftWidth, float RightWidth, uint Flags, int? LinkA, int? LinkB);

public sealed record WaypointAssist(float[] Position, float Heading, uint Flags);

public sealed record WaypointRecording(string Entry, uint RouteFlags, float Length, float MaxSpeed, float[]? Min, float[]? Max, IReadOnlyList<Waypoint> Waypoints, IReadOnlyList<WaypointAssist> Assists);

public sealed record CorridorSlice(float Width, float[] Left, float[] Right, float[] Center, float[] Forward);

public sealed record CorridorEvent(string Kind, string Name, float[] Position, int SliceStart, int SliceEnd, float? SpeedLimit);

public sealed record CorridorSegment(string Name, float Length, float MinWidth, float MaxWidth, IReadOnlyList<CorridorSlice> Slices, IReadOnlyList<CorridorEvent> Events);

public sealed record CorridorEndpoint(string Segment, uint Slice);

public sealed record CorridorLink(IReadOnlyList<CorridorEndpoint> From, IReadOnlyList<CorridorEndpoint> To);

public sealed record CorridorSpline(string Entry, bool Closed, float Length, float[]? Min, float[]? Max, IReadOnlyList<CorridorSegment> Segments, IReadOnlyList<CorridorLink> Links);

public static class Recordings
{
    public const uint WaypointRoot = 0xc90d1c34;
    public const uint WaypointNode = 0xfc3dbc38;
    public const uint WaypointAssistNode = 0x580638b6;
    public const uint CorridorRoot = 0x25a62b77;
    public const uint CorridorSegmentNode = 0x255b93d2;
    public const uint CorridorSliceNode = 0x29900f1b;
    public const uint CorridorLinkNode = 0xe01c7684;
    public const uint CorridorEndpointNode = 0x95e831ff;
    private const uint SpeedLimitEvent = 0xfba41772;
    private const int WaypointSize = 80;
    private const int AssistSize = 48;
    private const int SegmentSize = 40;
    private const int SliceSize = 96;
    private const int LinkSize = 32;

    private static float[] Arr(Vector3 v) => [v.X, v.Y, v.Z];

    private static (float[]? Min, float[]? Max) Box(IEnumerable<Vector3> points)
    {
        var min = new Vector3(float.PositiveInfinity);
        var max = new Vector3(float.NegativeInfinity);
        bool any = false;
        foreach (var p in points)
        {
            if (!float.IsFinite(p.X) || !float.IsFinite(p.Y) || !float.IsFinite(p.Z)) continue;
            any = true;
            min = Vector3.Min(min, p);
            max = Vector3.Max(max, p);
        }
        return any ? (Arr(min), Arr(max)) : (null, null);
    }

    public static WaypointRecording? ParseWaypoints(string entry, SceneMeta m)
    {
        var root = m.BlocksOf(WaypointRoot).FirstOrDefault();
        if (root.Size < 36) return null;
        var r = m.Resource;
        var points = new List<(Vector3 P, Waypoint W)>();
        foreach (var (at, size) in m.BlocksOf(WaypointNode))
            for (int i = 0; i < size / WaypointSize; i++)
            {
                int o = at + i * WaypointSize;
                var p = m.ReadVec3(o);
                int a = (int)r.U32(o + 0x34), b = (int)r.U32(o + 0x38);
                points.Add((p, new Waypoint(Arr(p), r.F32(o + 0x10), r.F32(o + 0x18), r.F32(o + 0x1c), r.F32(o + 0x20), r.U32(o + 0x2c), a >= 0 ? a : null, b >= 0 ? b : null)));
            }
        var assists = new List<WaypointAssist>();
        foreach (var (at, size) in m.BlocksOf(WaypointAssistNode))
            for (int i = 0; i < size / AssistSize; i++)
            {
                int o = at + i * AssistSize;
                assists.Add(new WaypointAssist(Arr(m.ReadVec3(o)), r.F32(o + 0x10), r.U32(o + 0x1c)));
            }
        float length = 0;
        for (int i = 1; i < points.Count; i++) length += Vector3.Distance(points[i - 1].P, points[i].P);
        var (min, max) = Box(points.Select(p => p.P));
        return new WaypointRecording(entry, r.U32(root.Offset + 0x20), length, points.Select(p => p.W.Speed).DefaultIfEmpty(0).Max(), min, max, [.. points.Select(p => p.W)], assists);
    }

    private static (uint Struct, int Offset, int Count)? Array(SceneMeta m, int at)
    {
        if (at + 16 > m.Sys.Length) return null;
        int count = (int)m.Resource.U32(at);
        if (count == 0 || m.Resource.U64(at + 8) == 0) return (0, 0, 0);
        return m.Pointer(at + 8) is var (h, o) ? (h, o, count) : null;
    }

    public static CorridorSpline? ParseCorridor(string entry, SceneMeta m)
    {
        var root = m.BlocksOf(CorridorRoot).FirstOrDefault();
        if (root.Size < 0x21) return null;
        var r = m.Resource;
        int ro = root.Offset;
        var segmentOffsets = new List<int>();
        if (Array(m, ro) is (CorridorSegmentNode, var so, var sc))
        {
            for (int i = 0; i < sc && so + (i + 1) * SegmentSize <= m.Sys.Length; i++) segmentOffsets.Add(so + i * SegmentSize);
        }
        else
        {
            foreach (var (at, size) in m.BlocksOf(CorridorSegmentNode))
                for (int i = 0; i < size / SegmentSize; i++) segmentOffsets.Add(at + i * SegmentSize);
        }
        var segments = new List<CorridorSegment>();
        foreach (int so2 in segmentOffsets)
        {
            var slices = new List<(Vector3 Center, CorridorSlice Slice)>();
            if (Array(m, so2 + 0x08) is (CorridorSliceNode, var lo, var lc))
                for (int i = 0; i < lc; i++)
                {
                    int o = lo + i * SliceSize;
                    if (o + SliceSize > m.Sys.Length) break;
                    var c = m.ReadVec3(o + 0x40);
                    slices.Add((c, new CorridorSlice(r.F32(o), Arr(m.ReadVec3(o + 0x20)), Arr(m.ReadVec3(o + 0x30)), Arr(c), Arr(m.ReadVec3(o + 0x50)))));
                }
            var events = new List<CorridorEvent>();
            if (Array(m, so2 + 0x18) is (_, var eo, var ec))
                for (int i = 0; i < ec && eo + 8 * (i + 1) <= m.Sys.Length; i++)
                    if (m.Pointer(eo + 8 * i) is var (eh, ev) && ev + 0x34 <= m.Sys.Length)
                        events.Add(new CorridorEvent(eh.ToString("x8"), r.U32(ev + 0x08).ToString("x8"), Arr(m.ReadVec3(ev + 0x10)), (int)r.U32(ev + 0x20), (int)r.U32(ev + 0x30),
                            eh == SpeedLimitEvent && ev + 0x44 <= m.Sys.Length ? r.F32(ev + 0x40) : null));
            float length = 0;
            for (int i = 1; i < slices.Count; i++) length += Vector3.Distance(slices[i - 1].Center, slices[i].Center);
            float minWidth = slices.Count > 0 ? slices.Min(s => s.Slice.Width) : 0;
            float maxWidth = slices.Count > 0 ? Math.Max(0, slices.Max(s => s.Slice.Width)) : 0;
            segments.Add(new CorridorSegment(r.U32(so2).ToString("x8"), length, float.IsFinite(minWidth) ? minWidth : 0, maxWidth, [.. slices.Select(s => s.Slice)], events));
        }
        var links = new List<CorridorLink>();
        if (Array(m, ro + 0x10) is (CorridorLinkNode, var ko, var kc))
            for (int i = 0; i < kc; i++)
            {
                int l = ko + i * LinkSize;
                if (l + LinkSize > m.Sys.Length) break;
                List<CorridorEndpoint> Ends(int field)
                {
                    var list = new List<CorridorEndpoint>();
                    if (Array(m, l + field) is (CorridorEndpointNode, var po, var pc))
                        for (int j = 0; j < pc && po + 8 * (j + 1) <= m.Sys.Length; j++) list.Add(new CorridorEndpoint(r.U32(po + 8 * j).ToString("x8"), r.U32(po + 8 * j + 4)));
                    return list;
                }
                links.Add(new CorridorLink(Ends(0x00), Ends(0x10)));
            }
        var (min, max) = Box(segments.SelectMany(s => s.Slices).Select(s => new Vector3(s.Center[0], s.Center[1], s.Center[2])));
        return new CorridorSpline(entry, m.Sys[ro + 0x20] != 0, segments.Sum(s => s.Length), min, max, segments, links);
    }

    public static (List<WaypointRecording> Waypoints, List<CorridorSpline> Corridors) Scan(string root, IReadOnlyList<IndexEntry> index, string archive)
    {
        var waypoints = new ConcurrentBag<WaypointRecording>();
        var corridors = new ConcurrentBag<CorridorSpline>();
        Parallel.ForEach(index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind == ResourceKind.Resource && e.Sub == "7a"), e =>
        {
            try
            {
                var r = e.Load(Path.Combine(root, e.Archive), withGfx: false);
                var h = SceneMeta.RootHash(r);
                if (h is not (WaypointRoot or CorridorRoot)) return;
                var m = new SceneMeta(r);
                string id = $"{e.Archive}@{e.Offset:x}";
                if (h == WaypointRoot && ParseWaypoints(id, m) is { } w) waypoints.Add(w);
                else if (h == CorridorRoot && ParseCorridor(id, m) is { } c) corridors.Add(c);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        return ([.. waypoints.OrderBy(w => w.Entry, StringComparer.Ordinal)], [.. corridors.OrderBy(c => c.Entry, StringComparer.Ordinal)]);
    }
}
