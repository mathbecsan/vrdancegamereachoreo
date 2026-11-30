using System.Collections.Generic;
using UnityEngine;

namespace Reachoreo.Levels.EditorTools
{
    /// <summary>
    /// One level, as the level tools make it (Reachoreo > Levels > Make all levels): its song, where it comes from and
    /// its licence, how the coach dances (Reachoreo's own moves for a style, on a base groove, and/or Mixamo clips),
    /// and which expressions the Reachys play on the song's moments.
    /// The song and its map live in Levels.local/&lt;localFolder&gt; (song.ogg or the source file, song_map.json from
    /// Tools/analyze_song.py). Free songs ship with the game (StreamingAssets/Dances); personal ones go to the headset only.
    /// </summary>
    [CreateAssetMenu(menuName = "Reachoreo/Level spec")]
    public class LevelSpec : ScriptableObject
    {
        public enum MoveSet { None, Merengue, HipHop }
        public enum CueStyle { Pop, Latin, HipHop }

        [Header("Song")]
        public string danceId = "my-level";
        public string title = "My level", artist = "", style = "pop";
        [Range(1, 3)] public int difficulty = 2;
        [Tooltip("Folder under Levels.local with song.ogg (or the source file below) and song_map.json.")]
        public string localFolder = "MyLevel";
        [Tooltip("The song file to convert to song.ogg if it isn't there yet (absolute path).")]
        public string songSource = "";
        [Tooltip("Free to share (CC BY etc.): ships with the game. Otherwise it's a personal song: headset only.")]
        public bool shipWithGame;
        public string licenseName = "", licenseUrl = "", licenseCredit = "";

        [Header("Coach")]
        [Tooltip("The Mixamo character (empty: the first one imported).")]
        public GameObject character;
        [Tooltip("Give this level's coach its own colours (its body and its joints).")]
        public bool tintCoach;
        public Color coachColor = new Color(0.85f, 0.3f, 0.25f), coachJointColor = new Color(0.15f, 0.15f, 0.17f);
        public MoveSet moveSet = MoveSet.None;
        [Tooltip("The groove Reachoreo's moves are built on (a Mixamo clip), and how many beats one of its cycles lasts.")]
        public AnimationClip baseGroove;
        public int baseGrooveBeats = 2;
        [Range(0f, 1f)] public float baseGrooveWeight = 1f;
        [Tooltip("Mixamo dance clips to use too (they're time-stretched and phase-aligned to the beat).")]
        public List<AnimationClip> mixamoClips = new List<AnimationClip>();
        [Tooltip("The coach changes moves every this many bars.")]
        public int barsPerMove = 4;

        [Header("Reachys")]
        public CueStyle cueStyle = CueStyle.Pop;
    }
}
