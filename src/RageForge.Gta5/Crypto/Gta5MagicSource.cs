/* RAGEFORGE - GTA V Magic Source */

using System.Buffers.Binary;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;
using System.Resources;

namespace RageForge.Gta5.Crypto;

public static class Gta5MagicSource
{
    private const string ResourceKey = "magic";

    public static byte[] Read(string path)
    {
        if (!File.Exists(path))
            throw new FileNotFoundException($"Magic source not found: {path}", path);
        return Path.GetExtension(path).Equals(".dll", StringComparison.OrdinalIgnoreCase)
            ? FromAssembly(path)
            : File.ReadAllBytes(path);
    }

    private static byte[] FromAssembly(string path)
    {
        using var pe = new PEReader(File.OpenRead(path));
        if (!pe.HasMetadata || pe.PEHeaders.CorHeader is not { } cor)
            throw new InvalidDataException($"{path} is not a .NET assembly.");
        var md = pe.GetMetadataReader();
        var dir = pe.GetSectionData(cor.ResourcesDirectory.RelativeVirtualAddress);

        foreach (var handle in md.ManifestResources)
        {
            var res = md.GetManifestResource(handle);
            if (!res.Implementation.IsNil)
                continue;
            if (!md.GetString(res.Name).EndsWith(".resources", StringComparison.OrdinalIgnoreCase))
                continue;

            var blob = dir.GetContent((int)res.Offset, 4);
            int length = BinaryPrimitives.ReadInt32LittleEndian(blob.AsSpan());
            var content = dir.GetContent((int)res.Offset + 4, length);

            using var reader = new ResourceReader(new MemoryStream(content.ToArray()));
            try
            {
                reader.GetResourceData(ResourceKey, out _, out var data);
                int size = BinaryPrimitives.ReadInt32LittleEndian(data);
                return data.AsSpan(4, size).ToArray();
            }
            catch (ArgumentException)
            {
            }
        }
        throw new InvalidDataException($"No '{ResourceKey}' resource in {path}.");
    }
}
