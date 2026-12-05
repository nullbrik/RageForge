/* RAGEFORGE - Command Line Arguments */

global using static CliArgs;

using System.Globalization;
using System.Numerics;

public static class CliArgs
{
    public static string? Option(string[] args, string name)
    {
        int i = Array.IndexOf(args, name);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }

    public static bool Flag(string[] args, string name) => args.Contains(name);

    public static int? IntOption(string[] args, string name) =>
        Option(args, name) is { } v && int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out int n) ? n : null;

    public static (Vector2 Centre, float Radius)? Area(string[] args, int at) =>
        args.Length >= at + 3 && float.TryParse(args[at], CultureInfo.InvariantCulture, out float x)
        && float.TryParse(args[at + 1], CultureInfo.InvariantCulture, out float y)
        && float.TryParse(args[at + 2], CultureInfo.InvariantCulture, out float radius)
            ? (new Vector2(x, y), radius) : null;
}
