/* RAGEFORGE - Hair Blender Script */

namespace RageForge.Gta6.Export;

public static class HairBlenderScript
{
    public const string FileName = "import_hair_curves.py";

    public const string Text = """
        import sys
        import bpy

        def arguments():
            argv = sys.argv
            return argv[argv.index("--") + 1:] if "--" in argv else []

        def attribute(mesh, names, size):
            for name in names:
                a = mesh.attributes.get(name)
                if a is not None and len(a.data) == size:
                    if a.data_type in ("FLOAT_VECTOR",):
                        values = [0.0] * (size * 3)
                        a.data.foreach_get("vector", values)
                        return values, 3
                    if a.data_type in ("FLOAT_COLOR", "BYTE_COLOR"):
                        values = [0.0] * (size * 4)
                        a.data.foreach_get("color", values)
                        return values, 4
                    if a.data_type == "FLOAT2":
                        values = [0.0] * (size * 2)
                        a.data.foreach_get("vector", values)
                        return values, 2
                    values = [0.0] * size
                    a.data.foreach_get("value", values)
                    return values, 1
            return None, 0

        def root_uvs(mesh, size):
            if not mesh.uv_layers:
                return None
            uv = [0.0] * (size * 2)
            seen = [False] * size
            layer = mesh.uv_layers[0].data
            for loop in mesh.loops:
                v = loop.vertex_index
                if not seen[v]:
                    seen[v] = True
                    uv[2 * v] = layer[loop.index].uv[0]
                    uv[2 * v + 1] = layer[loop.index].uv[1]
            return uv

        def convert(obj, keep):
            k = int(obj.get("points_per_strand", 0))
            mesh = obj.data
            size = len(mesh.vertices)
            if k < 2 or size == 0 or size % k != 0:
                return None
            count = size // k
            positions = [0.0] * (size * 3)
            mesh.vertices.foreach_get("co", positions)
            curves = bpy.data.hair_curves.new(obj.name)
            curves.add_curves([k] * count)
            curves.position_data.foreach_set("vector", positions)
            width, _ = attribute(mesh, ("_WIDTH", "WIDTH", "_width"), size)
            if width is not None:
                radius = curves.attributes.get("radius") or curves.attributes.new("radius", "FLOAT", "POINT")
                radius.data.foreach_set("value", [w * 0.5 for w in width])
            colour, channels = attribute(mesh, ("Col", "Color", "COLOR_0", "Attribute"), size)
            if colour is not None and channels == 4:
                c = curves.attributes.new("color", "FLOAT_COLOR", "POINT")
                c.data.foreach_set("color", colour)
            for source, target in (("_CLUMP", "clump"), ("_VARIANT", "variant")):
                values, _ = attribute(mesh, (source, source.lower(), source[1:]), size)
                if values is not None:
                    a = curves.attributes.new(target, "INT", "CURVE")
                    a.data.foreach_set("value", [int(round(values[s * k])) for s in range(count)])
            u, _ = attribute(mesh, ("_ROOT_U", "_root_u", "ROOT_U"), size)
            v, _ = attribute(mesh, ("_ROOT_V", "_root_v", "ROOT_V"), size)
            uv = [x for i in range(size) for x in (u[i], 1.0 - v[i])] if u is not None and v is not None else root_uvs(mesh, size)
            if uv is not None:
                a = curves.attributes.get("surface_uv_coordinate") or curves.attributes.new("surface_uv_coordinate", "FLOAT2", "CURVE")
                a.data.foreach_set("vector", [x for s in range(count) for x in (uv[2 * s * k], uv[2 * s * k + 1])])
            result = bpy.data.objects.new(obj.name, curves)
            result.matrix_world = obj.matrix_world.copy()
            for key in ("points_per_strand", "strands", "slot", "placeholder", "guides", "bone"):
                if key in obj:
                    result[key] = obj[key]
            for collection in obj.users_collection:
                collection.objects.link(result)
            if not keep:
                name = obj.name
                bpy.data.objects.remove(obj, do_unlink=True)
                result.name = name
            return result

        def main():
            args = arguments()
            keep = "--keep-lines" in args
            files = [a for a in args if not a.startswith("--")]
            for path in files:
                bpy.ops.import_scene.gltf(filepath=path)
            made = 0
            for obj in list(bpy.data.objects):
                if obj.type == "MESH" and "points_per_strand" in obj:
                    if convert(obj, keep) is not None:
                        made += 1
            print("hair curves objects:", made)

        main()
        """;
}
