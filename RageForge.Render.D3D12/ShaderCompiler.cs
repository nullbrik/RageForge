/* RAGEFORGE - Shader Compiler */

using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Vortice.Dxc;

namespace RageForge.Render.D3D12;

public static partial class ShaderCompiler
{
    private static readonly Assembly Self = typeof(ShaderCompiler).Assembly;

    [GeneratedRegex("^\\s*#include\\s+\"([^\"]+)\"\\s*$", RegexOptions.Multiline)]
    private static partial Regex IncludePattern();

    public static string Source(string name)
    {
        using var stream = Self.GetManifestResourceStream("Shaders." + name)
            ?? throw new FileNotFoundException($"Embedded shader {name} is missing.");
        using var reader = new StreamReader(stream, Encoding.UTF8);
        return reader.ReadToEnd();
    }

    public static string Expand(string name, HashSet<string>? seen = null)
    {
        seen ??= new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!seen.Add(name)) return string.Empty;
        return IncludePattern().Replace(Source(name), m => Expand(m.Groups[1].Value, seen));
    }

    public static string CacheFolder { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge", "shadercache");

    public static int CacheHits { get; private set; }

    public static int CacheMisses { get; private set; }

    public static ReadOnlyMemory<byte> Compile(string file, string entry, DxcShaderStage stage, params (string Name, string Value)[] defines)
    {
        string source = Expand(file);
        string key = string.Join('|', [CompilerTag, file, entry, stage.ToString(), .. defines.Select(d => d.Name + "=" + d.Value), source]);
        string path = Path.Combine(CacheFolder, $"{entry}-{CacheKey(key)}.dxil");
        if (ReadCached(path, key.Length) is { } cached)
        {
            CacheHits++;
            return cached;
        }
        var options = new DxcCompilerOptions
        {
            ShaderModel = DxcShaderModel.Model6_6,
            OptimizationLevel = 3,
            HLSLVersion = 2021,
        };
        var macros = defines.Select(d => new DxcDefine { Name = d.Name, Value = d.Value }).ToArray();
        using var result = DxcCompiler.Compile(stage, source, entry, options, file, macros);
        if (result.GetStatus().Failure)
            throw new InvalidOperationException($"{file}:{entry} failed to compile:{Environment.NewLine}{result.GetErrors()}");
        var bytes = result.GetObjectBytecodeArray();
        CacheMisses++;
        WriteCached(path, key.Length, bytes);
        return bytes;
    }

    private const string CompilerTag = "dxc-sm66-o3-hlsl2021-v1";

    private static string CacheKey(string text)
    {
        ulong a = 14695981039346656037UL, b = 0x9E3779B97F4A7C15UL;
        foreach (char c in text)
        {
            a = (a ^ c) * 1099511628211UL;
            b = (b ^ c) * 0x100000001B3UL + 0x632BE59BD9B4E019UL;
            b ^= b >> 29;
        }
        return $"{a:x16}{b:x16}";
    }

    private static ReadOnlyMemory<byte>? ReadCached(string path, int keyLength)
    {
        try
        {
            if (!File.Exists(path)) return null;
            var data = File.ReadAllBytes(path);
            if (data.Length <= 8 || BitConverter.ToInt32(data, 0) != 0x4C495844 || BitConverter.ToInt32(data, 4) != keyLength) return null;
            return data.AsMemory(8);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static void WriteCached(string path, int keyLength, byte[] bytecode)
    {
        try
        {
            Directory.CreateDirectory(CacheFolder);
            var data = new byte[bytecode.Length + 8];
            BitConverter.TryWriteBytes(data.AsSpan(0), 0x4C495844);
            BitConverter.TryWriteBytes(data.AsSpan(4), keyLength);
            bytecode.CopyTo(data, 8);
            string temp = path + "." + Environment.ProcessId + ".tmp";
            File.WriteAllBytes(temp, data);
            File.Move(temp, path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
        }
    }
}
