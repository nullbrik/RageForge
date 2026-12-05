/* RAGEFORGE - Audio Bank Index */

using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Text;
using RageForge.Core.Audio;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Audio;

public sealed class AudioBank
{
    public required ulong Offset { get; init; }
    public required ulong Size { get; init; }
    public required uint[] Ids { get; init; }
    public Dictionary<uint, string> Names { get; init; } = [];
}

public sealed class AudioBankIndex
{
    private const uint FileMagic = 0x52464142;
    private const int FileVersion = 2;

    public required string Archive { get; init; }
    public required List<AudioBank> Banks { get; init; }

    public static string Folder(string indexDir) => Path.Combine(indexDir, "audio");

    public static string Stem(string archive) => archive.Replace('/', '_').Replace('\\', '_').Replace(".rpf", "", StringComparison.OrdinalIgnoreCase);

    public static string PathOf(string indexDir, string archive) => Path.Combine(Folder(indexDir), Stem(archive) + ".banks");

    public IEnumerable<(ulong Offset, HashSet<uint> Ids)> IdSets() => Banks.Select(b => (b.Offset, b.Ids.ToHashSet()));

    public static AudioBankIndex Build(string gameRoot, IEnumerable<IndexEntry> entries, string archive, Action<string>? progress = null)
    {
        var path = Path.Combine(gameRoot, archive);
        if (!File.Exists(path)) return new AudioBankIndex { Archive = archive, Banks = [] };
        if (entries.Any(e => e.Kind == ResourceKind.Audio && e.Toc is not null && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)))
            return FromEntries(path, entries, archive, progress);
        using var scan = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16, FileOptions.SequentialScan);
        using var g = RageResource.OpenShared(path);
        long length = scan.Length;
        const int Window = 32 << 20;
        var buf = new byte[Window + 3];
        long @base = 0, skipUntil = 0, reported = 0;
        int carry = 0;
        var banks = new List<AudioBank>();
        while (true)
        {
            int n = 0;
            while (carry + n < buf.Length)
            {
                int r = scan.Read(buf, carry + n, buf.Length - carry - n);
                if (r == 0) break;
                n += r;
            }
            int avail = carry + n;
            if (avail < 4) break;
            var span = buf.AsSpan(0, avail);
            for (int i = 0; ;)
            {
                int rel = span[i..].IndexOf("ADAT"u8);
                if (rel < 0) break;
                int at = i + rel;
                i = at + 1;
                long abs = @base + at;
                if (abs < skipUntil) continue;
                if (Header(g, abs, length) is not { } bank) continue;
                skipUntil = abs + (long)bank.Size;
                banks.Add(bank);
            }
            int consumed = Math.Max(0, avail - 3);
            @base += consumed;
            Buffer.BlockCopy(buf, consumed, buf, 0, avail - consumed);
            carry = avail - consumed;
            if (@base - reported >= 1L << 30)
            {
                reported = @base;
                progress?.Invoke($"{archive}: {@base / (1 << 20):N0} / {length / (1 << 20):N0} MiB, {banks.Count:N0} banks");
            }
            if (n == 0) break;
        }
        return new AudioBankIndex { Archive = archive, Banks = banks };
    }

    private static AudioBankIndex FromEntries(string path, IEnumerable<IndexEntry> entries, string archive, Action<string>? progress)
    {
        var list = entries.Where(e => e.Kind == ResourceKind.Audio && e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase)).ToList();
        progress?.Invoke($"{archive}: reading {list.Count:N0} indexed banks");
        var banks = new ConcurrentBag<AudioBank>();
        Parallel.ForEach(list, e =>
        {
            try
            {
                var all = e.ReadAll(path);
                if (AwcFile.ParseStrict(all) is not { } awc) return;
                banks.Add(new AudioBank { Offset = e.Offset, Size = (ulong)awc.Extent, Ids = [.. awc.Ids], Names = AwcNames.Embedded(all, awc) });
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { }
        });
        return new AudioBankIndex { Archive = archive, Banks = [.. banks.OrderBy(b => b.Offset)] };
    }

    private static AudioBank? Header(FileStream f, long at, long length)
    {
        try
        {
            var first = new byte[16];
            f.Position = at;
            f.ReadExactly(first);
            int hl = AwcFile.HeaderLength(first);
            if (hl < 16 || hl > 4 << 20 || at + hl > length) return null;
            var head = new byte[hl];
            f.Position = at;
            f.ReadExactly(head);
            if (AwcFile.ParseStrict(head) is not { } awc || at + awc.Extent > length) return null;
            var names = new Dictionary<uint, string>();
            for (int i = 0; i < awc.Streams.Count; i++)
                foreach (var c in awc.Streams[i])
                {
                    if (c.Tag != AwcNames.TagName || c.Size <= 0 || c.Size > 1 << 20) continue;
                    var chunk = new byte[c.Size];
                    f.Position = at + c.Offset;
                    f.ReadExactly(chunk);
                    if (AwcNames.Find(chunk, awc.Ids[i]) is { } name)
                    {
                        names[awc.Ids[i]] = name;
                        break;
                    }
                }
            return new AudioBank { Offset = (ulong)at, Size = (ulong)awc.Extent, Ids = [.. awc.Ids], Names = names };
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException)
        {
            return null;
        }
    }

    public void Save(string indexDir)
    {
        var p = PathOf(indexDir, Archive);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        using var w = new BinaryWriter(File.Create(p), Encoding.UTF8);
        w.Write(FileMagic);
        w.Write(FileVersion);
        w.Write(Archive);
        w.Write(Banks.Count);
        foreach (var b in Banks)
        {
            w.Write(b.Offset);
            w.Write(b.Size);
            w.Write(b.Ids.Length);
            foreach (uint id in b.Ids) w.Write(id);
            w.Write(b.Names.Count);
            foreach (var (id, n) in b.Names) { w.Write(id); w.Write(n); }
        }
    }

    public static AudioBankIndex? Load(string indexDir, string archive)
    {
        var p = PathOf(indexDir, archive);
        if (!File.Exists(p)) return null;
        try
        {
            using var r = new BinaryReader(File.OpenRead(p), Encoding.UTF8);
            if (r.ReadUInt32() != FileMagic || r.ReadInt32() != FileVersion) return null;
            string a = r.ReadString();
            int n = r.ReadInt32();
            var banks = new List<AudioBank>(n);
            for (int i = 0; i < n; i++)
            {
                ulong off = r.ReadUInt64(), size = r.ReadUInt64();
                var ids = new uint[r.ReadInt32()];
                for (int k = 0; k < ids.Length; k++) ids[k] = r.ReadUInt32();
                int nn = r.ReadInt32();
                var names = new Dictionary<uint, string>(nn);
                for (int k = 0; k < nn; k++) { uint id = r.ReadUInt32(); names[id] = r.ReadString(); }
                banks.Add(new AudioBank { Offset = off, Size = size, Ids = ids, Names = names });
            }
            return new AudioBankIndex { Archive = a, Banks = banks };
        }
        catch (Exception ex) when (ex is IOException or EndOfStreamException or InvalidDataException or ArgumentOutOfRangeException or OverflowException)
        {
            return null;
        }
    }

    public static AudioBankIndex LoadOrBuild(string gameRoot, string indexDir, IEnumerable<IndexEntry> entries, string archive, Action<string>? progress = null)
    {
        if (Load(indexDir, archive) is { } cached) return cached;
        var built = Build(gameRoot, entries, archive, progress);
        built.Save(indexDir);
        return built;
    }
}
