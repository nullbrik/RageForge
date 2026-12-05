/* RAGEFORGE - World Layers */

using System.Numerics;
using RageForge.Gta5.Maps;
using RageForge.Render;

namespace RageForge.Gui.Controls;

public static class WorldLayers
{
    public const float PlacedLightScale = 0.35f;

    public static Vector3 ToYUp(Vector3 zUp) => new(zUp.X, zUp.Z, -zUp.Y);

    public static uint IntensityByte(float intensity) => (uint)Math.Clamp(intensity * PlacedLightScale / 96f * 255f, 1f, 255f);

    public static List<WorldLightVolume>? Volumes(IReadOnlyList<Gta5LodLight>? lights)
    {
        if (lights is null) return null;
        var list = new List<WorldLightVolume>(lights.Count);
        foreach (var l in lights)
        {
            float falloff = l.Info.Falloff;
            int type = l.Info.Type;
            if (falloff <= 0f || type is not (1 or 2 or 4)) continue;
            float inner = l.Info.ConeInnerAngle * 0.012319971f, outer = l.Info.ConeOuterAngleOrCapExt * 0.012319971f;
            if (type == 4) outer = l.Info.ConeOuterAngleOrCapExt * 0.25f;
            uint v = l.Rgbi;
            float intensity = (v >> 24) / 255f * 96f;
            var colour = new Vector3((v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF) / 255f * intensity;
            if (colour == Vector3.Zero) continue;
            bool cone = type == 2 && outer < 1.4f;
            float radius = (falloff + (type == 4 ? outer : 0f)) * 1.05f;
            list.Add(new WorldLightVolume(ToYUp(l.Position), falloff, ToYUp(l.Info.Direction), type, colour, l.Info.FalloffExponent, inner, outer, radius, cone));
        }
        return list;
    }

    public static float[]? Sprites(float[]? source)
    {
        if (source is not { Length: >= 4 }) return null;
        var data = new float[source.Length - source.Length % 4];
        for (int i = 0; i + 3 < data.Length; i += 4)
        {
            data[i] = source[i];
            data[i + 1] = source[i + 2];
            data[i + 2] = -source[i + 1];
            data[i + 3] = source[i + 3];
        }
        return data;
    }

    public static float[]? WaterMesh(float[]? source)
    {
        if (source is not { Length: >= 9 }) return null;
        var data = new float[source.Length - source.Length % 3];
        for (int i = 0; i + 2 < data.Length; i += 3)
        {
            data[i] = source[i];
            data[i + 1] = source[i + 2];
            data[i + 2] = -source[i + 1];
        }
        return data;
    }
}
