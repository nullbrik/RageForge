/* RAGEFORGE - World Scene Assembly */

using System.Collections.Generic;
using System.Linq;
using RageForge.Gta6.World;

namespace RageForge.Gui.Sources;

public static class WorldSceneAssembly
{
    public static Scene Assemble(List<SceneModel> models, List<SceneInstance> instances, int absent, float batchCell, float groupCell, bool textureArrays)
    {
        var raw = new Scene { Models = models, Instances = instances, MissingModels = absent };
        var groups = SceneBatcher.Groups(raw, groupCell, instanceAll: true);
        var scene = new Scene
        {
            Models = models,
            Instances = instances,
            MissingModels = absent,
            Batches = SceneBatcher.Build(raw, batchCell, textureArrays: textureArrays, instanceAll: true),
            InstanceGroups = groups,
            ModelBatches = SceneBatcher.MergeModels(raw, groups.Select(g => (g.Model, g.Tint)).Distinct()),
        };
        foreach (var model in models)
            foreach (var mesh in model.Meshes)
                mesh.ReleaseGeometry();
        return scene;
    }
}
