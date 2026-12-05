/* RAGEFORGE - Table Of Contents Index */

using RageForge.Gta6.Rpf9;

namespace RageForge.Gta6.Index;

public sealed record TocFile(long ArchiveBase, Rpf9TocEntry Entry)
{
    public long DataStart => ArchiveBase + (long)Entry.Offset + Entry.DataStart;

    public long Start => ArchiveBase + (long)Entry.Offset;
}

public sealed record TocArchive(string Archive, long Length, long Stamp, List<TocFile> Files);

public static class TocIndex
{
    private const int FormatVersion = 1;

    public static string CachePath(string indexDir, string relative) => Path.Combine(indexDir, relative.Replace('/', '_') + ".rft");

    public static List<TocFile> Read(string path, IRpf9Cipher cipher, CancellationToken ct = default)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16);
        var files = new List<TocFile>();
        var pending = new Stack<long>([0]);
        bool first = true;
        while (pending.TryPop(out long archiveBase))
        {
            ct.ThrowIfCancellationRequested();
            List<Rpf9TocEntry> entries;
            List<long> nested;
            try
            {
                var toc = Rpf9Toc.Read(stream, archiveBase, cipher);
                if (!toc.HasEntries)
                {
                    first = false;
                    continue;
                }
                entries = toc.Entries();
                nested = Rpf9Toc.NestedArchives(stream, archiveBase, entries);
            }
            catch (Exception ex) when (!first && ex is InvalidDataException or NotSupportedException or InvalidOperationException or KeyNotFoundException or EndOfStreamException or OverflowException)
            {
                continue;
            }
            first = false;
            var nestedSet = nested.ToHashSet();
            foreach (var e in entries)
                if (!nestedSet.Contains((long)e.Offset))
                    files.Add(new TocFile(archiveBase, e));
            foreach (long n in nested)
                pending.Push(archiveBase + n);
        }
        return files;
    }

    public static TocArchive? Load(string cache, FileInfo archive)
    {
        if (!File.Exists(cache)) return null;
        try
        {
            using var fs = new FileStream(cache, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using var r = new BinaryReader(fs);
            if (!r.ReadBytes(4).AsSpan().SequenceEqual("RFTC"u8) || r.ReadInt32() != FormatVersion) return null;
            string name = r.ReadString();
            long length = r.ReadInt64(), stamp = r.ReadInt64();
            if (length != archive.Length || stamp != archive.LastWriteTimeUtc.Ticks) return null;
            int count = r.ReadInt32();
            var files = new List<TocFile>(count);
            for (int i = 0; i < count; i++)
                files.Add(ReadFile(r));
            return new TocArchive(name, length, stamp, files);
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    public static void Save(TocArchive index, string cache)
    {
        var tmp = cache + ".tmp";
        using (var fs = File.Create(tmp))
        using (var w = new BinaryWriter(fs))
        {
            w.Write("RFTC"u8);
            w.Write(FormatVersion);
            w.Write(index.Archive);
            w.Write(index.Length);
            w.Write(index.Stamp);
            w.Write(index.Files.Count);
            foreach (var file in index.Files)
                WriteFile(w, file);
        }
        File.Move(tmp, cache, overwrite: true);
    }

    private static TocFile ReadFile(BinaryReader r)
    {
        long archiveBase = r.ReadInt64();
        uint row = r.ReadUInt32();
        ulong offset = r.ReadUInt64(), stored = r.ReadUInt64(), unpacked = r.ReadUInt64();
        uint flags = r.ReadUInt32();
        uint? type = r.ReadBoolean() ? r.ReadUInt32() : null;
        ulong? id = r.ReadBoolean() ? r.ReadUInt64() : null;
        Rpf9CryptoRecord? crypto = r.ReadBoolean()
            ? new Rpf9CryptoRecord(r.ReadUInt32(), r.ReadUInt16(), r.ReadBytes(16), r.ReadUInt64(), r.ReadUInt64(), r.ReadUInt64(), r.ReadUInt64())
            : null;
        return new TocFile(archiveBase, new Rpf9TocEntry(row, offset, flags, stored, unpacked, crypto, type, id));
    }

    private static void WriteFile(BinaryWriter w, TocFile file)
    {
        var (archiveBase, e) = file;
        w.Write(archiveBase);
        w.Write(e.Row);
        w.Write(e.Offset);
        w.Write(e.Stored);
        w.Write(e.Unpacked);
        w.Write(e.Flags);
        w.Write(e.ResourceType is not null);
        if (e.ResourceType is { } type) w.Write(type);
        w.Write(e.FileId is not null);
        if (e.FileId is { } id) w.Write(id);
        w.Write(e.Crypto is not null);
        if (e.Crypto is { } c)
        {
            w.Write(c.KeyId);
            w.Write(c.Kind);
            w.Write(c.Iv);
            w.Write(c.First);
            w.Write(c.On);
            w.Write(c.Off);
            w.Write(c.Tail);
        }
    }

    public static List<TocFile> LoadOrRead(string path, string relative, string indexDir, IRpf9Cipher? cipher, CancellationToken ct = default)
    {
        var info = new FileInfo(path);
        string cache = CachePath(indexDir, relative);
        if (Load(cache, info) is { } cached) return cached.Files;
        if (cipher is null) return [];
        var files = Read(path, cipher, ct);
        Directory.CreateDirectory(indexDir);
        Save(new TocArchive(relative, info.Length, info.LastWriteTimeUtc.Ticks, files), cache);
        return files;
    }

    private const int ExtrasVersion = 1;

    public static string ExtrasPath(string indexDir, string relative) => Path.Combine(indexDir, relative.Replace('/', '_') + ".rfe");

    public static List<IndexEntry>? LoadExtras(string cache, FileInfo archive)
    {
        if (!File.Exists(cache)) return null;
        try
        {
            using var fs = new FileStream(cache, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
            using var r = new BinaryReader(fs);
            if (!r.ReadBytes(4).AsSpan().SequenceEqual("RFTE"u8) || r.ReadInt32() != ExtrasVersion) return null;
            string name = r.ReadString();
            if (r.ReadInt64() != archive.Length || r.ReadInt64() != archive.LastWriteTimeUtc.Ticks) return null;
            int count = r.ReadInt32();
            var pool = new Dictionary<string, string>(StringComparer.Ordinal);
            string Shared(string v) => pool.TryGetValue(v, out var x) ? x : pool[v] = v;
            var entries = new List<IndexEntry>(count);
            for (int i = 0; i < count; i++)
            {
                var e = GameIndexer.ReadEntry(r, name, Shared);
                entries.Add(new IndexEntry
                {
                    Archive = e.Archive, Offset = e.Offset, Size = e.Size, Kind = e.Kind, Sub = e.Sub, Name = e.Name, Tag = e.Tag, Category = e.Category,
                    Streams = e.Streams, Bounds = e.Bounds, Children = e.Children, Archetypes = e.Archetypes, Toc = ReadFile(r),
                });
            }
            return entries;
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or InvalidDataException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    private static void SaveExtras(string cache, string relative, FileInfo archive, List<IndexEntry> entries)
    {
        var tmp = cache + ".tmp";
        using (var fs = File.Create(tmp))
        using (var w = new BinaryWriter(fs))
        {
            w.Write("RFTE"u8);
            w.Write(ExtrasVersion);
            w.Write(relative);
            w.Write(archive.Length);
            w.Write(archive.LastWriteTimeUtc.Ticks);
            w.Write(entries.Count);
            foreach (var e in entries)
            {
                GameIndexer.WriteEntry(w, e);
                WriteFile(w, e.Toc!);
            }
        }
        File.Move(tmp, cache, overwrite: true);
    }

    public static List<IndexEntry> Extras(string path, string relative, string indexDir, IReadOnlyList<IndexEntry> carved, IRpf9Cipher? cipher, CancellationToken ct = default)
    {
        var info = new FileInfo(path);
        string cache = ExtrasPath(indexDir, relative);
        if (LoadExtras(cache, info) is { } cached) return cached;
        if (cipher is null) return [];
        var missing = Unmatched(LoadOrRead(path, relative, indexDir, cipher, ct), carved);
        var described = new (Carve.ResourceKind Kind, string Sub, string Ext, GameIndexer.Description? Info)[missing.Count];
        Parallel.For(0, missing.Count, new ParallelOptions { CancellationToken = ct }, () => Carve.RageResource.OpenShared(path), (i, _, fs) =>
        {
            var f = missing[i];
            try
            {
                var (first, _) = Rpf9Toc.ReadParts(fs, f.ArchiveBase, f.Entry, cipher, false);
                if (f.Entry.ResourceType is { } type)
                    described[i] = (Carve.ResourceKind.Resource, type.ToString("x"), "rsc", GameIndexer.Describe(Carve.RageResource.FromPages(first, []), (ulong)f.DataStart));
                else
                {
                    var (kind, sub, ext) = Carve.Classify.Of(first.AsSpan(0, Math.Min(first.Length, 512)));
                    described[i] = (kind, sub, ext, null);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                described[i] = f.Entry.ResourceType is { } type
                    ? (Carve.ResourceKind.Resource, type.ToString("x"), "rsc", null)
                    : (Carve.ResourceKind.Bin, "0", "bin", null);
            }
            return fs;
        }, fs => fs.Dispose());

        var models = new Dictionary<uint, string>();
        foreach (var e in carved)
            if (e.Tag is "dr" or "ft")
                models.TryAdd(Core.Hashing.Joaat.Hash(e.Name), e.Name);
        foreach (var d in described)
            if (d.Info is { Tag: "dr" or "ft", Name: { } n })
                models.TryAdd(Core.Hashing.Joaat.Hash(n), n);

        var entries = new List<IndexEntry>(missing.Count);
        for (int i = 0; i < missing.Count; i++)
        {
            var f = missing[i];
            var (kind, sub, ext, about) = described[i];
            ulong at = (ulong)f.DataStart;
            string? tag = about?.Tag;
            string name = about switch
            {
                { Placement: { } mp } => GameIndexer.PlacementLabel(mp.Archetypes, models, at),
                { Name: { } n } => n,
                _ => kind == Carve.ResourceKind.Resource ? $"res_{at:x}_r{sub}" : $"{ext}_{at:x}",
            };
            if (about?.Placement is { } placement) tag = placement.Interior ? "it" : "mp";
            entries.Add(new IndexEntry
            {
                Archive = relative,
                Offset = at,
                Size = f.Entry.Unpacked,
                Kind = kind,
                Sub = sub,
                Name = name,
                Tag = tag,
                Category = Categorizer.Of(kind, name, tag, about?.Skeleton),
                Streams = [],
                Bounds = about?.Placement?.Bounds ?? default,
                Children = about?.Children,
                Archetypes = about?.Archetypes,
                Toc = f,
            });
        }
        Directory.CreateDirectory(indexDir);
        SaveExtras(cache, relative, info, entries);
        return entries;
    }

    public static List<TocFile> Unmatched(IEnumerable<TocFile> files, IEnumerable<IndexEntry> carved)
    {
        var starts = new HashSet<ulong>(carved.Select(e => e.Offset));
        return [.. files.Where(f => !starts.Contains((ulong)f.Start) && !starts.Contains((ulong)f.DataStart))];
    }
}
