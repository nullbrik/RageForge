/* RAGEFORGE - Vehicle Horn And Siren Sounds */

using System.Buffers.Binary;
using RageForge.Core.Hashing;

namespace RageForge.Gta6.Audio;

public sealed class VehicleAudio
{
    public uint? HornSettings { get; set; }
    public List<uint> HornSounds { get; } = [];
    public uint? SirenSettings { get; set; }
    public List<uint> SirenSounds { get; } = [];
}

public static class VehicleSounds
{
    public const uint NullHornSound = 0xd956_c703;

    public static readonly (string Label, string Sound)[] ResidentSirens =
    [
        ("wail 1", "RESIDENT_VEHICLES_SIREN_WAIL_01"),
        ("wail 2", "RESIDENT_VEHICLES_SIREN_WAIL_02"),
        ("wail 3", "RESIDENT_VEHICLES_SIREN_WAIL_03"),
        ("wail 4", "RESIDENT_VEHICLES_SIREN_WAIL_04"),
        ("yelp 1", "RESIDENT_VEHICLES_SIREN_QUICK_01"),
        ("yelp 2", "RESIDENT_VEHICLES_SIREN_QUICK_02"),
        ("yelp 3", "RESIDENT_VEHICLES_SIREN_QUICK_03"),
        ("yelp 4", "RESIDENT_VEHICLES_SIREN_QUICK_04"),
        ("fire truck wail", "RESIDENT_VEHICLES_SIREN_FIRETRUCK_WAIL_01"),
        ("fire truck yelp", "RESIDENT_VEHICLES_SIREN_FIRETRUCK_QUICK_01"),
    ];

    private static readonly byte[] RootClasses = [9, 14, 21, 66, 72, 73, 218];

    public static Dictionary<uint, VehicleAudio> Resolve(AudioMetaFile m, IEnumerable<uint> models)
    {
        var result = new Dictionary<uint, VehicleAudio>();
        if (m.Schema != AudioSchema.GameObjects || AudioReferences.Read(m) is not { } refs) return result;
        var bytes = m.Bytes;
        int length = m.DataLength;
        uint? U(int o) => o >= 0 && o + 4 <= length ? BinaryPrimitives.ReadUInt32LittleEndian(bytes.AsSpan(8 + o)) : null;

        List<uint> Sounds(int oi, int preferFrom, bool skipNull)
        {
            var o = m.Objects[oi];
            var primary = new List<uint>();
            var fallback = new List<uint>();
            for (int off = o.Offset; off + 4 <= o.Offset + o.Size; off += 4)
            {
                if (refs.ExternalAtOffset(m, off) is not { Kind: AudioRefKind.Sound } r) continue;
                if (skipNull && r.Hash == NullHornSound) continue;
                var target = off - o.Offset >= preferFrom ? primary : fallback;
                if (!target.Contains(r.Hash)) target.Add(r.Hash);
            }
            foreach (uint h in fallback) if (!primary.Contains(h)) primary.Add(h);
            return primary;
        }

        uint horn = Joaat.Hash("horn"), siren = Joaat.Hash("siren");
        foreach (uint mh in models)
        {
            if (!m.ByHash.TryGetValue(mh, out int oi)) continue;
            int map = -1;
            for (int j = oi + 1; j < Math.Min(oi + 10, m.Objects.Count); j++)
            {
                byte cls = m.Objects[j].Class;
                if (cls == 168) { map = j; break; }
                if (Array.IndexOf(RootClasses, cls) >= 0) break;
            }
            if (map < 0) continue;
            var mo = m.Objects[map];
            int? Key(uint key)
            {
                for (int off = mo.Offset; off + 8 <= mo.Offset + mo.Size; off += 4)
                    if (U(off) == key && refs.ExternalAtOffset(m, off + 4) is { Kind: AudioRefKind.GameObject } r && m.ByHash.TryGetValue(r.Hash, out int k))
                        return k;
                return null;
            }
            var va = new VehicleAudio();
            if (Key(horn) is { } hi && m.Objects[hi].Class == 113)
            {
                va.HornSettings = m.Objects[hi].Hash;
                va.HornSounds.AddRange(Sounds(hi, 0x28, true));
            }
            if (Key(siren) is { } si)
            {
                int s112 = -1;
                if (m.Objects[si].Class == 112) s112 = si;
                else if (m.Objects[si].Class == 174)
                {
                    var so = m.Objects[si];
                    for (int off = so.Offset; off + 4 <= so.Offset + so.Size && s112 < 0; off += 4)
                        if (refs.ExternalAtOffset(m, off) is { Kind: AudioRefKind.GameObject } r && m.ByHash.TryGetValue(r.Hash, out int k) && m.Objects[k].Class == 112)
                            s112 = k;
                }
                if (s112 >= 0)
                {
                    va.SirenSettings = m.Objects[s112].Hash;
                    va.SirenSounds.AddRange(Sounds(s112, 0, false));
                }
            }
            if (va.HornSettings is not null || va.SirenSettings is not null) result[mh] = va;
        }
        return result;
    }

    public static IEnumerable<uint> AllVehicleModels(AudioMetaFile m)
    {
        for (int i = 0; i + 1 < m.Objects.Count; i++)
        {
            if (Array.IndexOf(RootClasses, m.Objects[i].Class) < 0) continue;
            for (int j = i + 1; j < Math.Min(i + 10, m.Objects.Count); j++)
            {
                byte cls = m.Objects[j].Class;
                if (cls == 168) { yield return m.Objects[i].Hash; break; }
                if (Array.IndexOf(RootClasses, cls) >= 0) break;
            }
        }
    }
}
