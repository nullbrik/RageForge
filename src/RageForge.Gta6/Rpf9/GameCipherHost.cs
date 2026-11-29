/* RAGEFORGE - GTA VI Game Cipher Host */

using System.Buffers.Binary;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace RageForge.Gta6.Rpf9;

[SupportedOSPlatform("windows")]
public static unsafe partial class GameCipherHost
{
    private const uint CommitReserve = 0x3000;
    private const uint ExecuteReadWrite = 0x40;

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint VirtualAlloc(nint address, nuint size, uint type, uint protect);

    [LibraryImport("kernel32.dll", EntryPoint = "LoadLibraryW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    private static partial nint LoadLibrary(string name);

    [LibraryImport("kernel32.dll", StringMarshalling = StringMarshalling.Utf8)]
    private static partial nint GetProcAddress(nint module, string name);

    private sealed class Image
    {
        public required byte* Base;
        public required GameBuild Build;
        public readonly Dictionary<uint, nint> Keys = [];
        public readonly Dictionary<uint, nint> StreamContexts = [];
        public nint Free;
    }

    private static int Offset(byte[] file, int rva, int sections, int table)
    {
        for (int i = 0; i < sections; i++)
        {
            int s = table + i * 40;
            int va = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(s + 12));
            int raw = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(s + 16));
            int at = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(s + 20));
            if (rva >= va && rva < va + raw) return at + (rva - va);
        }
        throw new InvalidDataException($"RVA 0x{rva:x} is not in the file.");
    }

    private static Image Load(string exePath)
    {
        var build = GameExecutable.BuildOf(exePath) ?? throw new NotSupportedException("Unknown game build.");
        var file = File.ReadAllBytes(exePath);
        int pe = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(0x3C));
        int sections = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(pe + 6));
        int optional = pe + 24;
        int table = optional + BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(pe + 20));
        ulong preferred = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(optional + 24));
        int size = (int)((build.ImageSize + 0xFFFFu) & ~0xFFFFu);

        var mapped = VirtualAlloc((nint)preferred, (nuint)size, CommitReserve, ExecuteReadWrite);
        if (mapped == 0) mapped = VirtualAlloc(0, (nuint)size, CommitReserve, ExecuteReadWrite);
        if (mapped == 0) throw new OutOfMemoryException("Cannot map the game executable.");
        var trap = (byte*)VirtualAlloc(0, 0x1000, CommitReserve, ExecuteReadWrite);
        if (trap == null) throw new OutOfMemoryException("Cannot map the trap page.");
        new Span<byte>(trap, 0x1000).Fill(0xCC);
        var image = new Span<byte>((void*)mapped, size);

        for (int i = 0; i < sections; i++)
        {
            int s = table + i * 40;
            int va = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(s + 12));
            int raw = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(s + 16));
            int at = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(s + 20));
            file.AsSpan(at, raw).CopyTo(image.Slice(va, raw));
        }

        ulong delta = (ulong)mapped - preferred;
        if (delta != 0)
        {
            int relocRva = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(optional + 112 + 5 * 8));
            int relocSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(optional + 112 + 5 * 8 + 4));
            if (relocRva == 0) throw new NotSupportedException("The executable cannot be moved.");
            int o = Offset(file, relocRva, sections, table), end = o + relocSize;
            while (o + 8 <= end)
            {
                int page = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(o));
                int blockSize = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(o + 4));
                if (blockSize < 8) break;
                for (int j = 0; j < (blockSize - 8) / 2; j++)
                {
                    ushort e = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(o + 8 + j * 2));
                    if (e >> 12 != 10) continue;
                    var slot = image.Slice(page + (e & 0xFFF), 8);
                    BinaryPrimitives.WriteUInt64LittleEndian(slot, BinaryPrimitives.ReadUInt64LittleEndian(slot) + delta);
                }
                o += blockSize;
            }
        }

        var crt = LoadLibrary("ucrtbase.dll");
        if (crt == 0) throw new DllNotFoundException("ucrtbase.dll");
        string[] runtime = ["memcpy", "memmove", "memset", "memcmp", "malloc", "calloc", "free"];
        int importRva = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(optional + 112 + 8));
        for (int d = Offset(file, importRva, sections, table); ; d += 20)
        {
            int lookup = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(d));
            int name = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(d + 12));
            int thunks = BinaryPrimitives.ReadInt32LittleEndian(file.AsSpan(d + 16));
            if (name == 0) break;
            int names = Offset(file, lookup != 0 ? lookup : thunks, sections, table);
            for (int i = 0; ; i++)
            {
                ulong v = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(names + i * 8));
                if (v == 0) break;
                nint target = (nint)trap;
                if (v >> 63 == 0)
                {
                    int s = Offset(file, (int)(v & 0x7FFFFFFF) + 2, sections, table);
                    int n = file.AsSpan(s).IndexOf((byte)0);
                    string symbol = System.Text.Encoding.ASCII.GetString(file, s, n);
                    if (runtime.Contains(symbol)) target = GetProcAddress(crt, symbol);
                }
                BinaryPrimitives.WriteUInt64LittleEndian(image.Slice(thunks + i * 8, 8), (ulong)target);
            }
        }

        var result = new Image { Base = (byte*)mapped, Build = build, Free = GetProcAddress(crt, "free") };
        foreach (var (rva, routine) in new[] { (build.Allocate, "malloc"), (build.Free, "free") })
        {
            var code = image.Slice(rva, 14);
            code[0] = 0xFF;
            code[1] = 0x25;
            code.Slice(2, 4).Clear();
            BinaryPrimitives.WriteUInt64LittleEndian(code[6..], (ulong)GetProcAddress(crt, routine));
        }
        int list = Offset(file, build.KeyList, sections, table);
        for (int i = 0; i < build.KeyCount; i++)
        {
            int o = list + i * 24;
            ulong key = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(o));
            ulong address = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(o + 8));
            ulong length = BinaryPrimitives.ReadUInt64LittleEndian(file.AsSpan(o + 16));
            ulong rva = address - preferred;
            if (rva + length > (ulong)size) throw new InvalidDataException("Key list points outside the executable.");
            if ((byte)(key >> 24) == 2)
                result.Keys[(uint)(key >> 32)] = (nint)result.Base + (nint)rva;
        }
        return result;
    }

    private static void Check(Image image, uint status, string what)
    {
        if (status != image.Build.Success) throw new InvalidOperationException($"{what} failed (0x{status:x8}).");
    }

    private static nint BlockKey(Image image, uint keyId, byte* iv)
    {
        if (!image.Keys.TryGetValue(keyId, out var blob)) throw new KeyNotFoundException($"Key id 0x{keyId:x8} is not in the executable.");
        nint context = 0;
        var setKey = (delegate* unmanaged<nint, byte*, nint*, uint>)(image.Base + image.Build.BlockSetKey);
        Check(image, setKey(blob, iv, &context), "Block set-key");
        return context;
    }

    private static void BlockDecrypt(Image image, nint context, Span<byte> data)
    {
        int n = data.Length & ~15;
        if (n == 0) return;
        var output = new byte[n];
        var decrypt = (delegate* unmanaged<nint, byte*, nint, byte*, uint>)(image.Base + image.Build.BlockDecrypt);
        fixed (byte* source = data)
        fixed (byte* target = output)
            Check(image, decrypt(context, source, n, target), "Block decrypt");
        output.CopyTo(data);
    }

    private static void StreamDecrypt(Image image, uint keyId, byte* iv, Span<byte> data)
    {
        if (data.IsEmpty) return;
        if (image.StreamContexts.TryGetValue(keyId, out var context))
        {
            var setIv = (delegate* unmanaged<nint, byte*, nint, uint>)(image.Base + image.Build.StreamSetIv);
            Check(image, setIv(context, iv, 16), "Stream set-iv");
        }
        else
        {
            if (!image.Keys.TryGetValue(keyId, out var blob)) throw new KeyNotFoundException($"Key id 0x{keyId:x8} is not in the executable.");
            var setKey = (delegate* unmanaged<nint, byte*, nint, nint*, uint>)(image.Base + image.Build.StreamSetKey);
            nint created = 0;
            Check(image, setKey(blob, iv, 16, &created), "Stream set-key");
            image.StreamContexts[keyId] = context = created;
        }
        var output = new byte[data.Length];
        var decrypt = (delegate* unmanaged<nint, byte*, nint, byte*, uint>)(image.Base + image.Build.StreamDecrypt);
        fixed (byte* source = data)
        fixed (byte* target = output)
            Check(image, decrypt(context, source, data.Length, target), "Stream decrypt");
        output.CopyTo(data);
    }

    public static int Run(string exePath)
    {
        using var input = new BinaryReader(Console.OpenStandardInput());
        using var output = new BinaryWriter(Console.OpenStandardOutput());
        Image image;
        try
        {
            image = Load(exePath);
            Reply(output, null, []);
        }
        catch (Exception ex)
        {
            Reply(output, ex.Message, []);
            return 1;
        }
        Span<byte> iv = stackalloc byte[16];
        while (true)
        {
            int op;
            try { op = input.ReadByte(); }
            catch (EndOfStreamException) { return 0; }
            try
            {
                switch (op)
                {
                    case 1:
                        {
                            byte selector = input.ReadByte();
                            if (!image.Build.HeaderKeys.TryGetValue(selector, out var header)) throw new NotSupportedException($"Header key selector {selector} is not supported.");
                            Reply(output, null, BitConverter.GetBytes((ulong)BlockKey(image, header.KeyId, image.Base + header.Iv)));
                            break;
                        }
                    case 2:
                        {
                            uint keyId = input.ReadUInt32();
                            input.BaseStream.ReadExactly(iv);
                            fixed (byte* p = iv)
                                Reply(output, null, BitConverter.GetBytes((ulong)BlockKey(image, keyId, p)));
                            break;
                        }
                    case 3:
                        {
                            nint context = (nint)input.ReadUInt64();
                            input.BaseStream.ReadExactly(iv);
                            var setIv = (delegate* unmanaged<nint, byte*, uint>)(image.Base + image.Build.BlockSetIv);
                            fixed (byte* p = iv)
                                Check(image, setIv(context, p), "Block set-iv");
                            Reply(output, null, []);
                            break;
                        }
                    case 4:
                        {
                            nint context = (nint)input.ReadUInt64();
                            var data = input.ReadBytes(input.ReadInt32());
                            BlockDecrypt(image, context, data);
                            Reply(output, null, data);
                            break;
                        }
                    case 5:
                        {
                            uint keyId = input.ReadUInt32();
                            input.BaseStream.ReadExactly(iv);
                            var data = input.ReadBytes(input.ReadInt32());
                            fixed (byte* p = iv)
                                StreamDecrypt(image, keyId, p, data);
                            Reply(output, null, data);
                            break;
                        }
                    default:
                        return 2;
                }
            }
            catch (Exception ex) when (ex is not OutOfMemoryException)
            {
                Reply(output, ex.Message, []);
            }
        }
    }

    private static void Reply(BinaryWriter output, string? error, byte[] payload)
    {
        output.Write(error is null);
        if (error is null)
        {
            output.Write(payload.Length);
            output.Write(payload);
        }
        else
            output.Write(error);
        output.Flush();
    }
}
