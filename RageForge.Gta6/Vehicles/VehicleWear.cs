/* RAGEFORGE - Vehicle Wear */

using System.Text.Json.Nodes;
using RageForge.Gta6.World;

namespace RageForge.Gta6.Vehicles;

public sealed record PartWearBytes
{
    public byte Amount { get; init; }
    public byte[] Scale { get; } = new byte[3];
    public byte[] Bias { get; } = new byte[3];
    public byte[] Gamma { get; } = new byte[3];
    public byte[] Start { get; } = new byte[3];
    public byte[] Width { get; } = new byte[3];
    public byte[] Primer { get; } = new byte[3];
    public byte[] PrimerBias { get; } = new byte[3];
    public byte[] PrimerGamma { get; } = new byte[3];
    public byte PrimerCross { get; set; }
    public byte PrimerStart { get; set; }
    public byte PrimerWidth { get; set; }
    public bool PrimerOnWearMask { get; set; }
    public byte PrimerGradientStart { get; set; }
    public byte PrimerGradientWidth { get; set; }
    public byte D4Scale { get; set; }
    public byte D4Start { get; set; }
    public byte D4Width { get; set; }
    public byte[] W2Start { get; } = new byte[4];
    public byte[] W2Width { get; } = new byte[4];
    public byte[] W2Divisor { get; } = new byte[4];
    public byte EdgeIntensity { get; set; }
    public byte EdgeStart { get; set; }
    public byte EdgeEnd { get; set; }
    public byte CoatLoss { get; set; }
    public byte[] Dust { get; } = new byte[16];
}

public static class VehicleWear
{
    public static readonly float[] LevelWear = [15f, 150f, 197f, 211f, 239f, 239f];
    public static readonly uint[][] WearControl = [[0x262c839d, 0xb18a6db5, 0x1b6a3e09], [0x9b826e47, 0x1e688003, 0x1c58826f], [0xb770a627, 0xf97f84c3, 0x4d46aee9]];
    public static readonly uint[][] WearWindow = [[0x8f02219f, 0x7a2d3f04], [0x9d7c73e7, 0x1170352b], [0x39abac47, 0x9970c52a]];
    public static readonly uint[][] W2Window = [[0x951a7677, 0xb58896f4], [0x87df7517, 0x7c999233], [0x4549efed, 0x8c27314e], [0xbe3b1bd2, 0x0ee092f0]];
    public static readonly uint[][] W2Activation = [[0x8482c039, 0x4cacba9c], [0x851c6b0b, 0xac8e3a46], [0x91c6845f, 0x9ae016ea], [0x80c7dae3, 0x356e05be]];
    public static readonly uint[] W2Divisor = [0xfcf8c89c, 0xeeee2c87, 0xd948013b, 0xa21f3ea9];
    public const uint D4Scale = 0xf86ce666;
    public static readonly uint[] D4Window = [0xeb7223d6, 0xd54c040a];
    public const uint PresetEdge = 0x7f1fe0a2;
    public const uint AgeCoatLoss = 0xaa7d4fbd;
    public static readonly uint[] AgeWear = [0x4e71efc8, 0xb5fcdec9];
    public static readonly uint[][] PrimerControl = [[0x9ed9875c, 0x90824e97, 0xdf7be5cf], [0xc74bd840, 0x4eb87881, 0x26007b2d], [0x4a7f5ea9, 0x601bdcc6, 0xad2cb19a]];
    public static readonly uint[] PrimerWindow = [0x70b0608e, 0xf47f68a1];
    public const uint PrimerCross = 0x8ed71149;
    public const uint PrimerOnWearMask = 0xeff390bd;
    public static readonly uint[] RangeLinks = [0x02a27216, 0x879774bd];
    public static readonly uint[][] RangeScale = [[0x0904e7f5, 0xa3f655bd, 0x17fe6786], [0x30a62d96, 0x7cdc2a90, 0x0d166a4e]];
    public static readonly uint[][] RangeBias = [[0x9d9ec6c9, 0xfb2b7f54, 0xf0fb4e0e], [0x19006c48, 0xc5801a83, 0x77d2db40]];
    public static readonly uint[][] RangeGamma = [[0x954382a0, 0x7e3dffd5, 0xaa03fd91], [0x87f89264, 0xc82d2173, 0x483f35b8]];
    public static readonly string[][] AgeCurves =
    [
        ["c8482ad4", "e50025b1", "sunBleachStart", "sunBleachEnd", "3ef91ac2"],
        ["baseBleachMin", "baseBleachMax", "baseBleachStart", "baseBleachEnd", "63ab1a06"],
        ["db62bdc3", "a53b57b9", "6a4efd46", "ded82b1b", "a1a33c04"],
        ["90294599", "38c12016", "cec65eaa", "16356415", "e921e50c"],
        ["1da6a331", "5b934fe3", "redScratchStart", "redScratchEnd", "d1f62b9a"],
        ["a1e80b6a", "46123d7b", "blueScratchStart", "blueScratchEnd", "79d86748"],
        ["0c9cba21", "8c08b137", "1978a268", "1dce80e3", "aac54cc0"],
        ["5ccb8f95", "7a78f02e", "8ed733ec", "90baf5cf", "8243d8af"],
    ];
    public static readonly string[] AgeDustBits = ["6d9d81b3", "f4c2b82b", "32e128c3", "0e6ac3da", "6a2b9ab4", "11379ec6", "3ca53c6d", "2d6ae1aa", "a06d3fe0"];
    public static readonly string[] DustGains = ["91b26647", "cf9f9929", "inclineComponentsScale"];
    public static readonly string[] ScratchSigns = ["193c7eb1", "2c04933e"];
    private static readonly float ByteUnit = BitConverter.UInt32BitsToSingle(0x3b808081);

    private static JsonNode? Field(JsonObject o, uint hash) => o[FieldNames.Of(hash)];

    private static JsonNode? Named(JsonObject o, string name) => o[FieldNames.Of(FieldNames.Hash(name))] ?? o[name];

    private static JsonNode? Key(JsonObject o, string key) =>
        key.Length == 8 && uint.TryParse(key, System.Globalization.NumberStyles.HexNumber, System.Globalization.CultureInfo.InvariantCulture, out var h) ? Field(o, h) ?? o[key] : Named(o, key);

    private static float? F(JsonNode? n) => MetaJson.F(n);

    private static JsonObject? Record(VehicleLookLibrary library, string kind, uint hash) =>
        hash != 0 && library.WearRecords.TryGetValue(kind, out var map) ? map.GetValueOrDefault(hash) : null;

    private static uint Link(JsonObject o, uint hash) => MetaJson.U(Field(o, hash)) ?? 0;

    public static float[][] RangeMid(JsonObject? r)
    {
        if (r is null) return [[1, 1, 1], [0, 0, 0], [1, 1, 1]];
        float V(uint h) => (F(Field(r, h)) ?? 0) / 255f;
        float[] Mid(uint[][] t) => [.. Enumerable.Range(0, 3).Select(c => (V(t[0][c]) + V(t[1][c])) * 0.5f)];
        return [Mid(RangeScale), Mid(RangeBias), Mid(RangeGamma)];
    }

    private static byte Trunc(float x) => (byte)(Math.Clamp(x, 0, 1) * 255);

    private static byte Wrap(float x) => unchecked((byte)(int)(x * 255));

    public static PartWearBytes? Of(PartLook part, VehicleLookLibrary library)
    {
        if (part.WearLevel < 0 || part.WearLevel == 255) return null;
        int level = Math.Min(part.WearLevel, 5);
        var preset = library.Ladders.TryGetValue(part.Ladder, out var ladder) && level < ladder.Presets.Count ? library.Presets.GetValueOrDefault(ladder.Presets[level])?.Record : null;
        uint age = preset is null ? 0 : Link(preset, VehicleLookLibrary.PresetAge);
        var ageRecord = Record(library, "ages", age);
        var rangeRecord = Record(library, "age_ranges", age);
        float? fromAge = ageRecord is not null && F(Field(ageRecord, AgeWear[0])) is { } a0 && F(Field(ageRecord, AgeWear[1])) is { } a1 ? (a0 + a1) * 0.5f : null;
        float? fromRange = rangeRecord is not null && F(Named(rangeRecord, "minWear")) is { } r0 && F(Named(rangeRecord, "maxWear")) is { } r1 ? (r0 + r1) * 0.5f / 255f : null;
        float v0 = Math.Clamp(fromAge ?? fromRange ?? LevelWear[level] / 255f, 0, 1);
        var o = new PartWearBytes { Amount = (byte)(v0 * 255 + 0.5f) };
        if (preset is null || v0 <= 0.1f) return o;
        float B(uint h) => (F(Field(preset, h)) ?? 0) * ByteUnit;
        var ra = RangeMid(Record(library, "colour_ranges", Link(preset, RangeLinks[0])));
        var rb = RangeMid(Record(library, "colour_ranges", Link(preset, RangeLinks[1])));
        for (int c = 0; c < 3; c++)
        {
            float i = B(PrimerControl[c][0]), s = B(PrimerControl[c][1]), e = B(PrimerControl[c][2]);
            float k = v0 * i * Math.Clamp((v0 - s) / Math.Max(e - s, 1e-4f), 0, 1);
            o.Primer[c] = Trunc(rb[0][c] * k);
            o.PrimerBias[c] = Trunc(rb[1][c] * k);
            o.PrimerGamma[c] = Trunc(rb[2][c]);
        }
        float ps = B(PrimerWindow[0]), pe = B(PrimerWindow[1]);
        o.PrimerStart = Trunc(ps);
        o.PrimerWidth = Wrap(pe - ps);
        o.PrimerCross = Trunc(B(PrimerCross));
        o.PrimerOnWearMask = Field(preset, PrimerOnWearMask) is JsonValue flag && flag.TryGetValue<bool>(out var on) && on;
        float G(string name) => (F(Named(preset, name)) ?? 0) * ByteUnit;
        o.PrimerGradientStart = Trunc(G("primerGradientStart"));
        o.PrimerGradientWidth = Wrap(G("primerGradientEnd") - G("primerGradientStart"));
        for (int c = 0; c < 3; c++)
        {
            float i = B(WearControl[c][0]), s = B(WearControl[c][1]), e = B(WearControl[c][2]);
            float k = v0 * i * Math.Clamp((v0 - s) / Math.Max(e - s, 1e-4f), 0, 1);
            o.Scale[c] = Trunc(ra[0][c] * k);
            o.Bias[c] = Trunc(ra[1][c] * k);
            o.Gamma[c] = Trunc(ra[2][c]);
            float ws = B(WearWindow[c][0]), we = B(WearWindow[c][1]);
            o.Start[c] = Trunc(ws);
            o.Width[c] = Trunc(Math.Max(we - ws, 1e-4f));
        }
        o.D4Scale = (byte)(v0 * B(D4Scale) * 255 + 0.5f);
        float ds = B(D4Window[0]), de = B(D4Window[1]);
        o.D4Start = Trunc(ds);
        o.D4Width = Trunc(Math.Max(de - ds, 1e-4f));
        for (int c = 0; c < 4; c++)
        {
            float s = B(W2Activation[c][0]), e = B(W2Activation[c][1]);
            float act = Math.Clamp((v0 - s) / Math.Max(e - s, 1e-4f), 0, 1);
            float lo = act * B(W2Window[c][0]);
            o.W2Start[c] = Wrap(lo);
            o.W2Width[c] = Wrap(MathF.FusedMultiplyAdd(act, B(W2Window[c][1]), -lo));
            o.W2Divisor[c] = (byte)(F(Field(preset, W2Divisor[c])) ?? 0);
        }
        if (Record(library, "edges", Link(preset, PresetEdge)) is { } edge)
        {
            float E(string name) => F(Named(edge, name)) ?? 0;
            o.EdgeIntensity = (byte)(Math.Clamp(E("edgeIntensity"), 0, 1) * 255 + 0.5f);
            o.EdgeStart = Wrap(E("edgeStart"));
            o.EdgeEnd = Wrap(E("edgeEnd"));
        }
        float loss = ageRecord is not null ? F(Field(ageRecord, AgeCoatLoss)) ?? 0 : 0;
        o.CoatLoss = unchecked((byte)(int)(loss * 25.5f));
        if (ageRecord is not null) Dust(o.Dust, ageRecord, v0);
        return o;
    }

    public static void Dust(byte[] dust, JsonObject age, float v0)
    {
        float A(string key) => F(Key(age, key)) ?? 0;
        float Curve(int k)
        {
            var c = AgeCurves[k];
            float lo = A(c[0]), hi = A(c[1]), s = A(c[2]), e = A(c[3]), x = A(c[4]);
            return lo + (hi - lo) * Math.Clamp((MathF.Pow(v0, x) - s) / Math.Max(e - s, 1e-5f), 0, 1);
        }
        byte Tenth(float x) => unchecked((byte)(int)(x * 25.5f));
        byte Signed(float x) => unchecked((byte)(int)(127.5f + 127.5f * x));
        int Bit(string key, int b) => Key(age, key) is JsonValue v && v.TryGetValue<bool>(out var on) && on ? 1 << b : 0;
        int lo = 0, hi = 0;
        for (int i = 0; i < 6; i++) lo |= Bit(AgeDustBits[i], i);
        for (int i = 0; i < 3; i++) hi |= Bit(AgeDustBits[6 + i], i);
        byte[] values =
        [
            unchecked((byte)(int)((A("minTiling") + A("maxTiling")) * 0.5f * 5.1f)),
            Wrap(Curve(4)),
            Wrap(Curve(5)),
            Wrap(Curve(0)),
            Wrap(Curve(1)),
            Wrap(Curve(2)),
            Wrap(Curve(3)),
            Wrap(A(DustGains[0])),
            Wrap(A(DustGains[1])),
            Wrap(A(DustGains[2])),
            Tenth(Curve(6)),
            Signed(Curve(4) * A(ScratchSigns[0])),
            Tenth(Curve(7)),
            Signed(Curve(5) * A(ScratchSigns[1])),
            (byte)lo,
            (byte)hi,
        ];
        values.CopyTo(dust, 0);
    }

    public static byte[] PrimerSurface(VehicleLookLibrary library)
    {
        var global = library.WearRecords.TryGetValue("global", out var map) ? map.Values.FirstOrDefault() : null;
        var palette = global is null ? null : Named(global, "primerPalette") as JsonObject;
        byte V(string name, float fallback) => (byte)(Math.Clamp(palette is null ? fallback : F(Named(palette, name)) ?? fallback, 0, 1) * 255);
        return [V("metallicLow", 0), V("metallicHigh", 0), V("roughnessLow", 0.6f), V("roughnessHigh", 0.6f)];
    }
}
