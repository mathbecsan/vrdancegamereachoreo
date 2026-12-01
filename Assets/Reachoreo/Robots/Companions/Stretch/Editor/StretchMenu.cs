using UnityEditor;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>Reachoreo > Robots > Add Stretch 3: builds Stretch3.prefab (glb + StretchRig + StretchDancer) the
    /// first time, then drops one into the open scene at the selected object (or the origin).</summary>
    public static class StretchMenu
    {
        const string Folder = "Assets/Reachoreo/Robots/Companions/Stretch/";
        const string GlbPath = Folder + "stretch3.glb";
        const string PrefabPath = Folder + "Stretch3.prefab";

        [MenuItem("Reachoreo/Robots/Add Stretch 3")]
        static void AddStretch()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) ?? BuildPrefab();
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var at = Selection.activeTransform;
            if (at != null) go.transform.SetPositionAndRotation(at.position, at.rotation);
            Undo.RegisterCreatedObjectUndo(go, "Add Stretch 3");
            Selection.activeGameObject = go;
        }

        [MenuItem("Reachoreo/Robots/Rebuild Stretch 3 Prefab")]
        static GameObject BuildPrefab()
        {
            var glb = AssetDatabase.LoadAssetAtPath<GameObject>(GlbPath);
            if (glb == null) { Debug.LogError($"No {GlbPath}: run Tools/build_stretch_glb.py first."); return null; }
            var root = new GameObject("Stretch3");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(glb, root.transform);
            model.name = "stretch3";
            var rig = root.AddComponent<StretchRig>();
            rig.model = model.transform;
            root.AddComponent<StretchDancer>();
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"Saved {PrefabPath}");
            return prefab;
        }
    }
}
