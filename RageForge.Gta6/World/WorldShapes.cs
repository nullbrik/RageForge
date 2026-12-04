/* RAGEFORGE - World Shapes */

using RageForge.Gta6.Carve;
using RageForge.Gta6.Model;

namespace RageForge.Gta6.World;

public static class WorldShapes
{
    public static DecodedMesh? Mesh(RageResource r)
    {
        if (NavMesh.Probe(r)) return NavMesh.Parse(r) is { Polygons.Length: > 0 } navigation ? navigation.ToMesh() : null;
        if (CollisionBounds.Probe(r)) return CollisionBounds.Parse(r)?.ToMesh();
        return null;
    }
}
