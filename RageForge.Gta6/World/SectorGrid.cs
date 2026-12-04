/* RAGEFORGE - Sector Grid */

using System.Numerics;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.World;

public readonly record struct Sector(int X, int Y, uint Zero, uint Bundle, uint Index, ulong MapGroup)
{
    public (Vector2 Min, Vector2 Max) Bounds(float cell) => (new Vector2(X * cell, Y * cell), new Vector2((X + 1) * cell, (Y + 1) * cell));
}

public sealed record SectorGrid(string Entry, List<Sector> Sectors, float CellSize)
{
    public const uint RecordStruct = 0x9c834886;
    public const uint RootStruct = 0xd56f1e2c;
    public const int RecordSize = 32;
    public const float WorldCell = 60f;
    public static readonly float[] LevelCells = [1024f, 1024f, 512f, 512f, 512f, 512f, 60f, 60f];
    private static readonly (uint Name, int Offset, byte Type)[] Layout =
        [(0x9303a5e5, 0, 20), (0x80950108, 4, 20), (0x53149a19, 8, 21), (0x8fab3f0b, 12, 21), (0x56f5c799, 16, 21), (0xf24b342d, 24, 79)];

    public bool IsMapGroups => Sectors.Exists(s => s.MapGroup != 0);

    public int Bundles => Sectors.Select(s => s.Bundle).Distinct().Count();

    public int MapGroups => Sectors.Where(s => s.MapGroup != 0).Select(s => s.MapGroup).Distinct().Count();

    public int Cells => Sectors.Select(s => (s.X, s.Y)).Distinct().Count();

    public (int X0, int Y0, int X1, int Y1)? CellRange => Sectors.Count == 0 ? null
        : (Sectors.Min(s => s.X), Sectors.Min(s => s.Y), Sectors.Max(s => s.X), Sectors.Max(s => s.Y));

    public static (int X, int Y) CellOf(Vector2 p, float cell) => ((int)MathF.Floor(p.X / cell), (int)MathF.Floor(p.Y / cell));

    public static SectorGrid? Parse(string entry, byte[] data)
    {
        if (PsoFile.Parse(data) is not { } pso || !pso.Structs.TryGetValue(RecordStruct, out var schema) || schema.Size != RecordSize) return null;
        foreach (var (name, offset, type) in Layout)
            if (!schema.Members.Any(m => m.Name == name && m.Offset == offset && (byte)m.Type == type)) return null;
        var sectors = new List<Sector>();
        foreach (int o in pso.Objects(RecordStruct))
            sectors.Add(new Sector((int)pso.U32(o), (int)pso.U32(o + 4), pso.U32(o + 8), pso.U32(o + 12), pso.U32(o + 16), pso.U64(o + 24)));
        return sectors.Count == 0 ? null : new SectorGrid(entry, sectors, WorldCell);
    }

    public static List<SectorGrid> Load(IReadOnlyList<IndexEntry> index, string root)
    {
        var candidates = index.Where(e => e.Kind == Carve.ResourceKind.Pso && e.Archive.Equals("levels.rpf", StringComparison.OrdinalIgnoreCase)).ToList();
        var needle = BitConverter.GetBytes(RecordStruct);
        var found = new System.Collections.Concurrent.ConcurrentBag<(ulong Offset, SectorGrid Grid)>();
        Parallel.ForEach(candidates, new ParallelOptions { MaxDegreeOfParallelism = Math.Max(2, Environment.ProcessorCount / 2) }, e =>
        {
            try
            {
                var data = e.ReadAll(Path.Combine(root, e.Archive));
                if (data.AsSpan(0, Math.Min(data.Length, 4096)).IndexOf(needle) >= 0 && Parse(e.Display, data) is { } grid) found.Add((e.Offset, grid));
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
        });
        var grids = found.OrderBy(f => f.Offset).Select(f => f.Grid).ToList();
        if (grids.Count == LevelCells.Length)
            for (int i = 0; i < grids.Count; i++) grids[i] = grids[i] with { CellSize = LevelCells[i] };
        return grids;
    }
}
