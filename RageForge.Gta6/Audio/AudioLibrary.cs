/* RAGEFORGE - Audio Library */

using RageForge.Core.Audio;
using RageForge.Core.Hashing;
using RageForge.Gta6.Carve;
using RageForge.Gta6.Index;

namespace RageForge.Gta6.Audio;

public sealed record AudioStreamRef(string Archive, ulong Bank, ulong BankSize, uint Stream);

public sealed class AudioLibrary
{
    public const string MainArchive = "audio.rpf";

    private readonly string _root;
    private readonly AudioBankIndex _banks;
    private readonly Dictionary<uint, (ulong Offset, ulong Size)> _where = [];
    private readonly List<AudioMetaFile> _sounds = [];
    private readonly List<AudioMetaFile> _objects = [];
    private readonly Dictionary<uint, VehicleAudio> _vehicles = [];

    private AudioLibrary(string root, AudioBankIndex banks)
    {
        _root = root;
        _banks = banks;
        foreach (var b in banks.Banks)
            foreach (uint id in b.Ids) _where.TryAdd(id, (b.Offset, b.Size));
    }

    public static AudioLibrary Load(string gameRoot, IReadOnlyList<IndexEntry> index, string indexDir, Action<string>? progress = null)
    {
        var lib = new AudioLibrary(gameRoot, AudioBankIndex.LoadOrBuild(gameRoot, indexDir, index, MainArchive, progress));
        var same = index.Where(e => e.Archive.Equals(MainArchive, StringComparison.OrdinalIgnoreCase)).OrderBy(e => e.Offset).ToList();
        foreach (var e in same.Where(AudioWorkspace.IsMetaCandidate))
        {
            uint schema = uint.Parse(e.Sub, System.Globalization.NumberStyles.HexNumber);
            if (schema is not (AudioSchema.Sounds or AudioSchema.GameObjects)) continue;
            if (AudioWorkspace.ReadMeta(gameRoot, e, same, out _) is not { } bytes || AudioMetaFile.Parse(bytes) is not { } m) continue;
            (m.Schema == AudioSchema.Sounds ? lib._sounds : lib._objects).Add(m);
        }
        return lib;
    }

    public VehicleAudio? Vehicle(string model) => Vehicle(Joaat.Hash(model));

    public VehicleAudio? Vehicle(uint h)
    {
        if (_vehicles.TryGetValue(h, out var cached)) return cached;
        foreach (var m in _objects)
            if (VehicleSounds.Resolve(m, [h]).TryGetValue(h, out var va))
                return _vehicles[h] = va;
        return null;
    }

    public List<AudioStreamRef> Streams(uint sound)
    {
        var result = new List<AudioStreamRef>();
        foreach (var m in _sounds)
            if (m.TreeWaves([sound]).TryGetValue(sound, out var waves))
            {
                foreach (var (_, stream) in waves)
                    if (_where.TryGetValue(stream, out var b)) result.Add(new AudioStreamRef(MainArchive, b.Offset, b.Size, stream));
                break;
            }
        return result;
    }

    public List<AudioStreamRef> HornStreams(string model) => HornStreams(Joaat.Hash(model));

    public List<AudioStreamRef> HornStreams(uint model) =>
        Vehicle(model) is { } va ? [.. va.HornSounds.SelectMany(s => Streams(s).Take(1)).DistinctBy(s => s.Stream)] : [];

    public List<AudioStreamRef> SirenStreams(string model) => SirenStreams(Joaat.Hash(model));

    public List<AudioStreamRef> SirenStreams(uint model) =>
        Vehicle(model) is { } va ? [.. va.SirenSounds.SelectMany(Streams).DistinctBy(s => s.Stream)] : [];

    public IEnumerable<(string Label, AudioStreamRef? Stream)> ResidentSirens() =>
        VehicleSounds.ResidentSirens.Select(s => (s.Label, Streams(Joaat.Hash(s.Sound)).FirstOrDefault()));

    public DecodedAudio? Decode(AudioStreamRef r)
    {
        using var f = RageResource.OpenShared(Path.Combine(_root, r.Archive));
        var data = new byte[r.BankSize];
        f.Position = (long)r.Bank;
        f.ReadExactly(data);
        var stream = AwcStreams.Describe(data).FirstOrDefault(s => s.Id == r.Stream);
        return stream is null ? null : AwcDecoder.DecodeStream(data, stream);
    }
}
