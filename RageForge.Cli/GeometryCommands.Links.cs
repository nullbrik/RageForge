/* RAGEFORGE - Archetype Link Command */

using RageForge.Gta6.Index;
using RageForge.Gta6.World;

static partial class GeometryCommands
{
    public static int LinkArchetypes(string root, IReadOnlyList<IndexEntry> index)
    {
        var (links, stats) = ArchetypeLinks.Build(index, root, new CountProgress(p => Progress("drawable bounds", p)));
        Console.Error.WriteLine();
        Directory.CreateDirectory(GameIndexer.DefaultIndexDir);
        string path = ArchetypeLinks.PathIn(GameIndexer.DefaultIndexDir);
        ArchetypeLinks.Save(path, links, stats);
        Console.WriteLine($"{stats.Archetypes:N0} archetypes, {stats.Unresolved:N0} without a model; {stats.CandidateDrawables:N0} candidate drawables; linked {stats.ByBox:N0} by bounding box, "
            + $"{stats.ByBoxAndName:N0} by bounding box and name, {stats.ByName:N0} by guessed name; {stats.Ambiguous:N0} ambiguous, {stats.Degenerate:N0} degenerate; {stats.NamesGuessed:N0} names guessed -> {path}");
        foreach (var l in links)
            Console.WriteLine($"  {l.Archetype:x8} {l.Name ?? "-",-40} {l.Match}{(l.Archive is null ? string.Empty : $" -> {l.Archive}@{l.Offset:x}")}");
        return 0;
    }
}
