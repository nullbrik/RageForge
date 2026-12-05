/* RAGEFORGE - Vehicle Wear Maps */

using RageForge.Gta6.Model;
using RageForge.Gta6.Ttpf;

namespace RageForge.Gta6.Vehicles;

public static class VehicleWearMaps
{
    public const uint MaskParam = 0xb9f4bdac;
    public const uint PrimerParam = 0x640111c6;
    public const uint DetailParam = 0x346394ea;
    public const uint DustParam = 0xfb03ae36;
    public const uint MaterialParam = 0x2bb2ede8;
    public const int Width = 128;
    public const int PrimerRows = 256;
    public const int ParamRows = 512;
    public const int Height = 768;
    public const byte PrimerGrey = 124;

    public const int Amount = 0;
    public const int Scale = 1;
    public const int Bias = 4;
    public const int Gamma = 7;
    public const int Start = 10;
    public const int WindowWidth = 13;
    public const int PrimerScale = 16;
    public const int PrimerBias = 19;
    public const int PrimerGamma = 22;
    public const int PrimerCross = 25;
    public const int PrimerStart = 26;
    public const int PrimerWidth = 27;
    public const int PrimerOnMask = 28;
    public const int PrimerGradientStart = 29;
    public const int PrimerGradientWidth = 30;
    public const int D4Scale = 31;
    public const int D4Start = 32;
    public const int D4Width = 33;
    public const int W2Start = 34;
    public const int W2Width = 38;
    public const int W2Divisor = 42;
    public const int EdgeIntensity = 46;
    public const int EdgeStart = 47;
    public const int EdgeEnd = 48;
    public const int CoatLoss = 49;
    public const int Tint = 50;
    public const int TintRow = 53;
    public const int WearMetal = 54;
    public const int PrimerSurface = 55;
    public const int Tone = 59;
    public const int OwnRow = 65;
    public const int Dust = 66;
    public const int PartCoat = 82;
    public const int PartCoatRough = 83;
    public const int PartCoatColumns = 11;
    public const int PartSurface = 93;

    public static bool HasLevels(PartLook[] look) => look.Any(p => p.WearLevel >= 0 && p.WearLevel != 255);

    public static int PrimerSet(int mask, int first) =>
        Enumerable.Range(0, 3).Select(k => (first + k) % 3).Where(s => (mask & (1 << s)) != 0).DefaultIfEmpty(0).First();

    public static DecodedTexture Table(PartLook[] look, VehicleLookLibrary library, Func<int, DecodedTexture?> slice, uint bodyColour, int primerSet = 0, IReadOnlyDictionary<uint, VehicleCoat>? coats = null)
    {
        var rgba = new byte[Width * Height * 4];
        var primerSurface = VehicleWear.PrimerSurface(library);
        for (int id = 0; id < 256 && id < look.Length; id++)
        {
            var p = look[id];
            var bytes = VehicleWear.Of(p, library) ?? new PartWearBytes();
            uint own = p.IsPrimary ? bodyColour & 0x00ff_ffff
                : p.FromPalette && slice(p.Mode) is { } sl ? VehicleLookLibrary.Ramp(sl, p.Row, 0.5f)
                : p.Rgb & 0x00ff_ffff;
            if (!Row(rgba, id, p.WearRow, slice))
                Fill(rgba, id, own);
            for (int x = 0; x < Width; x++)
                rgba[4 * (id * Width + x) + 3] = (byte)(Math.Clamp(p.WearRough, 0, 1) * 255 + 0.5f);
            int set = PrimerSet(p.PrimerSets, primerSet);
            ushort primerRow = p.Primer.Length > set ? p.Primer[set] : (ushort)0xffff;
            if (primerRow == 0xffff || !Row(rgba, PrimerRows + id, primerRow, slice))
                Fill(rgba, PrimerRows + id, PrimerGrey | (uint)PrimerGrey << 8 | (uint)PrimerGrey << 16);
            void Put(int column, byte value) => rgba[4 * ((ParamRows + id) * Width + column)] = value;
            void PutAll(int column, IReadOnlyList<byte> values)
            {
                for (int c = 0; c < values.Count; c++) Put(column + c, values[c]);
            }
            Put(Amount, bytes.Amount);
            PutAll(Scale, bytes.Scale);
            PutAll(Bias, bytes.Bias);
            PutAll(Gamma, bytes.Gamma);
            PutAll(Start, bytes.Start);
            PutAll(WindowWidth, bytes.Width);
            PutAll(PrimerScale, bytes.Primer);
            PutAll(PrimerBias, bytes.PrimerBias);
            PutAll(PrimerGamma, bytes.PrimerGamma);
            Put(PrimerCross, bytes.PrimerCross);
            Put(PrimerStart, bytes.PrimerStart);
            Put(PrimerWidth, bytes.PrimerWidth);
            Put(PrimerOnMask, bytes.PrimerOnWearMask ? (byte)255 : (byte)0);
            Put(PrimerGradientStart, bytes.PrimerGradientStart);
            Put(PrimerGradientWidth, bytes.PrimerGradientWidth);
            Put(D4Scale, bytes.D4Scale);
            Put(D4Start, bytes.D4Start);
            Put(D4Width, bytes.D4Width);
            PutAll(W2Start, bytes.W2Start);
            PutAll(W2Width, bytes.W2Width);
            PutAll(W2Divisor, bytes.W2Divisor);
            Put(EdgeIntensity, bytes.EdgeIntensity);
            Put(EdgeStart, bytes.EdgeStart);
            Put(EdgeEnd, bytes.EdgeEnd);
            Put(CoatLoss, bytes.CoatLoss);
            PutAll(Tint, [(byte)p.WearRgb, (byte)(p.WearRgb >> 8), (byte)(p.WearRgb >> 16)]);
            Put(TintRow, p.WearRow >= 0 ? (byte)255 : (byte)0);
            Put(WearMetal, (byte)(Math.Clamp(p.WearMetal, 0, 1) * 255 + 0.5f));
            PutAll(PrimerSurface, primerSurface);
            PutAll(Tone, p.Tone);
            Put(OwnRow, p.FromPalette ? (byte)255 : (byte)0);
            PutAll(Dust, bytes.Dust);
            if (!p.IsPrimary && p.Coat != 0 && coats is not null && coats.TryGetValue(p.Coat, out var coat))
                PutAll(PartCoat, CoatRow(coat));
            PutAll(PartSurface, [Unit(p.MetalLow), Unit(p.MetalHigh), Unit(p.RoughLow), Unit(p.RoughHigh)]);
        }
        return new DecodedTexture { Rgba = rgba, Width = Width, Height = Height, Mip = 0 };
    }

    private static byte Unit(float x) => (byte)(Math.Clamp(x, 0, 1) * 255 + 0.5f);

    public static byte[] CoatRow(VehicleCoat c)
    {
        bool flakes = c.UseFlakes && c.FlakeCoverage > 0;
        float orientation = flakes ? Math.Max(c.FlakeOrientation, 0.001f) : 0;
        bool sheen = c.SheenIntensity > 0;
        bool film = c.FilmThickness > 0;
        return
        [
            c.UseClearCoat ? Unit(c.ClearCoatIntensity) : (byte)0,
            Unit(c.ClearCoatRoughness),
            orientation > 0 ? Math.Max(Unit(orientation * 4), (byte)1) : (byte)0,
            Unit(Math.Max(c.FlakeSize, 0) * 4),
            c.OverrideBaseRoughness ? Math.Max(Unit(Math.Clamp(c.BaseRoughness, 0.04f, 1f)), (byte)1) : (byte)0,
            c.UseAnisotropy ? Unit(c.AnisotropyIntensity) : (byte)0,
            Unit(c.SheenIntensity),
            sheen ? Unit(c.SheenFade) : (byte)0,
            sheen ? Unit(c.SheenReflectance * 4) : (byte)0,
            film ? Unit(c.FilmIor / 4) : (byte)0,
            Unit(c.FilmThickness),
        ];
    }

    private static bool Row(byte[] rgba, int target, int packed, Func<int, DecodedTexture?> slice)
    {
        if (packed < 0 || slice(packed >> 8) is not { } sl || sl.Width == 0) return false;
        int row = packed & 255;
        if (row >= sl.Height || sl.Rgba.Length < (row + 1) * sl.Width * 4) return false;
        for (int x = 0; x < Width; x++)
        {
            int sx = (int)((x + 0.5f) * sl.Width / Width);
            int o = 4 * (row * (int)sl.Width + sx), d = 4 * (target * Width + x);
            rgba[d] = sl.Rgba[o];
            rgba[d + 1] = sl.Rgba[o + 1];
            rgba[d + 2] = sl.Rgba[o + 2];
            rgba[d + 3] = 255;
        }
        return true;
    }

    private static void Fill(byte[] rgba, int target, uint rgb)
    {
        for (int x = 0; x < Width; x++)
        {
            int d = 4 * (target * Width + x);
            rgba[d] = (byte)rgb;
            rgba[d + 1] = (byte)(rgb >> 8);
            rgba[d + 2] = (byte)(rgb >> 16);
            rgba[d + 3] = 255;
        }
    }

    public static PartWearMaps? Maps(DecodedMesh m, DecodedTexture table, bool levels, TextureCatalog catalog)
    {
        if (m.Emissive != 0) return null;
        DecodedTexture? Load(uint param) =>
            m.TextureParams.FirstOrDefault(t => t.Param == param) is { Hash: not 0 } t && catalog.Decode(t.Hash) is { Width: >= 32 } d ? d : null;
        var mask = Load(MaskParam);
        var detail = Load(DetailParam);
        if (mask is null && detail is null) return null;
        return new PartWearMaps(table, mask, Load(PrimerParam) ?? mask, detail, levels) { Dust = Load(DustParam), Material = Load(MaterialParam) };
    }
}
