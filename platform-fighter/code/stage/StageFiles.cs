using System.Collections.Generic;
using Godot;

// Reads and writes a stage's file, res://assets/stages/<id>/<id>.stage.json, for both the stage editor and the game.
// Saved and read like CharacterFiles: in the project folder when run from the editor, and in user:// in an exported build,
// where a saved copy is read in place of the shipped one
public static class StageFiles
{
    public static string ResourceFolder(StageId id) => $"res://assets/stages/{id}";

    // Where the stage's model and its textures live
    private static string ModelFolder(StageId id) => $"{ResourceFolder(id)}/Model";

    private static string StageName(StageId id) => $"{id}.stage.json";

    public static string WriteFolder(StageId id) => OS.HasFeature("editor")
        ? ResourceFolder(id)
        : $"user://stages/{id}";

    // Null when the stage has no file yet
    public static StageData ReadStage(StageId id)
    {
        // A saved copy first. From the editor this is the shipped file itself
        string path = $"{WriteFolder(id)}/{StageName(id)}";
        if (!FileAccess.FileExists(path)) path = $"{ResourceFolder(id)}/{StageName(id)}";
        if (!FileAccess.FileExists(path)) return null;
        return CharacterFileJson.ReadStage(FileAccess.GetFileAsString(path));
    }

    // The models in a stage's Model folder, by file name. Lists through the resource loader, since an exported build
    // only has the imported versions of these files
    public static List<string> ModelFiles(StageId id)
    {
        var files = new List<string>();
        foreach (string file in ResourceLoader.ListDirectory(ModelFolder(id)))
        {
            if (file.GetExtension().ToLower() is "obj" or "glb" or "gltf") files.Add(file);
        }
        return files;
    }

    // Null when the stage has no model, or it can't be loaded
    public static Node3D LoadModel(StageId id, StageModel model)
    {
        if (model == null) return null;
        string path = $"{ModelFolder(id)}/{model.File}";
        Resource resource = ResourceLoader.Exists(path) ? GD.Load(path) : null;
        // .obj files import as a mesh, and .glb and .gltf as a scene
        Node contents = resource switch
        {
            Mesh mesh => new MeshInstance3D { Mesh = mesh },
            PackedScene scene => scene.Instantiate(),
            _ => null,
        };
        if (contents == null)
        {
            GD.PushError($"Couldn't load the {id} stage's model, {path}");
            return null;
        }
        // Placed by a parent, so a scene keeps its root's own transform
        var root = new Node3D { Name = "Model", Position = model.Position, Scale = model.Scale };
        root.AddChild(contents);
        UsePixelFiltering(root);
        return root;
    }

    // Keeps pixel art sharp up close, like the character sprites. Imported materials blur between pixels by default
    private static void UsePixelFiltering(Node3D root)
    {
        // Not only owned nodes, since the ones made in code have no owner
        foreach (Node node in root.FindChildren("*", nameof(MeshInstance3D), owned: false))
        {
            var meshInstance = (MeshInstance3D)node;
            for (int surface = 0; surface < (meshInstance.Mesh?.GetSurfaceCount() ?? 0); surface++)
            {
                if (meshInstance.GetActiveMaterial(surface) is BaseMaterial3D material)
                {
                    material.TextureFilter = BaseMaterial3D.TextureFilterEnum.Nearest;
                }
            }
        }
    }

    public static void WriteStage(StageId id, StageData stage)
    {
        string folder = WriteFolder(id);
        DirAccess.MakeDirRecursiveAbsolute(folder);
        string path = $"{folder}/{StageName(id)}";
        using var access = FileAccess.Open(path, FileAccess.ModeFlags.Write);
        if (access == null)
        {
            GD.PushError($"Couldn't save {path}: {FileAccess.GetOpenError()}");
            return;
        }
        access.StoreString(CharacterFileJson.WriteStage(stage));
    }
}
