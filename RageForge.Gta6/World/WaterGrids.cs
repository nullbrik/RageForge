/* RAGEFORGE - Water Grids */

using System.Numerics;
using System.Xml;
using BCnEncoder.Decoder;
using BCnEncoder.Shared;
using RageForge.Core.Imaging;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;
using RageForge.Gta6.Ttpf;
using static RageForge.Gta6.World.EnvironmentDocuments;

namespace RageForge.Gta6.World;

public sealed record GridSectorOverride(string Name, string Fallback, string Suffix);

public sealed record WaterGrid(string Source, string Client, string Prefix, string Suffix, string Fallback, Vector2 Origin, float Width, float Height, float Tile, float StreamRadius, float ZInflation,
    IReadOnlyList<GridSectorOverride> Overrides)
{
    public int Cols => (int)MathF.Round(Width / Tile);
    public int Rows => (int)MathF.Round(Height / Tile);
    public int Cells => Cols * Rows;
    public Vector2 Min => Origin - new Vector2(Width, Height) / 2;
    public Vector2 Max => Origin + new Vector2(Width, Height) / 2;

    public (int Col, int Row) ColRow(int cell) => (cell % Cols, cell / Cols);

    public (Vector2 Min, Vector2 Max) CellBox(int cell)
    {
        var (c, r) = ColRow(cell);
        float x = Min.X + c * Tile, top = Max.Y - r * Tile;
        return (new Vector2(x, top - Tile), new Vector2(x + Tile, top));
    }

    public int? CellAt(float x, float y)
    {
        int c = (int)MathF.Floor((x - Min.X) / Tile), r = (int)MathF.Floor((Max.Y - y) / Tile);
        return c >= 0 && r >= 0 && c < Cols && r < Rows ? r * Cols + c : null;
    }

    public static WaterGrid? Read(string source, XmlElement root)
    {
        if (root.Name != "GridAtlasInfo" || Child(root, "origin") is not { } o) return null;
        var grid = new WaterGrid(source, Str(root, "clientSystemName"), Str(root, "tileTextureNamePrefix"), Str(root, "tileTextureNameSuffix"), Str(root, "globalFallbackTextureName"),
            new Vector2(Attr(o, "x"), Attr(o, "y")), Float(root, "width"), Float(root, "height"), Float(root, "tileSize"), Float(root, "streamRadius"), Float(root, "zInflation"),
            [.. Items(Child(root, "sectorOverrides")).Select(i => new GridSectorOverride(Str(i, "sectorName"), Str(i, "sectorOverrideGlobalFallbackName"), Str(i, "suffix")))]);
        return grid.Tile > 0 && grid.Cols > 0 && grid.Rows > 0 ? grid : null;
    }

    public static IEnumerable<int> NameOrder(int cells) =>
        Enumerable.Range(0, cells).OrderBy(c => c.ToString(System.Globalization.CultureInfo.InvariantCulture), StringComparer.Ordinal);
}

public sealed class GridImage(int width, int height, int channels, float[] pixels)
{
    public int Width { get; } = width;
    public int Height { get; } = height;
    public int Channels { get; } = channels;
    public float[] Pixels { get; } = pixels;

    public float At(int x, int y, int c) => Pixels[(y * Width + x) * Channels + c];

    public float[] Block(int x0, int y0, int w, int h, int s)
    {
        var result = new float[s * s * Channels];
        int bw = Math.Max(w / s, 1), bh = Math.Max(h / s, 1);
        for (int by = 0; by < s; by++)
            for (int bx = 0; bx < s; bx++)
            {
                int o = (by * s + bx) * Channels;
                for (int y = 0; y < bh; y++)
                    for (int x = 0; x < bw; x++)
                    {
                        int sx = Math.Min(x0 + bx * bw + x, Width - 1), sy = Math.Min(y0 + by * bh + y, Height - 1);
                        for (int c = 0; c < Channels; c++) result[o + c] += At(sx, sy, c);
                    }
                for (int c = 0; c < Channels; c++) result[o + c] /= bw * bh;
            }
        return result;
    }

    public GridImage Resample(int size, bool point)
    {
        int f = Math.Max(Width / Math.Max(size, 1), 1);
        int w = Math.Max(Width / f, 1), h = Math.Max(Height / f, 1);
        var px = new float[w * h * Channels];
        for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
                for (int c = 0; c < Channels; c++)
                {
                    float v;
                    if (point) v = At(Math.Min(x * f + f / 2, Width - 1), Math.Min(y * f + f / 2, Height - 1), c);
                    else
                    {
                        v = 0;
                        for (int yy = 0; yy < f; yy++)
                            for (int xx = 0; xx < f; xx++) v += At(x * f + xx, y * f + yy, c);
                        v /= f * f;
                    }
                    px[(y * w + x) * Channels + c] = v;
                }
        return new GridImage(w, h, Channels, px);
    }

    public float[] Mean()
    {
        var m = new double[Channels];
        for (int i = 0; i < Pixels.Length; i++) m[i % Channels] += Pixels[i];
        return [.. m.Select(v => (float)(v / Math.Max(Width * Height, 1)))];
    }

    public float[] Row(int y) => Pixels.AsSpan(y * Width * Channels, Width * Channels).ToArray();

    public float[] Column(int x)
    {
        var result = new float[Height * Channels];
        for (int y = 0; y < Height; y++)
            for (int c = 0; c < Channels; c++) result[y * Channels + c] = At(x, y, c);
        return result;
    }
}

public sealed record GridTexture(IndexEntry Entry, string Name, uint Dxgi, uint Width, uint Height, bool Swizzled, uint Mips, int Item)
{
    private static readonly BcDecoder Bc = new();

    public static (uint BlockDim, uint Bytes)? Layout(uint dxgi) => dxgi switch
    {
        56 or 54 => (1, 2),
        41 or 28 or 29 or 87 or 88 or 91 => (1, 4),
        61 => (1, 1),
        >= 70 and <= 72 => (4, 8),
        >= 79 and <= 81 => (4, 8),
        >= 76 and <= 78 or >= 82 and <= 84 or >= 94 and <= 99 => (4, 16),
        _ => null,
    };

    public static List<GridTexture> List(IndexEntry entry, RageResource r)
    {
        var result = new List<GridTexture>();
        if (r.Sys.Length < 0x40 || r.SysOff(r.U64(0x30)) is not { } arr || r.SysOff(r.U64(0x20)) is null) return result;
        int count = r.U16(0x38);
        if (count is 0 or > 2048 || count != r.U16(0x28) || arr + 8L * count > r.Sys.Length) return result;
        for (int i = 0; i < count; i++)
        {
            if (r.SysOff(r.U64(arr + 8 * i)) is not { } tp || tp + 0x48 > r.Sys.Length) continue;
            uint w = r.U16(tp + 0x38), h = r.U16(tp + 0x3a), dxgi = r.Sys[tp + 0x3f];
            if (w is < 1 or > 16384 || h is < 1 or > 16384 || Layout(dxgi) is null) continue;
            if (TextureName(r, tp) is not { } name) continue;
            result.Add(new GridTexture(entry, name, dxgi, w, h, r.Sys[tp + 0x40] != 0, Math.Max(1u, r.Sys[tp + 0x42]), i));
        }
        return result;
    }

    private static string? TextureName(RageResource r, int tp)
    {
        if (r.SysOff(r.U64(tp + 0x30)) is not { } no) return null;
        var s = r.Sys.AsSpan(no);
        if (s.Length >= 8 && s[..8].IndexOfAnyExcept((byte)0) < 0) s = s[8..];
        int end = s.IndexOf((byte)0);
        if (end is <= 0 or >= 128 || s[..end].IndexOfAnyExceptInRange((byte)0x20, (byte)0x7e) >= 0) return null;
        return System.Text.Encoding.ASCII.GetString(s[..end]);
    }

    public byte[] Linear(RageResource r)
    {
        var (bd, bpe) = Layout(Dxgi) ?? throw new NotSupportedException($"DXGI format {Dxgi}");
        if (r.SysOff(r.U64(0x30)) is not { } arr || r.SysOff(r.U64(arr + 8 * Item)) is not { } tp || r.GfxOff(r.U64(tp + 0x18)) is not { } goff)
            throw new InvalidDataException("texture data not found");
        uint ew = (Width + bd - 1) / bd, eh = (Height + bd - 1) / bd;
        var src = r.Gfx.AsSpan(goff);
        if (!Swizzled)
        {
            var linear = new byte[ew * eh * bpe];
            src[..Math.Min(src.Length, linear.Length)].CopyTo(linear);
            return linear;
        }
        var layout = Gfx10Layout.Create(Swizzle.S4K, ew, eh, Mips, bpe);
        if (layout is null || (ulong)src.Length < layout.Total) layout = Gfx10Layout.Create(Swizzle.S4K, ew, eh, 1, bpe) ?? throw new InvalidDataException("no tiling layout");
        if ((ulong)src.Length < layout.Total)
        {
            var padded = new byte[layout.Total];
            src.CopyTo(padded);
            return layout.UntileSlice(padded, 0, 0);
        }
        return layout.UntileSlice(src, 0, 0);
    }

    public GridImage Decode(RageResource r)
    {
        var lin = Linear(r);
        int w = (int)Width, h = (int)Height, n = w * h;
        switch (Dxgi)
        {
            case 56:
                {
                    var px = new float[n];
                    for (int i = 0; i < n && 2 * i + 1 < lin.Length; i++) px[i] = BitConverter.ToUInt16(lin, 2 * i) / 65535f;
                    return new GridImage(w, h, 1, px);
                }
            case 54:
                {
                    var px = new float[n];
                    for (int i = 0; i < n && 2 * i + 1 < lin.Length; i++) px[i] = (float)BitConverter.UInt16BitsToHalf(BitConverter.ToUInt16(lin, 2 * i));
                    return new GridImage(w, h, 1, px);
                }
            case 41:
                {
                    var px = new float[n];
                    for (int i = 0; i < n && 4 * i + 3 < lin.Length; i++) px[i] = BitConverter.ToSingle(lin, 4 * i);
                    return new GridImage(w, h, 1, px);
                }
            case 61:
                return new GridImage(w, h, 1, [.. lin.Take(n).Select(b => (float)b)]);
            case 87 or 88 or 91:
                {
                    var px = new float[n * 4];
                    for (int i = 0; i < n && 4 * i + 3 < lin.Length; i++)
                    {
                        px[4 * i] = lin[4 * i + 2];
                        px[4 * i + 1] = lin[4 * i + 1];
                        px[4 * i + 2] = lin[4 * i];
                        px[4 * i + 3] = lin[4 * i + 3];
                    }
                    return new GridImage(w, h, 4, px);
                }
            case 28 or 29:
                return new GridImage(w, h, 4, [.. lin.Take(n * 4).Select(b => (float)b)]);
            case >= 94 and <= 96:
                {
                    var raw = Bc.DecodeRawHdr(lin, w, h, Dxgi == 96 ? CompressionFormat.Bc6S : CompressionFormat.Bc6U);
                    var px = new float[n * 3];
                    for (int i = 0; i < n && i < raw.Length; i++)
                    {
                        px[3 * i] = raw[i].r;
                        px[3 * i + 1] = raw[i].g;
                        px[3 * i + 2] = raw[i].b;
                    }
                    return new GridImage(w, h, 3, px);
                }
            default:
                {
                    var fmt = TtpfFormats.FromDxgi(Dxgi);
                    var rgba = TexelDecoder.ToRgba(fmt.ToTexel(), lin, Width, Height);
                    return new GridImage(w, h, 4, [.. rgba.Take(n * 4).Select(b => (float)b)]);
                }
        }
    }

    public GridImage Load(string gameRoot) => Decode(Entry.Load(Path.Combine(gameRoot, Entry.Archive)));
}

public readonly record struct GridPlacement(int Cell, float Cost, float RunnerUp);

public readonly record struct AlignmentWeights(float Gap, float Drop, float Jump, float Cap)
{
    public static readonly AlignmentWeights Fog = new(0.002f, 0.5f, 0.05f, 1f);
    public static readonly AlignmentWeights Height = new(0.0005f, 0.025f, 0f, 0f);
    public static readonly AlignmentWeights Shore = new(0.002f, 0.1f, 0f, 0f);
}

public static class GridAlignment
{
    public const int Window = 64;

    public static GridPlacement?[] Align(int tiles, IReadOnlyList<int> order, AlignmentWeights w, Func<int, int, float> cost)
    {
        int m = order.Count;
        var result = new GridPlacement?[tiles];
        if (tiles == 0 || m == 0) return result;
        var c = new float[tiles][];
        Parallel.For(0, tiles, i =>
        {
            var row = new float[m];
            for (int p = 0; p < m; p++) row[p] = cost(i, order[p]);
            c[i] = row;
        });
        const int Dropped = -2, First = -1;
        var back = new int[tiles][];
        var best = new float[m];
        Array.Fill(best, float.PositiveInfinity);
        float none = 0;
        for (int i = 0; i < tiles; i++)
        {
            var prev = best;
            var prefix = new (float Value, int At)[m];
            var run = (float.PositiveInfinity, 0);
            for (int q = 0; q < m; q++)
            {
                float t = prev[q] - w.Gap * q;
                if (t < run.Item1) run = (t, q);
                prefix[q] = run;
            }
            var next = new float[m];
            var how = new int[m];
            var ci = c[i];
            Parallel.For(0, m, p =>
            {
                float value = ci[p] + none;
                int from = First;
                float link = float.PositiveInfinity;
                int linkFrom = First;
                int lo = Math.Max(0, p - Window);
                for (int q = lo; q < p; q++)
                {
                    float jump = MathF.Min(w.Jump * MathF.Abs(order[p] - order[q] - 1), w.Cap);
                    float t = prev[q] + w.Gap * (p - q - 1) + jump;
                    if (t < link) (link, linkFrom) = (t, q);
                }
                if (lo > 0)
                {
                    var (v, at) = prefix[lo - 1];
                    float t = v + w.Gap * (p - 1) + w.Cap;
                    if (t < link) (link, linkFrom) = (t, at);
                }
                if (ci[p] + link < value) (value, from) = (ci[p] + link, linkFrom);
                if (prev[p] + w.Drop < value) (value, from) = (prev[p] + w.Drop, Dropped);
                next[p] = value;
                how[p] = from;
            });
            back[i] = how;
            best = next;
            none += w.Drop;
        }
        int end = 0;
        for (int p = 1; p < m; p++) if (best[p] < best[end]) end = p;
        var pos = new int?[tiles];
        int? state = best[end] <= none ? end : null;
        for (int i = tiles - 1; i >= 0 && state is { } s; i--)
        {
            int b = back[i][s];
            if (b == Dropped) continue;
            pos[i] = s;
            state = b == First ? null : b;
        }
        for (int i = 0; i < tiles; i++)
        {
            if (pos[i] is not { } p) continue;
            int lo = 0, hi = m;
            for (int k = i - 1; k >= 0; k--) if (pos[k] is { } q) { lo = q + 1; break; }
            for (int k = i + 1; k < tiles; k++) if (pos[k] is { } q) { hi = q; break; }
            float runner = float.PositiveInfinity;
            for (int q = lo; q < hi; q++) if (q != p) runner = MathF.Min(runner, c[i][q]);
            result[i] = new GridPlacement(order[p], c[i][p], runner);
        }
        return result;
    }
}

public enum WaterGridKind
{
    FogScattering,
    FogExtinction,
    Height,
    Shore,
}

public sealed class GridTile
{
    public required GridTexture Texture { get; init; }
    public GridImage? Small { get; init; }
    public float[]? Signature { get; init; }
    public float[][]? Edges { get; init; }
    public float[]? Mean { get; init; }
    public string? Error { get; init; }
    public GridPlacement? Placement { get; set; }
    public int SeamNeighbours { get; set; }
    public int SeamContinuous { get; set; }
}

public sealed class WaterGridLayer
{
    public const int SignatureSize = 8;

    public required WaterGridKind Kind { get; init; }
    public required WaterGrid Grid { get; init; }
    public required IReadOnlyList<GridTile> Tiles { get; init; }
    public GridTexture? FallbackTexture { get; init; }
    public GridImage? Fallback { get; init; }
    public required int CellPixels { get; init; }
    public (int Pairs, int Continuous) EastWest { get; private set; }
    public (int Pairs, int Continuous) NorthSouth { get; private set; }

    public Func<float, float> Space => Kind switch
    {
        WaterGridKind.FogScattering or WaterGridKind.FogExtinction => v => MathF.Log(1f + 1000f * MathF.Max(v, 0f)),
        WaterGridKind.Shore => v => v / 255f,
        _ => v => v,
    };

    public float SeamTolerance => Kind switch
    {
        WaterGridKind.FogScattering or WaterGridKind.FogExtinction => 0.01f,
        WaterGridKind.Shore => 2f / 255f,
        _ => 0.3f / WaterGrids.HeightRange,
    };

    public static WaterGridLayer Build(WaterGridKind kind, WaterGrid grid, IReadOnlyList<GridTexture> textures, string gameRoot, int cellPixels)
    {
        var tiles = textures.Where(t => t.Name.Equals(grid.Suffix, StringComparison.OrdinalIgnoreCase)).OrderBy(t => t.Entry.Offset).ToList();
        var fallbackTexture = textures.FirstOrDefault(t => t.Name.Equals(grid.Fallback, StringComparison.OrdinalIgnoreCase));
        GridImage? fallback = null;
        if (fallbackTexture is not null)
            try { fallback = fallbackTexture.Load(gameRoot); }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or IndexOutOfRangeException or ArgumentException) { }
        bool point = kind == WaterGridKind.Shore;
        var decoded = new GridTile[tiles.Count];
        Parallel.For(0, tiles.Count, i =>
        {
            try
            {
                var im = tiles[i].Load(gameRoot);
                decoded[i] = new GridTile
                {
                    Texture = tiles[i], Small = im.Resample(cellPixels, point), Signature = im.Block(0, 0, im.Width, im.Height, SignatureSize), Mean = im.Mean(),
                    Edges = [[.. im.Row(0), .. im.Row(1)], [.. im.Row(im.Height - 1), .. im.Row(im.Height - 2)], [.. im.Column(0), .. im.Column(1)], [.. im.Column(im.Width - 1), .. im.Column(im.Width - 2)]],
                };
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or IndexOutOfRangeException or ArgumentException or InvalidOperationException)
            {
                decoded[i] = new GridTile { Texture = tiles[i], Error = ex.Message };
            }
        });
        return new WaterGridLayer { Kind = kind, Grid = grid, Tiles = decoded, FallbackTexture = fallbackTexture, Fallback = fallback, CellPixels = cellPixels };
    }

    public float[][] FallbackSignatures()
    {
        var result = new float[Grid.Cells][];
        if (Fallback is not { } fb) return result;
        int cw = fb.Width / Grid.Cols, ch = fb.Height / Grid.Rows;
        for (int cell = 0; cell < Grid.Cells; cell++)
        {
            var (c, r) = Grid.ColRow(cell);
            result[cell] = fb.Block(c * cw, r * ch, cw, ch, SignatureSize);
        }
        return result;
    }

    public static void Place(IReadOnlyList<WaterGridLayer> layers, AlignmentWeights weights)
    {
        if (layers.Count == 0) return;
        var grid = layers[0].Grid;
        int n = layers[0].Tiles.Count;
        var prepared = layers.Where(l => l.Fallback is not null).Select(l =>
        {
            var f = l.Space;
            var fb = l.FallbackSignatures().Select(s => s?.Select(f).ToArray()).ToArray();
            var sig = l.Tiles.Select(t => t.Signature?.Select(f).ToArray()).ToArray();
            int ch = Math.Min(l.Fallback!.Channels, l.Tiles.FirstOrDefault(t => t.Small is not null)?.Small!.Channels ?? 1);
            return (fb, sig, ch, l.Fallback.Channels, l.Tiles.FirstOrDefault(t => t.Small is not null)?.Small!.Channels ?? 1);
        }).ToList();
        float Cost(int i, int cell)
        {
            float sum = 0;
            foreach (var (fb, sig, ch, fch, tch) in prepared)
            {
                if (sig[i] is not { } s || fb[cell] is not { } b) continue;
                float d = 0;
                int count = 0;
                for (int k = 0; k < SignatureSize * SignatureSize; k++)
                    for (int c = 0; c < ch; c++)
                    {
                        d += MathF.Abs(s[k * tch + c] - b[k * fch + c]);
                        count++;
                    }
                sum += d / Math.Max(count, 1);
            }
            return sum;
        }
        var placed = GridAlignment.Align(n, [.. WaterGrid.NameOrder(grid.Cells)], weights, Cost);
        foreach (var l in layers)
        {
            for (int i = 0; i < n; i++) l.Tiles[i].Placement = placed[i];
            l.CheckSeams();
        }
    }

    public int?[] TileAt()
    {
        var at = new int?[Grid.Cells];
        for (int i = 0; i < Tiles.Count; i++)
            if (Tiles[i].Placement is { } p && Tiles[i].Small is not null) at[p.Cell] = i;
        return at;
    }

    private void CheckSeams()
    {
        var at = TileAt();
        var f = Space;
        int[] ew = [0, 0], ns = [0, 0];
        foreach (var t in Tiles) (t.SeamNeighbours, t.SeamContinuous) = (0, 0);
        for (int i = 0; i < Tiles.Count; i++)
        {
            if (Tiles[i].Placement is not { } p || Tiles[i].Edges is not { } a) continue;
            var (c, r) = Grid.ColRow(p.Cell);
            foreach (var (east, neighbour, mine, theirs) in new[] { (true, c + 1 < Grid.Cols ? at[p.Cell + 1] : null, 3, 2), (false, r + 1 < Grid.Rows ? at[p.Cell + Grid.Cols] : null, 1, 0) })
            {
                if (neighbour is not { } j || Tiles[j].Edges is not { } b || a[mine].Length != b[theirs].Length) continue;
                var (la, lb) = (a[mine], b[theirs]);
                int half = la.Length / 2;
                float seam = 0, inner = 0;
                for (int k = 0; k < half; k++)
                {
                    float s0 = f(la[k]), s1 = f(lb[k]);
                    seam += MathF.Abs(s0 - s1);
                    inner += MathF.Abs(s0 - f(la[half + k])) + MathF.Abs(s1 - f(lb[half + k]));
                }
                seam /= Math.Max(half, 1);
                inner /= Math.Max(2 * half, 1);
                if (seam < 1e-6f && inner < 1e-6f) continue;
                bool ok = seam <= 2 * inner + SeamTolerance;
                var counts = east ? ew : ns;
                counts[0]++;
                if (ok) counts[1]++;
                foreach (var t in new[] { Tiles[i], Tiles[j] })
                {
                    t.SeamNeighbours++;
                    if (ok) t.SeamContinuous++;
                }
            }
        }
        EastWest = (ew[0], ew[1]);
        NorthSouth = (ns[0], ns[1]);
    }

    public (GridImage Image, byte[] Source) Mosaic()
    {
        int cols = Grid.Cols, rows = Grid.Rows, p = CellPixels;
        int ch = Tiles.FirstOrDefault(t => t.Small is not null)?.Small!.Channels ?? Fallback?.Channels ?? 1;
        var px = new float[cols * p * rows * p * ch];
        var source = new byte[Grid.Cells];
        var at = TileAt();
        int width = cols * p;
        for (int cell = 0; cell < Grid.Cells; cell++)
        {
            var (c, r) = Grid.ColRow(cell);
            var tile = at[cell] is { } i && Tiles[i].Small is { } s && s.Width == p && s.Channels == ch ? s : null;
            for (int y = 0; y < p; y++)
                for (int x = 0; x < p; x++)
                {
                    int o = ((r * p + y) * width + c * p + x) * ch;
                    if (tile is not null) Array.Copy(tile.Pixels, (y * p + x) * ch, px, o, ch);
                    else if (Fallback is { } fb)
                    {
                        int fw = fb.Width / cols, fh = fb.Height / rows;
                        int sx = c * fw + x * fw / p, sy = r * fh + y * fh / p;
                        for (int k = 0; k < Math.Min(ch, fb.Channels); k++) px[o + k] = fb.At(sx, sy, k);
                    }
                }
            source[cell] = (byte)(tile is not null ? 2 : Fallback is not null ? 1 : 0);
        }
        return (new GridImage(width, rows * p, ch, px), source);
    }
}

public readonly record struct ShoreTexel(int Group, bool Flag, float Distance, Vector2 Direction, float Along)
{
    public bool Empty => Group == 0 && Distance == 0 && Direction == Vector2.Zero && Along == 0;
}

public sealed class WaterGrids
{
    public const float HeightZero = 0.5f;
    public const float HeightRange = 1600f;
    public const string FogClient = "waterfogatlas";
    public const string FogClient2 = "waterfogatlas2";
    public const string HeightClient = "WaterSystemHeightMap";
    public const string ShoreClient = "shorelinegrid1";
    public const string LevelsArchive = "levels.rpf";
    public const string TexturesArchive = "textures.rpf";

    public static readonly IReadOnlyList<(string Name, string Meaning)> OceanMaps =
    [
        ("mean_sea_level", "water surface height, metres = (v - 0.5) * 1600; 0 = land"),
        ("water_quality_control", "red: sea 255, land and inland water 0; green: inland water"),
        ("ocean_wave_control", "red and green: wave strength, 0 at the coast to 255 beyond about 5 km"),
        ("ocean_roughness_control", "red and green around 128 near the coast, alpha near land"),
        ("ocean_wetness_control", "almost constant"),
    ];

    public required IReadOnlyList<WaterGrid> Grids { get; init; }
    public IReadOnlyList<WaterGridLayer> Layers { get; init; } = [];
    public IReadOnlyDictionary<string, (GridTexture Texture, GridImage Image)> Maps { get; init; } = new Dictionary<string, (GridTexture, GridImage)>();

    public WaterGridLayer? Layer(WaterGridKind kind) => Layers.FirstOrDefault(l => l.Kind == kind);

    public static float HeightMetres(float v) => (v - HeightZero) * HeightRange;

    public static float? MeanSeaLevelMetres(float v) => v <= 0 ? null : HeightMetres(v);

    public static ShoreTexel Shore(float r, float g, float b, float a)
    {
        int bv = (int)MathF.Round(b);
        int group = bv >> 6;
        bool flag = false;
        float distance;
        if (group < 3) distance = (bv & 63) / 63f;
        else
        {
            group = 3;
            flag = (bv & 32) != 0;
            distance = (bv & 31) / 31f;
        }
        return new ShoreTexel(group, flag, distance, new Vector2(-(g - 128f) / 127f, (a - 128f) / 127f), r / 255f);
    }

    public static int ShoreWaveType(ShoreTexel t) => t.Group < 3 ? t.Group : t.Flag ? 4 : 3;

    public static List<WaterGrid> ReadGrids(IReadOnlyList<EnvironmentDocument> docs)
    {
        var result = new List<WaterGrid>();
        foreach (var d in docs)
            if (WaterGrid.Read(d.Source, d.Document.DocumentElement!) is { } g && !result.Any(x => x.Client == g.Client)) result.Add(g);
        return result;
    }

    public static List<GridTexture> FindTextures(IReadOnlyList<IndexEntry> index, string gameRoot, string archive, IReadOnlyCollection<string> names, Func<IndexEntry, bool> candidate, IProgress<string>? progress = null)
    {
        var wanted = new HashSet<string>(names, StringComparer.OrdinalIgnoreCase);
        var found = new System.Collections.Concurrent.ConcurrentBag<GridTexture>();
        var entries = index.Where(e => e.Archive.Equals(archive, StringComparison.OrdinalIgnoreCase) && e.Kind is ResourceKind.Resource or ResourceKind.RageObj && candidate(e)).ToList();
        string path = Path.Combine(gameRoot, archive);
        Parallel.ForEach(entries, () => RageResource.OpenShared(path), (e, _, f) =>
        {
            try
            {
                var r = e.Load(f, false);
                foreach (var t in GridTexture.List(e, r))
                    if (wanted.Contains(t.Name)) found.Add(t);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException)
            {
            }
            return f;
        }, f => f.Dispose());
        progress?.Report($"{archive}: {entries.Count:N0} candidates, {found.Count:N0} textures");
        return [.. found.OrderBy(t => t.Entry.Offset).ThenBy(t => t.Item)];
    }

    private static bool Unnamed(IndexEntry e) => e.Tag is null or "td";

    public static WaterGrids Load(IReadOnlyList<IndexEntry> index, string gameRoot, int fogPixels = 32, int heightPixels = 128, int shorePixels = 32, IProgress<string>? progress = null)
    {
        var docs = EnvironmentDocuments.Load(index, gameRoot, keep: r => r == "GridAtlasInfo");
        var grids = ReadGrids(docs);
        var layers = new List<WaterGridLayer>();
        WaterGrid? Grid(string client) => grids.FirstOrDefault(g => g.Client.Equals(client, StringComparison.OrdinalIgnoreCase));
        if (Grid(FogClient) is { } fog1)
        {
            var fog2 = Grid(FogClient2);
            progress?.Report("fog textures");
            var names = new[] { fog1.Suffix, fog1.Fallback }.Concat(fog2 is null ? [] : [fog2.Suffix, fog2.Fallback]).ToArray();
            var textures = FindTextures(index, gameRoot, TexturesArchive, names, e => e.Tag == "td" && names.Contains(e.Name, StringComparer.OrdinalIgnoreCase), progress);
            var group = new List<WaterGridLayer> { WaterGridLayer.Build(WaterGridKind.FogScattering, fog1, textures, gameRoot, fogPixels) };
            if (fog2 is not null) group.Add(WaterGridLayer.Build(WaterGridKind.FogExtinction, fog2, textures, gameRoot, fogPixels));
            progress?.Report("fog placement");
            WaterGridLayer.Place(group, AlignmentWeights.Fog);
            layers.AddRange(group);
        }
        var height = Grid(HeightClient);
        var shore = Grid(ShoreClient);
        var levelNames = new List<string>(OceanMaps.Select(m => m.Name));
        if (height is not null) levelNames.AddRange([height.Suffix, height.Fallback]);
        if (shore is not null) levelNames.AddRange([shore.Suffix, shore.Fallback]);
        progress?.Report("levels textures");
        var levelTextures = FindTextures(index, gameRoot, LevelsArchive, levelNames, Unnamed, progress);
        if (height is not null)
        {
            progress?.Report("height placement");
            var layer = WaterGridLayer.Build(WaterGridKind.Height, height, levelTextures, gameRoot, heightPixels);
            WaterGridLayer.Place([layer], AlignmentWeights.Height);
            layers.Add(layer);
        }
        if (shore is not null)
        {
            progress?.Report("shore placement");
            var layer = WaterGridLayer.Build(WaterGridKind.Shore, shore, levelTextures, gameRoot, shorePixels);
            WaterGridLayer.Place([layer], AlignmentWeights.Shore);
            layers.Add(layer);
        }
        var maps = new Dictionary<string, (GridTexture, GridImage)>(StringComparer.OrdinalIgnoreCase);
        foreach (var (name, _) in OceanMaps)
            if (levelTextures.FirstOrDefault(t => t.Name.Equals(name, StringComparison.OrdinalIgnoreCase)) is { } t)
                try { maps[name] = (t, t.Load(gameRoot)); }
                catch (Exception ex) when (ex is IOException or InvalidDataException or NotSupportedException or IndexOutOfRangeException or ArgumentException) { }
        return new WaterGrids { Grids = grids, Layers = layers, Maps = maps };
    }
}
