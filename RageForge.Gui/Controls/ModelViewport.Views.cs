/* RAGEFORGE - Model Viewport Views */

using System.Numerics;
using Avalonia;
using Avalonia.OpenGL;

namespace RageForge.Gui.Controls;

public enum ViewportView
{
    Shaded,
    Albedo,
    Normals,
    UvChecker,
    TextureGaps,
    Wireframe,
    SingleSlot,
}

public sealed partial class ModelViewport
{
    public static readonly StyledProperty<ViewportView> ViewModeProperty =
        AvaloniaProperty.Register<ModelViewport, ViewportView>(nameof(ViewMode));

    public static readonly StyledProperty<int> SlotProperty =
        AvaloniaProperty.Register<ModelViewport, int>(nameof(Slot));

    public ViewportView ViewMode
    {
        get => GetValue(ViewModeProperty);
        set => SetValue(ViewModeProperty, value);
    }

    public int Slot
    {
        get => GetValue(SlotProperty);
        set => SetValue(SlotProperty, value);
    }

    public int SlotCount { get; private set; }

    public event Action<int, int>? SlotShownChanged;

    private const string ViewDeclarations = """
        uniform int uViewMode;
        uniform int uViewGap;

        """;

    private const string ViewDefinitions = """

        vec3 displayValue(vec3 c) {
            vec3 s = clamp(c, 0.0, 0.98);
        #ifdef HDR
            return pow(s, vec3(2.2));
        #else
            vec3 y = pow(s, vec3(2.2)) / 1.6;
            return y / max(1.0 - y, vec3(1e-3));
        #endif
        }

        vec3 viewModeColour(vec3 colour, vec4 base, vec3 n) {
            if (uViewMode == 1) return displayValue(base.rgb);
            if (uViewMode == 2) return displayValue(n * 0.5 + 0.5);
            if (uViewMode == 3) {
                vec2 c = floor(vUv * 8.0);
                float k = mod(c.x + c.y, 2.0) < 0.5 ? 0.9 : 0.35;
                return displayValue(mix(vec3(k), vec3(fract(vUv), 1.0), 0.3));
            }
            if (uViewMode == 4) {
                vec3 g = uViewGap == 2 ? vec3(0.95, 0.08, 0.05) : uViewGap == 1 ? vec3(0.95, 0.75, 0.05) : vec3(0.15, 0.75, 0.25);
                return displayValue(mix(base.rgb, g, 0.6));
            }
            return colour;
        }

        """;

    private const string WireVertexShader = """
        layout(location = 0) in vec3 aPos;
        uniform mat4 uMvp;
        void main() { gl_Position = uMvp * vec4(aPos, 1.0); }
        """;

    private const string WireFragmentShader = """
        uniform vec4 uColour;
        out vec4 fragColor;
        void main() { fragColor = uColour; }
        """;

    private int _uViewMode, _uViewGap, _wireProgram, _wireMvp, _wireColour, _boundGap = -1, _wireVersion = -1;
    private readonly Dictionary<int, (int Vao, int Ibo, int Count)> _wires = [];
    private GpuMesh? _solo;
    private (int Index, int Count) _soloShown = (-1, -1);

    private void LocateViews(GlInterface gl)
    {
        _uViewMode = gl.GetUniformLocationString(_program, "uViewMode");
        _uViewGap = gl.GetUniformLocationString(_program, "uViewGap");
    }

    private void InitViews(GlInterface gl, string header)
    {
        try
        {
            _wireProgram = Link(gl, header + WireVertexShader, header + WireFragmentShader);
            _wireMvp = gl.GetUniformLocationString(_wireProgram, "uMvp");
            _wireColour = gl.GetUniformLocationString(_wireProgram, "uColour");
        }
        catch (InvalidOperationException)
        {
            _wireProgram = 0;
        }
    }

    private void FreeWires(GlInterface gl)
    {
        foreach (var (vao, ibo, _) in _wires.Values)
        {
            gl.DeleteVertexArray(vao);
            gl.DeleteBuffer(ibo);
        }
        _wires.Clear();
    }

    private void FreeViews(GlInterface gl)
    {
        FreeWires(gl);
        if (_wireProgram != 0) gl.DeleteProgram(_wireProgram);
        _wireProgram = 0;
        _wireVersion = -1;
    }

    private void PrepareViews(GlInterface gl, bool world)
    {
        var mode = world && ViewMode is ViewportView.Wireframe or ViewportView.SingleSlot ? ViewportView.Shaded : ViewMode;
        gl.Uniform1i(_uViewMode, (int)mode);
        _boundGap = -1;
    }

    private void BindView(GlInterface gl, GpuMesh m)
    {
        if (ViewMode != ViewportView.TextureGaps || m.Gap == _boundGap) return;
        _boundGap = m.Gap;
        gl.Uniform1i(_uViewGap, m.Gap);
    }

    private void UpdateSolo(bool world)
    {
        _solo = null;
        if (world || ViewMode != ViewportView.SingleSlot) return;
        var meshes = _chunks.Values.SelectMany(c => c.Batches).Select(b => b.Mesh).ToList();
        int count = meshes.Count;
        if (count != SlotCount) SlotCount = count;
        if (count == 0) return;
        int index = ((Slot % count) + count) % count;
        _solo = meshes[index];
        if ((index, count) == _soloShown) return;
        _soloShown = (index, count);
        SlotShownChanged?.Invoke(index, count);
    }

    private bool SlotShown(GpuMesh m) => _solo is null || ReferenceEquals(m, _solo);

    private unsafe void DrawWireframe(GlInterface gl, Matrix4x4 mvp)
    {
        if (ViewMode != ViewportView.Wireframe || _wireProgram == 0) return;
        if (_wireVersion != _chunkVersion || _wires.Count == 0)
        {
            FreeWires(gl);
            _wireVersion = _chunkVersion;
            foreach (var chunk in _chunks.Values)
                foreach (var (mesh, _, vbo) in chunk.Posable)
                {
                    if (mesh.Strands || _wires.ContainsKey(vbo)) continue;
                    var edges = new HashSet<ulong>();
                    var lines = new List<uint>();
                    var ix = mesh.Indices;
                    for (int k = 0; k + 2 < ix.Count; k += 3)
                        for (int e = 0; e < 3; e++)
                        {
                            uint a = ix[k + e], b = ix[k + (e + 1) % 3];
                            ulong key = a < b ? (ulong)a << 32 | b : (ulong)b << 32 | a;
                            if (!edges.Add(key)) continue;
                            lines.Add(a);
                            lines.Add(b);
                        }
                    if (lines.Count == 0) continue;
                    int vao = gl.GenVertexArray();
                    gl.BindVertexArray(vao);
                    gl.BindBuffer(GL_ARRAY_BUFFER, vbo);
                    gl.EnableVertexAttribArray(0);
                    gl.VertexAttribPointer(0, 3, GL_FLOAT, 0, Stride, IntPtr.Zero);
                    int ibo = gl.GenBuffer();
                    gl.BindBuffer(GL_ELEMENT_ARRAY_BUFFER, ibo);
                    var data = lines.ToArray();
                    fixed (uint* p = data)
                        gl.BufferData(GL_ELEMENT_ARRAY_BUFFER, (IntPtr)((long)data.Length * sizeof(uint)), (IntPtr)p, GL_STATIC_DRAW);
                    gl.BindVertexArray(0);
                    _wires[vbo] = (vao, ibo, data.Length);
                }
        }
        gl.UseProgram(_wireProgram);
        gl.UniformMatrix4fv(_wireMvp, 1, false, &mvp);
        _uniform4f?.Invoke(_wireColour, 0.05f, 0.55f, 0.9f, 1f);
        gl.DepthMask(0);
        foreach (var (vao, _, count) in _wires.Values)
        {
            gl.BindVertexArray(vao);
            gl.DrawElements(GL_LINES, count, GL_UNSIGNED_INT, IntPtr.Zero);
        }
        gl.DepthMask(1);
        gl.BindVertexArray(0);
        gl.UseProgram(_program);
    }
}
