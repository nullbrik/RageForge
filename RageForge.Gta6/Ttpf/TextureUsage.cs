/* RAGEFORGE - Texture Users And BCPack Gaps */

using System.Collections.Concurrent;
using System.Globalization;
using System.Text;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.Ttpf;

public enum GapStatus
{
    Ok,
    LowMip,
    Flat,
    Undecodable,
}

public readonly record struct TextureGap(TtpfStore Store, TtpfTexture Texture, GapStatus Status, uint Mip);

public sealed record UsedMaterial(uint Shader, IReadOnlyList<(uint Param, ulong Texture)> Slots);

public sealed record TextureUser(string Archive, ulong Offset, string Name, int[] Materials);

public sealed class TextureUsers
{
    public const int Version = 1;

    public required IReadOnlyList<UsedMaterial> Materials { get; init; }
    public required IReadOnlyList<TextureUser> Models { get; init; }

    public static string DefaultPath => Path.Combine(GameIndexer.DefaultIndexDir, "texture_users.tsv");

    public static (GapStatus Status, uint Mip) Gap(TtpfStore store, TtpfTexture t)
    {
        if (t.Layout is null) return (GapStatus.Undecodable, 0);
        return store.BestMip(t) switch
        {
            0 => (GapStatus.Ok, 0),
            { } m => (GapStatus.LowMip, m),
            null => (GapStatus.Flat, 0),
        };
    }

    public static IEnumerable<TextureGap> Gaps(IEnumerable<TtpfStore> stores)
    {
        foreach (var s in stores)
            foreach (var t in s.Textures)
            {
                var (status, mip) = Gap(s, t);
                yield return new TextureGap(s, t, status, mip);
            }
    }

    public static TextureUsers Build(string gameRoot, IReadOnlyList<IndexEntry> index, Action<int, int>? progress = null)
    {
        var models = index.Where(e => Categorizer.IsModel(e.Category)).ToList();
        var materials = new Dictionary<string, int>();
        var list = new List<UsedMaterial>();
        var gate = new Lock();
        var users = new ConcurrentBag<TextureUser>();
        int done = 0;
        Parallel.ForEach(models, e =>
        {
            int n = Interlocked.Increment(ref done);
            if (n % 1024 == 0) progress?.Invoke(n, models.Count);
            List<Materials.TextureSlot> slots;
            try { slots = Model.Materials.TextureSlots(e.Load(Path.Combine(gameRoot, e.Archive), withGfx: false)); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException) { return; }
            if (slots.Count == 0) return;
            var ids = new List<int>();
            foreach (var g in slots.GroupBy(s => s.Shader))
            {
                var material = new UsedMaterial(g.First().ShaderName, [.. g.Select(s => (s.Param, s.Texture))]);
                string key = Key(material);
                lock (gate)
                {
                    if (!materials.TryGetValue(key, out int id))
                    {
                        materials[key] = id = list.Count;
                        list.Add(material);
                    }
                    ids.Add(id);
                }
            }
            users.Add(new TextureUser(e.Archive, e.Offset, e.Display, [.. ids]));
        });
        return new TextureUsers
        {
            Materials = list,
            Models = [.. users.OrderBy(u => u.Archive, StringComparer.Ordinal).ThenBy(u => u.Offset)],
        };
    }

    private static string Key(UsedMaterial m) =>
        $"{m.Shader:x8}|{string.Join(',', m.Slots.Select(s => $"{s.Param:x8}:{s.Texture:x16}"))}";

    public Dictionary<ulong, List<(int Material, uint Param)>> ByTexture()
    {
        var map = new Dictionary<ulong, List<(int, uint)>>();
        for (int i = 0; i < Materials.Count; i++)
            foreach (var (param, tex) in Materials[i].Slots)
            {
                if (!map.TryGetValue(tex, out var l)) map[tex] = l = [];
                l.Add((i, param));
            }
        return map;
    }

    public Dictionary<int, List<TextureUser>> ByMaterial()
    {
        var map = new Dictionary<int, List<TextureUser>>();
        foreach (var u in Models)
            foreach (int m in u.Materials.Distinct())
            {
                if (!map.TryGetValue(m, out var l)) map[m] = l = [];
                l.Add(u);
            }
        return map;
    }

    public void Save(string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        using var w = new StreamWriter(path, false, new UTF8Encoding(false));
        w.WriteLine($"v{Version}");
        foreach (var m in Materials)
            w.WriteLine($"M\t{m.Shader:x8}\t{string.Join(',', m.Slots.Select(s => $"{s.Param:x8}:{s.Texture:x16}"))}");
        foreach (var u in Models)
            w.WriteLine($"D\t{u.Archive}\t{u.Offset:x}\t{u.Name}\t{string.Join(',', u.Materials)}");
    }

    public static TextureUsers? Load(string path)
    {
        if (!File.Exists(path)) return null;
        using var r = new StreamReader(path, Encoding.UTF8);
        if (r.ReadLine() != $"v{Version}") return null;
        var materials = new List<UsedMaterial>();
        var models = new List<TextureUser>();
        while (r.ReadLine() is { } line)
        {
            var p = line.Split('\t');
            if (p is ["M", var shader, var slots])
                materials.Add(new UsedMaterial(uint.Parse(shader, NumberStyles.HexNumber),
                    [.. slots.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(s => (uint.Parse(s[..8], NumberStyles.HexNumber), ulong.Parse(s[9..], NumberStyles.HexNumber)))]));
            else if (p is ["D", var archive, var offset, var name, var ids])
                models.Add(new TextureUser(archive, ulong.Parse(offset, NumberStyles.HexNumber), name, [.. ids.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(int.Parse)]));
        }
        return new TextureUsers { Materials = materials, Models = models };
    }
}
