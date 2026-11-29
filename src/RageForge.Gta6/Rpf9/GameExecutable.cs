/* RAGEFORGE - GTA VI Game Executable */

using System.Buffers.Binary;

namespace RageForge.Gta6.Rpf9;

public sealed record GameBuild(
    uint TimeStamp,
    uint ImageSize,
    int KeyList,
    int KeyCount,
    int BlockSetKey,
    int BlockSetIv,
    int BlockDecrypt,
    int StreamSetKey,
    int StreamSetIv,
    int StreamDecrypt,
    int Allocate,
    int Free,
    uint Success,
    IReadOnlyDictionary<byte, (uint KeyId, int Iv)> HeaderKeys);

public static class GameExecutable
{
    public const string FileName = "game_scarlett_master.exe";
    public const string HostArgument = "--rpf9-cipher-host";

    public static IReadOnlyList<GameBuild> Builds { get; } =
    [
        new GameBuild(0x6AF783D4, 0x0B06D000, 0x66E5900, 0x18, 0x55DC660, 0x55DBA30, 0x55DBCF0, 0x55DC890, 0x55DBF40, 0x55DC010, 0x90830, 0xFC310, 0x24A187B9,
            new Dictionary<byte, (uint, int)> { [1] = (1, 0x62FD460), [4] = (0x10000001, 0x62FD470) }),
    ];

    public static string? Find(string gameRoot)
    {
        if (!Directory.Exists(gameRoot)) return null;
        string direct = Path.Combine(gameRoot, FileName);
        if (File.Exists(direct)) return direct;
        try
        {
            return Directory.EnumerateFiles(gameRoot, FileName, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 3, IgnoreInaccessible = true }).FirstOrDefault();
        }
        catch (IOException)
        {
            return null;
        }
    }

    public static (uint TimeStamp, uint ImageSize)? Identify(string exePath)
    {
        try
        {
            using var stream = File.OpenRead(exePath);
            var head = new byte[0x400];
            int read = stream.Read(head);
            if (read < 0x40 || head[0] != 'M' || head[1] != 'Z') return null;
            int pe = BinaryPrimitives.ReadInt32LittleEndian(head.AsSpan(0x3C));
            if (pe < 0 || pe + 0x58 > read || BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(pe)) != 0x00004550) return null;
            if (BinaryPrimitives.ReadUInt16LittleEndian(head.AsSpan(pe + 24)) != 0x20B) return null;
            return (BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(pe + 8)), BinaryPrimitives.ReadUInt32LittleEndian(head.AsSpan(pe + 24 + 56)));
        }
        catch (IOException)
        {
            return null;
        }
        catch (UnauthorizedAccessException)
        {
            return null;
        }
    }

    public static GameBuild? BuildOf(string exePath) =>
        Identify(exePath) is { } id ? Builds.FirstOrDefault(b => b.TimeStamp == id.TimeStamp && b.ImageSize == id.ImageSize) : null;

    public static bool CanRun => OperatingSystem.IsWindows() && Environment.Is64BitProcess
        && System.Runtime.InteropServices.RuntimeInformation.ProcessArchitecture == System.Runtime.InteropServices.Architecture.X64
        && System.Runtime.Intrinsics.X86.Avx2.IsSupported;
}
