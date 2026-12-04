/* RAGEFORGE - Oodle Decompression */

using System.Runtime.InteropServices;

namespace RageForge.Rdr2.Compression;

public sealed unsafe class Oodle
{
    public const string LibraryName = "oo2core_5_win64.dll";

    private static readonly Dictionary<string, Oodle> Loaded = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Lock Gate = new();

    private readonly delegate* unmanaged<byte*, long, byte*, long, int, int, int, byte*, long, nint, nint, nint, long, int, long> _decompress;

    private Oodle(nint library)
    {
        _decompress = (delegate* unmanaged<byte*, long, byte*, long, int, int, int, byte*, long, nint, nint, nint, long, int, long>)
            NativeLibrary.GetExport(library, "OodleLZ_Decompress");
    }

    public static string? FindLibrary(string gameRoot)
    {
        var path = Path.Combine(gameRoot, LibraryName);
        return File.Exists(path) ? path : null;
    }

    public static Oodle Load(string gameRoot)
    {
        var path = FindLibrary(gameRoot)
            ?? throw new FileNotFoundException($"No {LibraryName} in {gameRoot}.", Path.Combine(gameRoot, LibraryName));
        if (!OperatingSystem.IsWindows() || !Environment.Is64BitProcess)
            throw new PlatformNotSupportedException($"{LibraryName} needs 64-bit Windows.");
        lock (Gate)
        {
            var full = Path.GetFullPath(path);
            if (Loaded.TryGetValue(full, out var existing))
                return existing;
            var oodle = new Oodle(NativeLibrary.Load(full));
            Loaded[full] = oodle;
            return oodle;
        }
    }

    public byte[] Decompress(ReadOnlySpan<byte> compressed, int outputSize)
    {
        var output = new byte[outputSize];
        long written;
        fixed (byte* src = compressed)
        fixed (byte* dst = output)
            written = _decompress(src, compressed.Length, dst, outputSize, 1, 0, 0, null, 0, 0, 0, 0, 0, 3);
        if (written != outputSize)
            throw new InvalidDataException($"Oodle produced {written} bytes, expected {outputSize}.");
        return output;
    }
}
