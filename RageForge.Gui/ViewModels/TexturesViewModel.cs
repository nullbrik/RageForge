/* RAGEFORGE - Textures View Model */

using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RageForge.Core.Hashing;
using RageForge.Gta5.Writers;
using RageForge.Gta6.Index;
using RageForge.Gta6.Model;
using RageForge.Gta6.Names;
using RageForge.Gta6.Ttpf;
using RageForge.Gui.Imaging;
using RageForge.Gui.Sources;

namespace RageForge.Gui.ViewModels;

public static class TextureConverters
{
    public static readonly Avalonia.Data.Converters.IValueConverter Bold =
        new Avalonia.Data.Converters.FuncValueConverter<bool, Avalonia.Media.FontWeight>(b => b ? Avalonia.Media.FontWeight.Bold : Avalonia.Media.FontWeight.Normal);
}

public sealed record TextureRow(TtpfStore Store, TtpfTexture Texture)
{
    public string Hash => Texture.HashHex;
    public string StoreName => Path.GetFileNameWithoutExtension(Store.Path);
    public string SizeText => Texture.Slices > 1 ? $"{Texture.Width}x{Texture.Height}x{Texture.Slices}" : $"{Texture.Width}x{Texture.Height}";
    public string Format => Texture.FormatName;
    public uint Mips => Texture.Mips;
}

public sealed record TextureSlotRow(string Slot, ulong Texture, string Info, bool IsSelf, bool Exists)
{
    public string Hash => Texture.ToString("x16");
    public bool CanJump => Exists && !IsSelf;
}

public sealed record TextureModelRow(string Name, IndexEntry? Entry)
{
    public bool CanOpen => Entry is not null;
}

public sealed record TextureMaterialRow(string Header, IReadOnlyList<TextureSlotRow> Slots, IReadOnlyList<TextureModelRow> Models, string ModelsText);

public sealed partial class TexturesViewModel : ViewModelBase
{
    private const int MaxRows = 20000;
    private const int MaxModels = 40;
    public static readonly string[] Channels = ["RGBA", "RGB", "R", "G", "B", "A"];
    public static readonly string[] Sizes = ["Any size", "256 and up", "512 and up", "1024 and up", "2048 and up"];
    private const string AllStores = "All stores";
    private const string AllFormats = "All formats";

    private readonly MainViewModel _main;
    private TextureCatalog? _catalog;
    private List<TextureRow> _all = [];
    private Dictionary<ulong, TextureRow> _byHash = [];
    private Task<(TextureUsers Users, Dictionary<ulong, List<(int Material, uint Param)>> ByTexture, Dictionary<int, List<TextureUser>> ByMaterial)?>? _users;
    private Dictionary<(string, ulong), IndexEntry>? _entries;
    private CancellationTokenSource? _filterCts;
    private CancellationTokenSource? _decodeCts;
    private DecodedTexture? _decoded;

    public TexturesViewModel(MainViewModel main)
    {
        _main = main;
    }

    public ObservableCollection<TextureRow> Rows { get; } = [];
    public ObservableCollection<string> Stores { get; } = [AllStores];
    public ObservableCollection<string> Formats { get; } = [AllFormats];
    public ObservableCollection<TextureMaterialRow> UsedBy { get; } = [];

    public IReadOnlyList<string> ChannelNames => Channels;
    public IReadOnlyList<string> SizeNames => Sizes;

    [ObservableProperty] private string _search = string.Empty;
    [ObservableProperty] private string _store = AllStores;
    [ObservableProperty] private string _format = AllFormats;
    [ObservableProperty] private string _minSize = Sizes[0];
    [ObservableProperty] private bool _usedOnly;
    [ObservableProperty] private string _info = "Open this page to list every texture of the game's texture stores.";
    [ObservableProperty] private TextureRow? _selected;
    [ObservableProperty] private int _mip;
    [ObservableProperty] private IReadOnlyList<string> _mipLevels = [];
    [ObservableProperty] private string _channel = Channels[0];
    [ObservableProperty] private Bitmap? _preview;

    partial void OnPreviewChanged(Bitmap? oldValue, Bitmap? newValue) => oldValue?.Dispose();
    [ObservableProperty] private string _details = string.Empty;
    [ObservableProperty] private string _usedByInfo = string.Empty;
    [ObservableProperty] private bool _needsUsersIndex;
    [ObservableProperty] private bool _isLoading;

    public bool HasSelection => Selected is not null;

    public async Task ActivateAsync()
    {
        if (_main.Source is not Gta6Source gta6 || _catalog is not null) return;
        IsLoading = true;
        Info = "Reading the texture stores...";
        try
        {
            var catalog = await gta6.GetCatalogAsync();
            var rows = await Task.Run(() => catalog.Stores.SelectMany(s => s.Textures.Select(t => new TextureRow(s, t))).ToList());
            _catalog = catalog;
            _all = rows;
            _byHash = [];
            foreach (var r in rows) _byHash.TryAdd(r.Texture.Hash, r);
            foreach (var s in rows.Select(r => r.StoreName).Distinct().Order(StringComparer.OrdinalIgnoreCase)) Stores.Add(s);
            foreach (var f in rows.GroupBy(r => r.Format).OrderByDescending(g => g.Count()).Select(g => g.Key)) Formats.Add(f);
            _users = LoadUsersAsync();
            await RefilterAsync(false);
        }
        finally
        {
            IsLoading = false;
        }
    }

    private Task<(TextureUsers, Dictionary<ulong, List<(int, uint)>>, Dictionary<int, List<TextureUser>>)?> LoadUsersAsync() => Task.Run(() =>
    {
        try
        {
            if (TextureUsers.Load(TextureUsers.DefaultPath) is not { } users) return null;
            return ((TextureUsers, Dictionary<ulong, List<(int, uint)>>, Dictionary<int, List<TextureUser>>)?)(users, users.ByTexture(), users.ByMaterial());
        }
        catch (Exception ex) when (ex is IOException or FormatException or InvalidDataException or UnauthorizedAccessException)
        {
            return null;
        }
    });

    partial void OnSearchChanged(string value) => _ = RefilterAsync(true);
    partial void OnStoreChanged(string value) => _ = RefilterAsync(false);
    partial void OnFormatChanged(string value) => _ = RefilterAsync(false);
    partial void OnMinSizeChanged(string value) => _ = RefilterAsync(false);
    partial void OnUsedOnlyChanged(bool value) => _ = RefilterAsync(false);

    private async Task RefilterAsync(bool debounce)
    {
        _filterCts?.Cancel();
        _filterCts?.Dispose();
        var cts = _filterCts = new CancellationTokenSource();
        string q = Search.Trim().ToLowerInvariant();
        string store = Store, format = Format;
        uint min = Array.IndexOf(Sizes, MinSize) switch { 1 => 256, 2 => 512, 3 => 1024, 4 => 2048, _ => 0 };
        bool usedOnly = UsedOnly;
        try
        {
            if (debounce) await Task.Delay(200, cts.Token);
            var users = usedOnly && _users is not null ? await _users : null;
            if (usedOnly && users is null)
            {
                NeedsUsersIndex = true;
                UsedByInfo = "Build the texture users index to filter by use.";
            }
            ulong? named = q.Length > 0 && !IsHex(q) ? Murmur3.NameId(q) : null;
            var (list, total) = await Task.Run(() =>
            {
                var hits = new List<TextureRow>();
                int count = 0;
                foreach (var r in _all)
                {
                    if (cts.IsCancellationRequested) break;
                    if (store != AllStores && r.StoreName != store) continue;
                    if (format != AllFormats && r.Format != format) continue;
                    if (Math.Max(r.Texture.Width, r.Texture.Height) < min) continue;
                    if (q.Length > 0 && !(r.Hash.Contains(q, StringComparison.Ordinal) || r.Texture.Hash == named)) continue;
                    if (users is { } u && !u.Item2.ContainsKey(r.Texture.Hash)) continue;
                    count++;
                    if (hits.Count < MaxRows) hits.Add(r);
                }
                return (hits, count);
            }, cts.Token);
            if (cts.IsCancellationRequested) return;
            Rows.Clear();
            foreach (var r in list) Rows.Add(r);
            Info = total > list.Count ? $"{total:N0} textures ({list.Count:N0} shown, refine the filters)" : $"{total:N0} of {_all.Count:N0} textures";
        }
        catch (OperationCanceledException)
        {
        }
    }

    private static bool IsHex(string s) => s.All(char.IsAsciiHexDigit);

    partial void OnSelectedChanged(TextureRow? value)
    {
        OnPropertyChanged(nameof(HasSelection));
        if (value is null)
        {
            Preview = null;
            Details = string.Empty;
            UsedBy.Clear();
            return;
        }
        var t = value.Texture;
        MipLevels = [.. Enumerable.Range(0, Math.Max(1, (int)t.Mips)).Select(i => $"Mip {i}: {Math.Max(1u, t.Width >> i)}x{Math.Max(1u, t.Height >> i)}")];
        var (gap, best) = TextureUsers.Gap(value.Store, t);
        Details = $"{t.HashHex}    {value.SizeText}    {t.FormatName}    {t.Mips} mips    {StatusViewModel.Human((long)t.Size)}    {value.StoreName}"
                  + (gap == GapStatus.Ok ? string.Empty : $"    {gap switch { GapStatus.LowMip => $"full size missing, best mip {best}", GapStatus.Flat => "no decodable mip", _ => "layout not decodable" }}");
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (Selected != value) return;
            if (Mip == 0)
            {
                OnPropertyChanged(nameof(Mip));
                _ = DecodeAsync();
            }
            else
                Mip = 0;
        });
        _ = LoadUsedByAsync(value);
    }

    partial void OnMipChanged(int value)
    {
        if (value >= 0) _ = DecodeAsync();
    }

    partial void OnChannelChanged(string value) => ShowDecoded();

    private async Task DecodeAsync()
    {
        _decodeCts?.Cancel();
        _decodeCts?.Dispose();
        var cts = _decodeCts = new CancellationTokenSource();
        if (Selected is not { } row) return;
        uint full = Math.Max(row.Texture.Width, row.Texture.Height);
        uint maxDim = Math.Max(1u, full >> Math.Max(0, Mip));
        try
        {
            var decoded = await Task.Run(() => TtpfDecoder.Decode(row.Store, row.Texture, maxDim), cts.Token);
            if (cts.IsCancellationRequested || Selected != row) return;
            _decoded = decoded;
            ShowDecoded();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or ArgumentException or IndexOutOfRangeException or NotSupportedException)
        {
            _decoded = null;
            Preview = null;
            Details += $"    cannot decode: {ex.Message}";
        }
    }

    private void ShowDecoded()
    {
        if (_decoded is not { } d || d.Width == 0 || d.Height == 0) return;
        Preview = BitmapFactory.FromRgba(ChannelView(d.Rgba, Array.IndexOf(Channels, Channel)), (int)d.Width, (int)d.Height);
    }

    public static byte[] ChannelView(byte[] rgba, int channel)
    {
        if (channel <= 0) return rgba;
        var o = new byte[rgba.Length];
        for (int i = 0; i + 3 < rgba.Length; i += 4)
        {
            if (channel == 1)
            {
                o[i] = rgba[i];
                o[i + 1] = rgba[i + 1];
                o[i + 2] = rgba[i + 2];
            }
            else
            {
                byte v = rgba[i + channel - 2];
                o[i] = o[i + 1] = o[i + 2] = v;
            }
            o[i + 3] = 255;
        }
        return o;
    }

    public string? SuggestedName => Selected is { } r ? $"{r.Hash}_mip{Mip}{(Channel == Channels[0] ? "" : "_" + Channel.ToLowerInvariant())}.png" : null;

    public void ExportPng(string path)
    {
        if (_decoded is not { } d) return;
        try
        {
            File.WriteAllBytes(path, PngWriter.Write(ChannelView(d.Rgba, Array.IndexOf(Channels, Channel)), d.Width, d.Height));
            _main.Status = $"Saved {path}";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _main.Status = $"Cannot save: {ex.Message}";
        }
    }

    private async Task LoadUsedByAsync(TextureRow row)
    {
        UsedBy.Clear();
        if (_users is null)
        {
            UsedByInfo = string.Empty;
            return;
        }
        UsedByInfo = "Looking up the materials...";
        var users = await _users;
        if (Selected != row) return;
        if (users is not { } u)
        {
            NeedsUsersIndex = true;
            UsedByInfo = "No texture users index yet. Build it once (a job over every model) to see which materials and models use a texture.";
            return;
        }
        NeedsUsersIndex = false;
        if (!u.Item2.TryGetValue(row.Texture.Hash, out var uses))
        {
            UsedByInfo = "No indexed model uses this texture.";
            return;
        }
        var entries = _entries ??= _main.Source is Gta6Source g
            ? g.All.GroupBy(e => (e.Archive, e.Offset)).ToDictionary(x => x.Key, x => x.First())
            : [];
        var names = NameDictionary.Current;
        var result = await Task.Run(() => uses.GroupBy(x => x.Material).Select(group =>
        {
            int material = group.Key;
            var m = u.Item1.Materials[material];
            var slots = m.Slots.Select(s => new TextureSlotRow(names.Label(s.Param, NameContext.Param), s.Texture,
                _byHash.TryGetValue(s.Texture, out var other) ? $"{other.SizeText} {other.Format}" : "not in the stores",
                s.Texture == row.Texture.Hash, _byHash.ContainsKey(s.Texture))).ToList();
            var models = u.Item3.GetValueOrDefault(material) ?? [];
            var modelRows = models.Take(MaxModels).Select(x => new TextureModelRow(x.Name, entries.GetValueOrDefault((x.Archive, x.Offset)))).ToList();
            string shader = ShadingModels.Name(m.Shader) ?? names.Label(m.Shader, NameContext.Shader);
            return (Models: models.Count, Row: new TextureMaterialRow($"{shader}  ·  material {material.ToString(CultureInfo.InvariantCulture)}", slots, modelRows,
                models.Count > MaxModels ? $"used by {models.Count:N0} models ({MaxModels} listed)" : $"used by {models.Count:N0} model{(models.Count == 1 ? "" : "s")}"));
        }).OrderByDescending(x => x.Models).ToList());
        if (Selected != row) return;
        foreach (var r in result) UsedBy.Add(r.Row);
        UsedByInfo = $"{result.Count:N0} material{(result.Count == 1 ? "" : "s")} use this texture, {result.Sum(r => r.Models):N0} model uses";
    }

    [RelayCommand]
    private void Jump(TextureSlotRow? slot)
    {
        if (slot is null || !_byHash.TryGetValue(slot.Texture, out var row)) return;
        if (!Rows.Contains(row))
        {
            Store = AllStores;
            Format = AllFormats;
            MinSize = Sizes[0];
            UsedOnly = false;
            Search = row.Hash;
            Rows.Clear();
            Rows.Add(row);
        }
        Selected = row;
    }

    [RelayCommand]
    private void OpenModel(TextureModelRow? model)
    {
        if (model?.Entry is { } e) _main.Open(Models.RowItem.ForEntry(e));
    }

    [RelayCommand]
    private void BuildUsersIndex()
    {
        if (_main.BuildTextureUsers() is not { } job) return;
        _ = job.Completion.Task.ContinueWith(_ => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _users = LoadUsersAsync();
            if (Selected is { } r) _ = LoadUsedByAsync(r);
        }), TaskScheduler.Default);
        UsedByInfo = "Building the texture users index (see Jobs)...";
    }

    public void ShowTexture(ulong hash)
    {
        if (_byHash.ContainsKey(hash)) Jump(new TextureSlotRow(string.Empty, hash, string.Empty, false, true));
        else _main.Status = $"Texture {hash:x16} is not in the texture stores.";
    }
}
