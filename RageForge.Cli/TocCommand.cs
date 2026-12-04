/* RAGEFORGE - CLI Table Of Contents Command */

using RageForge.Gta6.Rpf9;

static class TocCommand
{
    public static int Match(string gameRoot)
    {
        using var cipher = GameCipherClient.TryStart(gameRoot, out string reason);
        if (cipher is null)
        {
            Console.Error.WriteLine($"Table of contents unavailable: {reason}.");
            return 1;
        }
        string indexDir = RageForge.Gta6.Index.GameIndexer.DefaultIndexDir;
        long totalToc = 0, totalMissing = 0, encryptedMissing = 0;
        foreach (var path in RageForge.Gta6.Index.GameIndexer.FindFiles(gameRoot, "*.rpf").OrderBy(p => new FileInfo(p).Length))
        {
            string rel = Path.GetRelativePath(gameRoot, path).Replace(Path.DirectorySeparatorChar, '/');
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var toc = RageForge.Gta6.Index.TocIndex.LoadOrRead(path, rel, indexDir, cipher);
            var carved = RageForge.Gta6.Index.GameIndexer.Load(Path.Combine(indexDir, rel.Replace('/', '_') + ".rfx"))?.Entries ?? [];
            var missing = RageForge.Gta6.Index.TocIndex.Unmatched(toc, carved);
            totalToc += toc.Count;
            totalMissing += missing.Count;
            encryptedMissing += missing.Count(m => m.Entry.Crypto is not null);
            Console.WriteLine($"{rel,-60} toc {toc.Count,8:N0}  carved {carved.Count,8:N0}  only in toc {missing.Count,7:N0} ({missing.Count(m => m.Entry.Crypto is not null):N0} encrypted, {missing.Count(m => m.Entry.ResourceType is not null):N0} resources)  {sw.Elapsed.TotalSeconds:F1} s");
        }
        Console.WriteLine($"total: {totalToc:N0} files in tables of contents, {totalMissing:N0} not found by scanning ({encryptedMissing:N0} encrypted)");
        return 0;
    }

    public static int Run(string gameRoot, string archive, bool read)
    {
        string path = Path.IsPathRooted(archive) ? archive : Path.Combine(gameRoot, archive);
        if (!File.Exists(path))
        {
            Console.Error.WriteLine($"Archive not found: {path}");
            return 1;
        }
        using var cipher = GameCipherClient.TryStart(gameRoot, out string reason);
        if (cipher is null)
        {
            Console.Error.WriteLine($"Table of contents unavailable: {reason}.");
            return 1;
        }
        using var stream = File.OpenRead(path);
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var pending = new Stack<long>([0]);
        int archives = 0, failedArchives = 0, entries = 0, encrypted = 0, resources = 0, withId = 0, readOk = 0, readFailed = 0;
        var failures = new List<string>();
        while (pending.TryPop(out long archiveBase))
        {
            Rpf9Toc toc;
            try
            {
                toc = Rpf9Toc.Read(stream, archiveBase, cipher);
            }
            catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or InvalidOperationException or KeyNotFoundException)
            {
                failedArchives++;
                if (failures.Count < 10) failures.Add($"archive @0x{archiveBase:x}: {ex.Message}");
                continue;
            }
            archives++;
            if (!toc.HasEntries) continue;
            var list = toc.Entries();
            entries += list.Count;
            encrypted += list.Count(e => e.Crypto is not null);
            resources += list.Count(e => e.ResourceType is not null);
            withId += list.Count(e => e.FileId is not null);
            if (read)
                foreach (var e in list)
                {
                    try
                    {
                        Rpf9Toc.ReadFile(stream, archiveBase, e, cipher);
                        readOk++;
                    }
                    catch (Exception ex) when (ex is InvalidDataException or NotSupportedException or InvalidOperationException or KeyNotFoundException or OverflowException)
                    {
                        readFailed++;
                        if (failures.Count < 10) failures.Add($"row {e.Row} @0x{archiveBase + (long)e.Offset:x}: {ex.Message}");
                    }
                }
            foreach (long nested in Rpf9Toc.NestedArchives(stream, archiveBase, list))
                pending.Push(archiveBase + nested);
        }
        Console.WriteLine($"{Path.GetFileName(path)}: {archives} tables of contents read, {failedArchives} failed, {entries:N0} entries ({resources:N0} resources, {encrypted:N0} encrypted, {withId:N0} with a file id) in {sw.Elapsed.TotalSeconds:F1} s");
        if (read) Console.WriteLine($"  files read: {readOk:N0} ok, {readFailed:N0} failed");
        foreach (var f in failures) Console.WriteLine($"  {f}");
        return failedArchives == 0 && readFailed == 0 ? 0 : 2;
    }
}
