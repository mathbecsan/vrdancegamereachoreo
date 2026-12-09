using UnityEditor;
using UnityEngine;

namespace Reachoreo.EditorTools
{
    /// <summary>Reachoreo > Robots > Add Mirokai: builds Mirokai.prefab (glb + MirokaiRig + MirokaiDancer) the first
    /// time, lists it in Resources/CompanionRobots so songs can bring it in, then drops one into the open scene.</summary>
    public static class MirokaiMenu
    {
        const string Folder = "Assets/Reachoreo/Robots/Companions/Mirokai/";
        const string GlbPath = Folder + "mirokai.glb";
        const string PrefabPath = Folder + "Mirokai.prefab";

        [MenuItem("Reachoreo/Robots/Add Mirokai")]
        static void AddMirokai()
        {
            var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(PrefabPath) ?? BuildPrefab();
            if (prefab == null) return;
            var go = (GameObject)PrefabUtility.InstantiatePrefab(prefab);
            var at = Selection.activeTransform;
            if (at != null) go.transform.SetPositionAndRotation(at.position, at.rotation);
            Undo.RegisterCreatedObjectUndo(go, "Add Mirokai");
            Selection.activeGameObject = go;
        }

        [MenuItem("Reachoreo/Robots/Rebuild Mirokai Prefab")]
        public static GameObject BuildPrefab()
        {
            var glb = AssetDatabase.LoadAssetAtPath<GameObject>(GlbPath);
            if (glb == null) { Debug.LogError($"No {GlbPath}: run Tools/build_mirokai_glb.py first."); return null; }
            var root = new GameObject("Mirokai");
            var model = (GameObject)PrefabUtility.InstantiatePrefab(glb, root.transform);
            model.name = "mirokai";
            root.AddComponent<MirokaiRig>().model = model.transform;
            root.AddComponent<MirokaiDancer>().phraseOffset = 2;
            var prefab = PrefabUtility.SaveAsPrefabAsset(root, PrefabPath);
            Object.DestroyImmediate(root);
            Register(prefab);
            Debug.Log($"Saved {PrefabPath}");
            return prefab;
        }

        /// <summary>Lists Mirokai with the other companion robots, on the player's right, past Reachy B, clear of the dance area.</summary>
        static void Register(GameObject prefab)
        {
            var cat = AssetDatabase.LoadAssetAtPath<CompanionCatalog>("Assets/Resources/CompanionRobots.asset");
            if (cat == null) { Debug.LogWarning("No Assets/Resources/CompanionRobots.asset"); return; }
            var r = cat.Find("mirokai");
            if (r == null) { r = new CompanionCatalog.Robot { id = "mirokai" }; cat.robots.Add(r); }
            r.displayName = "Mirokai";
            r.blurb = "Enchanted Tools' character robot: it balances on a ball, sways, waves and flicks its ears.";
            r.prefab = prefab;
            r.spot = new Vector3(2.2f, 0f, 0.9f);
            EditorUtility.SetDirty(cat);
            AssetDatabase.SaveAssets();
        }
    }
}
