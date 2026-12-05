/* RAGEFORGE - Library Thumbnails */

using Avalonia.Media.Imaging;
using Avalonia.Threading;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;

namespace RageForge.Gui.ViewModels;

public sealed class LibraryThumbnails : IDisposable
{
    public const int Size = 256;
    private const int MaxPending = 160;

    private readonly string _dir;
    private readonly Func<string> _root;
    private readonly Func<Task<TextureCatalog>> _catalog;
    private readonly LinkedList<LibraryTile> _pending = new();
    private readonly HashSet<string> _failed;
    private readonly Lock _gate = new();
    private readonly CancellationTokenSource _cts = new();
    private TextureCatalog? _small;
    private bool _working;
    private long _used;

    public LibraryThumbnails(string gameKey, Func<string> root, Func<Task<TextureCatalog>> catalog)
    {
        _dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RageForge", "thumbs", gameKey, "v1");
        _root = root;
        _catalog = catalog;
        _failed = [];
        try
        {
            Directory.CreateDirectory(_dir);
            string failed = Path.Combine(_dir, "failed.txt");
            if (File.Exists(failed)) _failed = [.. File.ReadAllLines(failed)];
            _used = new DirectoryInfo(_dir).EnumerateFiles("*.png").Sum(f => f.Length);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public long BudgetBytes { get; set; } = 512L << 20;

    public long UsedBytes => Interlocked.Read(ref _used);

    public int Rendered { get; private set; }

    public static string Key(IndexEntry e) => $"{e.Archive}@{e.Offset:x}";

    private string FileOf(IndexEntry e) => Path.Combine(_dir, Key(e).Replace('/', '_').Replace('\\', '_').Replace('@', '_').Replace(':', '_') + ".png");

    public void Request(LibraryTile tile)
    {
        string file = FileOf(tile.Entry);
        bool failed;
        lock (_gate) failed = _failed.Contains(Key(tile.Entry));
        if (failed)
        {
            tile.ThumbnailFailed = true;
            return;
        }
        if (File.Exists(file))
        {
            _ = Task.Run(() =>
            {
                try
                {
                    using var s = File.OpenRead(file);
                    var bitmap = new Bitmap(s);
                    Dispatcher.UIThread.Post(() => tile.SetThumbnail(bitmap));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
                {
                }
            });
            return;
        }
        lock (_gate)
        {
            _pending.AddFirst(tile);
            while (_pending.Count > MaxPending) _pending.RemoveLast();
            if (_working) return;
            _working = true;
        }
        _ = Task.Run(WorkAsync);
    }

    private async Task WorkAsync()
    {
        try
        {
            _small ??= (await _catalog()).Resized(Size, 64L << 20);
            while (!_cts.IsCancellationRequested)
            {
                LibraryTile? tile;
                lock (_gate)
                {
                    tile = _pending.First?.Value;
                    if (tile is null)
                    {
                        _working = false;
                        return;
                    }
                    _pending.RemoveFirst();
                }
                if (!tile.IsWanted) continue;
                Render(tile);
            }
        }
        finally
        {
            lock (_gate) _working = false;
        }
    }

    private void Render(LibraryTile tile)
    {
        var e = tile.Entry;
        string file = FileOf(e);
        try
        {
            var r = e.Load(Path.Combine(_root(), e.Archive), withGfx: true);
            var meshes = Drawable.ExtractMeshes(r, _small!);
            if (meshes.Count == 0) throw new InvalidDataException("no mesh");
            var rgba = SoftwareRenderer.Render(meshes, Size, Size, 0.65f, 0.35f);
            var png = PngWriter.Write(rgba, (uint)Size, (uint)Size);
            File.WriteAllBytes(file, png);
            Interlocked.Add(ref _used, png.Length);
            Rendered++;
            using var s = new MemoryStream(png);
            var bitmap = new Bitmap(s);
            Dispatcher.UIThread.Post(() => tile.SetThumbnail(bitmap));
            Trim();
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException
                                       or UnauthorizedAccessException or NotSupportedException or OutOfMemoryException)
        {
            lock (_gate)
            {
                _failed.Add(Key(e));
                try { File.AppendAllLines(Path.Combine(_dir, "failed.txt"), [Key(e)]); }
                catch (IOException) { }
            }
            Dispatcher.UIThread.Post(() => tile.ThumbnailFailed = true);
        }
    }

    private void Trim()
    {
        if (UsedBytes <= BudgetBytes) return;
        try
        {
            var files = new DirectoryInfo(_dir).EnumerateFiles("*.png").OrderBy(f => f.LastWriteTimeUtc).ToList();
            long used = files.Sum(f => f.Length);
            foreach (var f in files)
            {
                if (used <= BudgetBytes * 9 / 10) break;
                used -= f.Length;
                f.Delete();
            }
            Interlocked.Exchange(ref _used, used);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Clear()
    {
        try
        {
            foreach (var f in new DirectoryInfo(_dir).EnumerateFiles())
                f.Delete();
            lock (_gate) _failed.Clear();
            Interlocked.Exchange(ref _used, 0);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public void Dispose() => _cts.Cancel();
}
