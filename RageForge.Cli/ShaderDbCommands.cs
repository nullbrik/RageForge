/* RAGEFORGE - Shader Database Commands */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Names;
using RageForge.Gta6.Shaders;

static class ShaderDbCommands
{
    public static int? Run(string[] args) => args switch
    {
        ["shader-db", var archive] => Summary(archive),
        ["shader-db", var archive, "--effect", var name] => Effect(archive, name),
        ["shader-db", var archive, "--program", var name] => ProgramInfo(archive, name),
        ["shader-db", var archive, "--link"] => Link(archive),
        _ => null,
    };

    public static void PrintUsage()
    {
        Console.WriteLine("Shader databases:");
        Console.WriteLine("  rageforge shader-db <shaders.rpf>                 Shader databases: programs and effects");
        Console.WriteLine("  rageforge shader-db <shaders.rpf> --effect <name> Techniques, passes, programs, textures and constants of an effect");
        Console.WriteLine("  rageforge shader-db <shaders.rpf> --program <name> Resources and constants of a program, with its compiled cache shaders");
        Console.WriteLine("  rageforge shader-db <shaders.rpf> --link          Join the pipeline cache's shaders to the programs by digest");
    }

    private static ShaderLibrary? Load(string archive)
    {
        if (!File.Exists(archive)) { Console.Error.WriteLine($"File not found: {archive}"); return null; }
        try { return ShaderLibrary.Read(File.ReadAllBytes(archive)); }
        catch (InvalidDataException ex) { Console.Error.WriteLine(ex.Message); return null; }
    }

    private static int Summary(string archive)
    {
        if (Load(archive) is not { } lib) return 1;
        foreach (var d in lib.Databases)
            Console.WriteLine($"database 0x{d.Offset:x} id {d.Id:x16}: {string.Join(", ", d.Sections.Select((s, i) => $"{ShaderLibrary.SectionNames[i]} {s.Count}"))}; {d.Effects}/{d.EffectsStated} effects");
        Console.WriteLine($"{lib.Programs.Count:N0} programs, {lib.Effects.Count:N0} effects");
        foreach (var e in lib.Effects.Take(40))
            Console.WriteLine($"  {e.Name,-40} {e.Techniques.Count,3} techniques {e.Techniques.Sum(t => t.Passes.Count),4} passes");
        return 0;
    }

    private static void Table(VariableTable t, string indent)
    {
        var names = NameDictionary.Current;
        for (int i = 0; i < t.Resources.Count; i++)
        {
            var r = t.Resources[i];
            string label = names.Label(r.Name, NameContext.Param) + (r.Alias != r.Name ? $" (material {names.Label(r.Alias, NameContext.Param)})" : "");
            string slot = r.MaterialTextureSlot is { } m ? $" material slot {m}" : "";
            Console.WriteLine($"{indent}{r.ResourceKind,-14} {label,-48} space {r.Space} register {r.Register}{slot}");
            if (r.IsConstantBuffer)
                foreach (var v in t.MembersOf(i))
                    Console.WriteLine($"{indent}    {v.MemberType,-10} {names.Label(v.Name, NameContext.Param)}{(v.Alias != v.Name ? $" (material {names.Label(v.Alias, NameContext.Param)})" : "")} @ {v.A}");
        }
    }

    private static int Effect(string archive, string name)
    {
        if (Load(archive) is not { } lib) return 1;
        var e = lib.Effects.FirstOrDefault(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        if (e is null) { Console.Error.WriteLine($"No effect '{name}'."); return 1; }
        Console.WriteLine($"{e.Name}  database {e.Database}  loaded size {e.LoadedSize}");
        foreach (var t in e.Techniques)
        {
            Console.WriteLine($"  technique {t.Name}");
            foreach (var p in t.Passes)
            {
                var progs = p.Programs.Select((n, s) => n is { } k && k < e.Programs[s].Length && lib.Program(e, s, e.Programs[s][k]) is { } prog ? $"{ShaderLibrary.SectionNames[s]}={prog.Name}" : null).OfType<string>();
                Console.WriteLine($"    pass {p.Name}: {string.Join("  ", progs)}");
            }
        }
        if (e.Table is { } table)
        {
            Console.WriteLine("  variables:");
            Table(table, "    ");
        }
        return 0;
    }

    private static Ps09Cache? Cache(string archive)
    {
        var entry = Rpf9Carver.ScanArchive(archive, null).FirstOrDefault(x => x.Kind == ResourceKind.Shader);
        return entry is null ? null : Ps09Cache.Parse(RageResource.ReadAll(archive, entry));
    }

    private static Dictionary<string, List<ShaderEntry>> ByDigest(Ps09Cache cache) =>
        cache.Shaders.Where(s => s.Digest is not null).GroupBy(s => Convert.ToHexString(s.Digest!)).ToDictionary(g => g.Key, g => g.ToList());

    private static int ProgramInfo(string archive, string name)
    {
        if (Load(archive) is not { } lib) return 1;
        var hits = lib.Programs.Where(p => p.Name.Equals(name, StringComparison.OrdinalIgnoreCase)).ToList();
        if (hits.Count == 0) { Console.Error.WriteLine($"No program '{name}'."); return 1; }
        var cache = Cache(archive);
        var byDigest = cache is null ? null : ByDigest(cache);
        foreach (var p in hits)
        {
            var digest = lib.Digest(p);
            Console.WriteLine($"{p.Name}  {ShaderLibrary.SectionNames[p.Section]}  model {p.Kind / 10.0:0.0}  id {p.Id:x16}  {p.DataSize:N0} bytes packed  digest {(digest is null ? "-" : Convert.ToHexString(digest))}");
            if (digest is not null && byDigest is not null && byDigest.TryGetValue(Convert.ToHexString(digest), out var compiled))
                Console.WriteLine($"  compiled as cache shader(s) {string.Join(", ", compiled.Select(c => $"#{c.Index} {c.StageTag}"))}  (rageforge shaders <shaders.rpf> <n> [--hlsl])");
            Table(p.Table, "  ");
        }
        return 0;
    }

    private static int Link(string archive)
    {
        if (Load(archive) is not { } lib) return 1;
        if (Cache(archive) is not { } cache) { Console.Error.WriteLine("No PS09 pipeline cache found."); return 1; }
        var byDigest = ByDigest(cache);
        int linked = 0, withDigest = 0;
        var linkedShaders = new HashSet<int>();
        var examples = new List<string>();
        foreach (var p in lib.Programs)
        {
            if (lib.Digest(p) is not { } d) continue;
            withDigest++;
            if (!byDigest.TryGetValue(Convert.ToHexString(d), out var list)) continue;
            linked++;
            foreach (var s in list) linkedShaders.Add(s.Index);
            if (examples.Count < 15) examples.Add($"  {p.Name,-48} -> {string.Join(", ", list.Take(4).Select(s => $"#{s.Index} {s.StageTag}"))}");
        }
        Console.WriteLine($"{lib.Programs.Count:N0} programs ({withDigest:N0} with a digest), {linked:N0} found in the cache; {cache.Shaders.Count(s => s.Digest is not null):N0}/{cache.Shaders.Count:N0} cache shaders have a digest, {linkedShaders.Count:N0} matched");
        foreach (var x in examples) Console.WriteLine(x);
        return 0;
    }
}
