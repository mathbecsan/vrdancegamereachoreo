using System;
using System.Collections.Generic;
using UnityEngine;

namespace Reachoreo.Levels
{
    /// <summary>All the levels with their own coach (made by Reachoreo > Levels > Make all levels). Every place's
    /// PlaceRig has a "Level coaches" object reading this, so a level's coach and its Reachy cues work everywhere.</summary>
    [CreateAssetMenu(menuName = "Reachoreo/Level registry")]
    public class LevelRegistry : ScriptableObject
    {
        [Serializable]
        public class Entry
        {
            public MixamoChoreo choreo;
            public MixamoChoreo mirrored;   // the same moves with mirrored clips, for a coach facing you
        }

        public List<Entry> levels = new List<Entry>();

        public Entry Find(string danceId) => string.IsNullOrEmpty(danceId) ? null : levels.Find(e => e.choreo != null && e.choreo.danceId == danceId);
    }
}
