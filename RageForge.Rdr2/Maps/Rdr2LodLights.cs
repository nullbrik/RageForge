/* RAGEFORGE - RDR2 LOD Lights */

using System.Buffers.Binary;
using System.Numerics;

namespace RageForge.Rdr2.Maps;

public readonly record struct Rdr2DistantLight(Vector3 Position, uint Colour, float Intensity)
{
    public byte R => (byte)Colour;
    public byte G => (byte)(Colour >> 8);
    public byte B => (byte)(Colour >> 16);
}

public readonly record struct Rdr2LodLight(Vector3 Direction, float Falloff, float FalloffExponent, uint TimeAndStateFlags,
    byte ConeInnerAngle, byte ConeOuterAngleOrCapExt, byte CoronaIntensity)
{
    public int Type => (int)((TimeAndStateFlags >> 26) & 7);

    public bool IsOnAt(int hour) => (TimeAndStateFlags & 0xFFFFFF) == 0 || (TimeAndStateFlags & (1u << (((hour % 24) + 24) % 24))) != 0;
}

public sealed record Rdr2MapLights(Rdr2DistantLight[] Distant, Rdr2LodLight[] Lod)
{
    public static readonly Rdr2MapLights Empty = new([], []);

    public bool IsEmpty => Distant.Length == 0 && Lod.Length == 0;
}

public static class Rdr2LodLights
{
    public const uint LodLightsSoa = 0x69C2C0FA;
    public const uint DistantLodLightsSoa = 0xB0199551;

    public const uint Direction = 0x34DF9828;
    public const uint Falloff = 0xCC6806E8;
    public const uint FalloffExponent = 0x2BB342BA;
    public const uint TimeAndStateFlags = 0xB983BBE6;
    public const uint ConeInnerAngle = 0x455C3938;
    public const uint ConeOuterAngleOrCapExt = 0xBC76ACC0;
    public const uint CoronaIntensity = 0x88A2B1FB;

    public const uint Position = 0x01166164;
    public const uint Colour = 0x94720DEC;
    public const uint Intensity = 0xEFCD993D;

    public static Rdr2MapLights Read(Rsc8Meta meta)
    {
        if (meta.Root is not { } root || root.Type.Name != Rdr2MapData.MapDataType) return Rdr2MapLights.Empty;
        var distant = root.Struct(DistantLodLightsSoa) is { } d ? ReadDistant(d) : [];
        var lod = root.Struct(LodLightsSoa) is { } l ? ReadLod(l) : [];
        return distant.Length == 0 && lod.Length == 0 ? Rdr2MapLights.Empty : new Rdr2MapLights(distant, lod);
    }

    private static Rdr2DistantLight[] ReadDistant(Rsc8MetaObject soa)
    {
        var positions = soa.Items(Position, 12);
        var colours = soa.Items(Colour, 4);
        var intensities = soa.Items(Intensity, 4);
        int n = Math.Min(positions.Length / 12, colours.Length / 4);
        var lights = new Rdr2DistantLight[n];
        for (int i = 0; i < n; i++)
            lights[i] = new Rdr2DistantLight(Vec3(positions, i * 12), U32(colours, i * 4), i * 4 + 4 <= intensities.Length ? F32(intensities, i * 4) : 0f);
        return lights;
    }

    private static Rdr2LodLight[] ReadLod(Rsc8MetaObject soa)
    {
        var directions = soa.Items(Direction, 12);
        var falloff = soa.Items(Falloff, 4);
        var exponent = soa.Items(FalloffExponent, 4);
        var flags = soa.Items(TimeAndStateFlags, 4);
        var inner = soa.Items(ConeInnerAngle, 1);
        var outer = soa.Items(ConeOuterAngleOrCapExt, 1);
        var corona = soa.Items(CoronaIntensity, 1);
        int n = new[] { directions.Length / 12, falloff.Length / 4, exponent.Length / 4, flags.Length / 4, inner.Length, outer.Length, corona.Length }.Min();
        var lights = new Rdr2LodLight[n];
        for (int i = 0; i < n; i++)
            lights[i] = new Rdr2LodLight(Vec3(directions, i * 12), F32(falloff, i * 4), F32(exponent, i * 4), U32(flags, i * 4), inner[i], outer[i], corona[i]);
        return lights;
    }

    private static uint U32(byte[] d, int at) => BinaryPrimitives.ReadUInt32LittleEndian(d.AsSpan(at));

    private static float F32(byte[] d, int at) => BinaryPrimitives.ReadSingleLittleEndian(d.AsSpan(at));

    private static Vector3 Vec3(byte[] d, int at) => new(F32(d, at), F32(d, at + 4), F32(d, at + 8));
}
