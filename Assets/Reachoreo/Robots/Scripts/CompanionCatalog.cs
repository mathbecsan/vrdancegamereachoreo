using System.Collections.Generic;
using UnityEngine;

namespace Reachoreo
{
    /// <summary>
    /// The robots that can join the Reachys (Resources/CompanionRobots.asset): their prefabs and where each stands,
    /// in the dance mark's space (x = player's right, z = toward the coach). They always turn to face the player.
    /// </summary>
    [CreateAssetMenu(menuName = "Reachoreo/Companion robots")]
    public class CompanionCatalog : ScriptableObject
    {
        [System.Serializable]
        public class Robot
        {
            public string id;
            public string displayName;
            [TextArea] public string blurb;
            public GameObject prefab;
            public Vector3 spot;
        }

        public List<Robot> robots = new List<Robot>();

        public Robot Find(string id) => robots.Find(r => r.id == id);

        static CompanionCatalog cached;
        public static CompanionCatalog Load() => cached != null ? cached : (cached = Resources.Load<CompanionCatalog>("CompanionRobots"));
    }
}
