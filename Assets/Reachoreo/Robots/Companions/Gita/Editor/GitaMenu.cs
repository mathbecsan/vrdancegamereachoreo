using UnityEditor;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>Reachoreo > Robots > Add gitamini: builds Gitamini.prefab (scan + GitaRig) the first time, then
    /// drops one into the open scene at the selected object (or the origin).</summary>
    public static class GitaMenu
    {
        const string Folder = "Assets/Reachoreo/Robots/Companions/Gita/";
        const string GlbPath = Folder + "gitamini.glb";
        const string PrefabPath = Folder + "Gitamini.prefab";

        [MenuItem("Reachoreo/Robots/Add gitamini")]
        static void AddGita()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) ?? BuildPrefab();
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var at = Selection.activeTransform;
            if (at != null) go.transform.SetPositionAndRotation(at.position, at.rotation);
            Undo.RegisterCreatedObjectUndo(go, "Add gitamini");
            Selection.activeGameObject = go;
        }

        [MenuItem("Reachoreo/Robots/Rebuild gitamini Prefab")]
        public static GameObject BuildPrefab()
        {
            var glb = AssetDatabase.LoadAssetAtPath<GameObject>(GlbPath);
            if (glb == null) { Debug.LogError($"No {GlbPath}: run Tools/build_gita_glb.py first."); return null; }
            var root = new GameObject("Gitamini");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(glb, root.transform);
            model.name = "gitamini";
            root.AddComponent<GitaRig>().model = model.transform;
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Debug.Log($"Saved {PrefabPath}");
            return prefab;
        }
    }
}
