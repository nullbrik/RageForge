/* RAGEFORGE - RDR2 Model Files */

using RageForge.Rdr2.Names;

namespace RageForge.Rdr2.Resources;

public sealed record Rdr2Part(string Name, Rdr2Drawable Drawable, uint Hash = 0);

public static class Rdr2Models
{
    public const int DrawableVersion = 162;
    public const int FragmentVersion = 186;

    public static bool IsModel(string extension) => extension is ".ydr" or ".ydd" or ".yft";

    public static List<Rdr2Part> Load(Rsc8Resource r, string extension, string fileName, Rdr2Names? names = null, bool allLods = false)
    {
        var root = Rsc8Resource.VirtualBase;
        var stem = Path.GetFileNameWithoutExtension(fileName);
        switch (extension)
        {
            case ".ydr":
                return [new Rdr2Part(stem, Rdr2Drawable.Read(r, root, stem, allLods))];
            case ".ydd":
                var hashes = Rsc8Arrays.U32s(r, root + 0x20);
                var pointers = Rsc8Arrays.Pointers(r, root + 0x30);
                var parts = new List<Rdr2Part>();
                for (int i = 0; i < pointers.Count; i++)
                {
                    if (!r.IsValid(pointers[i])) continue;
                    string name = i < hashes.Count ? names?.Find(hashes[i]) ?? $"0x{hashes[i]:X8}" : $"{stem}_{i}";
                    parts.Add(new Rdr2Part(name, Rdr2Drawable.Read(r, pointers[i], name, allLods), i < hashes.Count ? hashes[i] : 0));
                }
                return parts;
            case ".yft":
                ulong drawable = r.U64(root + 0x20);
                if (!r.IsValid(drawable))
                    throw new InvalidDataException($"{fileName}: fragment has no drawable.");
                string fragName = r.String(r.U64(root + 0x40)) is { Length: > 0 } fn ? fn : stem;
                return [new Rdr2Part(fragName, Rdr2Drawable.Read(r, drawable, fragName, allLods))];
            default:
                throw new NotSupportedException($"{extension} is not a model.");
        }
    }
}
