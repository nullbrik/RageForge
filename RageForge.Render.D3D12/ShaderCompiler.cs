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

    public static ReadOnlyMemory<byte> Compile(string file, string entry, DxcShaderStage stage, params (string Name, string Value)[] defines)
    {
        string source = Expand(file);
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
        return result.GetObjectBytecodeArray();
    }
}
