/* RAGEFORGE - Skin Regions */

using RageForge.Gta6.Model;

namespace RageForge.Gta6.Peds;

public static class SkinRegions
{
    public const uint SelfLayer = 0x275822c4;
    private const int Regions = 256;

    public static bool Has(byte[] mask, int region)
    {
        int bit = region - 1;
        return bit >= 0 && bit >> 3 < mask.Length && (mask[bit >> 3] >> (bit & 7) & 1) != 0;
    }

    public static int Hide(IReadOnlyList<PedPiece> pieces, IReadOnlyList<IReadOnlyList<DecodedMesh>> meshes)
    {
        int hidden = 0;
        for (int i = 0; i < pieces.Count && i < meshes.Count; i++)
        {
            if (pieces[i].Look is not { } look) continue;
            var cross = new bool[Regions];
            var self = new bool[Regions];
            bool any = false;
            if (look.Layer is not 0 and not SelfLayer)
                for (int j = 0; j < pieces.Count; j++)
                    if (j != i && pieces[j].Look is { } other)
                        foreach (var (layer, mask) in other.Hides)
                            if (layer == look.Layer) any |= Mark(cross, mask);
            foreach (var (layer, mask) in look.Hides)
                if (layer == SelfLayer) any |= Mark(self, mask);
            if (!any) continue;
            foreach (var m in meshes[i])
            {
                if (m.Strands || m.Regions is not { } regions || regions.Length != 4 * m.Positions.Count) continue;
                bool Gone(uint v) => cross[regions[4 * v]] || self[regions[4 * v + 1]];
                var kept = new List<uint>(m.Indices.Count);
                for (int t = 0; t + 2 < m.Indices.Count; t += 3)
                {
                    uint a = m.Indices[t], b = m.Indices[t + 1], c = m.Indices[t + 2];
                    if (Gone(a) && Gone(b) && Gone(c))
                    {
                        hidden++;
                        continue;
                    }
                    kept.Add(a);
                    kept.Add(b);
                    kept.Add(c);
                }
                m.Indices = kept;
            }
        }
        return hidden;
    }

    private static bool Mark(bool[] hide, byte[] mask)
    {
        bool any = false;
        for (int n = 1; n < Regions; n++)
            if (Has(mask, n))
            {
                hide[n] = true;
                any = true;
            }
        return any;
    }
}
