/* RAGEFORGE - Script Program */

using System.Text;
using RageForge.Gta6.Carve;

namespace RageForge.Gta6.Scripts;

public readonly record struct ScriptModule(uint NameHash, uint Script, uint StaticsOffset, uint FirstType, uint EndType);

public sealed record ScriptProgram(
    uint Id,
    ushort Version,
    uint NameHash,
    uint TypeCount,
    uint NativeCount,
    uint CodeSize,
    uint DataSize,
    uint StaticsSize,
    uint GlobalsSize,
    uint GlobalsAlignment,
    uint ExecutableKey,
    IReadOnlyList<ScriptModule> Modules,
    int CodeOffset,
    int DataOffset)
{
    public const uint ResourceType = 0x59;
    public const ushort ExpectedVersion = 0x6f;
    private const int ModuleSize = 0x18;

    public uint ExecutableRva => ((ExecutableKey >> 12) | (ExecutableKey << 20)) ^ Id;

    public static ScriptProgram? Parse(RageResource r)
    {
        if (r.Sys.Length < 0x150) return null;
        ushort version = r.U16(0x18);
        if (version != ExpectedVersion) return null;
        int moduleCount = (int)Math.Min(r.U32(0x140), 4096);
        var modules = new List<ScriptModule>();
        if (r.SysOff(r.U64(0x148)) is { } m && m + (long)moduleCount * ModuleSize <= r.Sys.Length)
            for (int i = 0; i < moduleCount; i++)
            {
                int at = m + i * ModuleSize;
                modules.Add(new ScriptModule(r.U32(at), r.U32(at + 8), r.U32(at + 12), r.U32(at + 16), r.U32(at + 20)));
            }
        return new ScriptProgram(
            r.U32(0x10), version, r.U32(0x114), r.U32(0x28), r.U32(0xb8), r.U32(0xf8), r.U32(0xfc), r.U32(0x118), r.U32(0x128), r.U32(0x12c), r.U32(0x24), modules,
            r.SysOff(r.U64(0xe8)) ?? -1, r.SysOff(r.U64(0xf0)) ?? -1);
    }

    public IEnumerable<(int Offset, string Text)> DataStrings(RageResource r, int minLength = 4)
    {
        if (DataOffset < 0) yield break;
        int end = (int)Math.Min(r.Sys.Length, (long)DataOffset + DataSize);
        int start = -1;
        for (int i = DataOffset; i < end; i++)
        {
            byte b = r.Sys[i];
            bool printable = b is >= 0x20 and < 0x7f;
            if (printable) { if (start < 0) start = i; continue; }
            if (start >= 0 && b == 0 && i - start >= minLength)
                yield return (start - DataOffset, Encoding.ASCII.GetString(r.Sys, start, i - start));
            start = -1;
        }
    }
}
