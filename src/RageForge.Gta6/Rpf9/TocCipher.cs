/* RAGEFORGE - Table Of Contents Cipher Session */

namespace RageForge.Gta6.Rpf9;

public static class TocCipher
{
    private static readonly Lock Gate = new();
    private static string? s_root;
    private static GameCipherClient? s_client;
    private static bool s_tried;

    public static string Reason { get; private set; } = "game folder not opened";

    public static void Use(string? gameRoot)
    {
        lock (Gate)
        {
            if (string.Equals(s_root, gameRoot, StringComparison.OrdinalIgnoreCase)) return;
            s_client?.Dispose();
            s_client = null;
            s_root = gameRoot;
            s_tried = false;
            Reason = gameRoot is null ? "game folder not opened" : string.Empty;
        }
    }

    public static bool IsAvailable(string gameRoot) =>
        GameExecutable.CanRun && GameExecutable.Find(gameRoot) is { } exe && GameExecutable.BuildOf(exe) is not null;

    public static IRpf9Cipher? Current
    {
        get
        {
            lock (Gate)
            {
                if (!s_tried && s_root is { } root)
                {
                    s_tried = true;
                    s_client = GameCipherClient.TryStart(root, out string reason);
                    Reason = reason;
                }
                return s_client;
            }
        }
    }

    public static void Shutdown() => Use(null);
}
