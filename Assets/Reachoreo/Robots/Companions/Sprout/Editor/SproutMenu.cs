using UnityEditor;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>Reachoreo > Robots > Add Sprout: builds Sprout.prefab (glb + SproutRig + SproutDancer) the first time,
    /// then drops one into the open scene at the selected object (or the origin).</summary>
    public static class SproutMenu
    {
        const string Folder = "Assets/Reachoreo/Robots/Companions/Sprout/";
        const string GlbPath = Folder + "sprout.glb";
        const string PrefabPath = Folder + "Sprout.prefab";

        [MenuItem("Reachoreo/Robots/Add Sprout")]
        static void AddSprout()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) ?? BuildPrefab();
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var at = Selection.activeTransform;
            if (at != null) go.transform.SetPositionAndRotation(at.position, at.rotation);
            Undo.RegisterCreatedObjectUndo(go, "Add Sprout");
            Selection.activeGameObject = go;
        }

        [MenuItem("Reachoreo/Robots/Rebuild Sprout Prefab")]
        public static GameObject BuildPrefab()
        {
            var glb = AssetDatabase.LoadAssetAtPath<GameObject>(GlbPath);
            if (glb == null) { Debug.LogError($"No {GlbPath}: run Tools/build_sprout_glb.py first."); return null; }
            var root = new GameObject("Sprout");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(glb, root.transform);
            model.name = "sprout";
            root.AddComponent<SproutRig>().model = model.transform;
            root.AddComponent<SproutDancer>();
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"Saved {PrefabPath}");
            return prefab;
        }
    }
}
