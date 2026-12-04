/* RAGEFORGE - Model Viewport Strands */

using System.Numerics;
using RageForge.Gta6.Model;

namespace RageForge.Gui.Controls;

public sealed partial class ModelViewport
{
    private Vector3 _strandEye;

    private int StrandShadowCount(GpuMesh m) =>
        m.Strand && m.StrandPiece is { } piece ? piece.ShadowIndices(m.Count, Vector3.Distance(_strandEye, m.StrandCentre), StrandLodRule.ReferenceLines, MathF.Tan(0.4f)) : m.Count;

    private int StrandDepthCount(GpuMesh m) =>
        m.Strand && m.StrandPiece is { } piece ? piece.DepthIndices(m.Count, Vector3.Distance(_strandEye, m.StrandCentre), StrandLodRule.ReferenceLines, MathF.Tan(0.4f)) : m.Count;
}
