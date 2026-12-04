/* RAGEFORGE - Drawable */

using RageForge.Rage.Resources;

namespace RageForge.Rage.Models;

public sealed record Drawable
{
    public required string Name { get; init; }
    public uint NameHash { get; init; }
    public required IReadOnlyList<Mesh> Meshes { get; init; }
    public required IReadOnlyList<Material> Materials { get; init; }
    public Skeleton? Skeleton { get; init; }

    public Material? MaterialOf(Mesh mesh) => mesh.Material >= 0 && mesh.Material < Materials.Count ? Materials[mesh.Material] : null;
}

public interface IDrawableReader
{
    bool CanRead(string extension);
    IReadOnlyList<Drawable> Read(IResource resource, string extension);
}
