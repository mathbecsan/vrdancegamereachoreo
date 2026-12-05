# Reachoreo VR

A VR dance game for **Meta Quest 3 / 3S**. You stand in a real place at Stanford, dance along with a coach, see
yourself in a mirror through Quest body tracking, and dance with two **Reachy Mini** robots, one on each side of you.
Other robots can join a song too: **Stretch 3**, **Sprout** and **gitamini**. When the real Reachy Minis are
plugged in, they dance with you as well.

![Dancing with the coach: the player (blue), the coach and the two Reachy Minis in the SRC dance studio](docs/media/gifs/dance-with-the-coach.gif)

*Dance with the coach in the SRC dance studio. The blue figure is the player, rated Excellent / Great / Nice / OK /
Miss on every count (recorded in the Unity simulator, music by Kevin MacLeod, CC BY 4.0).*

This repository is the game you play in the headset. The companion web app,
[Reachoreo](https://github.com/mathbecsan/Reachoreo), analyses a song and writes the dance files this game plays
(`reachoreo.dance/1`).

## What you can do

| | |
|---|---|
| **Dance with the coach.** Copy the coach in front of you, facing you or with its back to you. Every count, your arms are compared with the coach's and you get points, combos and Fever. | **Freestyle with Reachy.** Invent your own moves. You're judged on moving, variety, size, the beat, and how much the Reachys move because of you. |
| ![Song selection](docs/media/gifs/choosing-a-song.gif) | ![The Reachys copy the player in Follow me](docs/media/gifs/follow-me.gif) |
| *Pick a song by genre and heart your favourites.* | *Follow me: the Reachys copy your head, body and hands.* |
| **More robots per song.** Stretch 3, Sprout and gitamini dance the coach's moves, each in its own way, on the same beat as the Reachys. | **Places at Stanford.** The SRC dance studio, Hoover Tower, Memorial Church and the McMurtry Building. |
| ![Stretch 3, Sprout and gitamini dancing next to the coach and the Reachys](docs/media/gifs/companion-robots.gif) | ![Hoover Tower plaza](docs/media/screenshots/place-hoover-tower.jpg) |

[![Watch: a full swing level, from three camera angles (42 s, with sound)](docs/media/videos/level-zazie-swing-preview.jpg)](docs/media/videos/level-zazie-swing.mp4)

▶ **[Watch a whole level: Zazie, swing (42 s, with sound)](docs/media/videos/level-zazie-swing.mp4)**: a wide view,
then first person, then from the side.

## In real life

| | |
|---|---|
| ![Playtesting Reachoreo on a Quest 3 in the lab](docs/media/gifs/user-testing-real-headset.gif) | ![A real Reachy Mini dancing and reacting](docs/media/gifs/real-reachy-minis.gif) |
| *Playtesting on a real Quest 3 in the lab ([39 s video](docs/media/videos/user-testing-real-headset.mp4)).* | *A real Reachy Mini moving with the game ([36 s video](docs/media/videos/real-reachy-minis.mp4)).* |

## More gameplay

| | |
|---|---|
| ![Lagoa, a samba level with capoeira steps](docs/media/gifs/level-lagoa-samba.gif) | ![Vicious, a hip-hop level](docs/media/gifs/level-vicious-hip-hop.gif) |
| *Lagoa (samba, with capoeira steps).* | *Vicious (hip-hop).* |
| ![Freestyle with Reachy: improvising, rated on every beat](docs/media/gifs/freestyle-with-reachy.gif) | ![A tour of the places at Stanford](docs/media/gifs/places-at-stanford.gif) |
| *Freestyle with Reachy, to Reachoreo's own track.* | *The places: SRC studio, Hoover Tower, Memorial Church, McMurtry.* |

▶ Videos with sound: [four levels in 36 s](docs/media/videos/gameplay-four-levels.mp4) ·
[freestyle with Reachy](docs/media/videos/freestyle-with-reachy.mp4) ·
[places at Stanford](docs/media/videos/places-at-stanford.mp4).
More screenshots and the music credits are in [docs/media](docs/media/README.md).

## Get it running

You need **Unity 6000.3.28f1 (6.3 LTS)** with *Android Build Support* (OpenJDK, SDK and NDK), installed from Unity Hub.
A headset is optional: everything except body tracking and the real robots also runs in the Unity editor.

1. Clone and open the project:
   ```bash
   git clone https://github.com/mathbecsan/vrdancegamereachoreo.git
   ```
   In Unity Hub choose **Add → Add project from disk**, pick the folder, and open it with 6000.3.28f1. The first
   import downloads the packages and takes a while (it needs about 15 GB of free disk space).
2. **Play it in the editor (no headset).** Open `Assets/Reachoreo/Scenes/Place_DanceStudio.unity` and press Play.
   To see a dance without a headset, use **Reachoreo > Presentation > Capture everything**: a simulated player dances
   every level and the game reacts to it for real (it records videos into `~/Downloads`).
3. **Check the project.** **Reachoreo > Test > Project checks**, or headless:
   ```bash
   /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity -batchmode -quit -projectPath . -executeMethod Reachoreo.EditorTools.ProjectChecks.RunFromCommandLine -logFile -
   ```
   It fails on a missing script, scene, robot prefab or unreadable dance file, and warns about what a fresh clone
   doesn't have (see [Songs and Mixamo files](#songs-and-mixamo-files)).
4. **Build for the Quest.** Turn on developer mode on the headset, plug it in by USB and allow USB debugging, then
   either use **File → Build and Run** or build headless and install:
   ```bash
   /Applications/Unity/Hub/Editor/6000.3.28f1/Unity.app/Contents/MacOS/Unity -batchmode -quit -projectPath . -buildTarget Android -executeMethod Reachoreo.EditorTools.CommandLineBuild.Android -logFile build.log
   ```
   ```bash
   adb install -r Builds/Reachoreo.apk
   ```
   The app is `com.reachoreo.vr`. Stand on the orange cross with about 2 × 2 m of clear space.
5. **Optional: test the robots' sync.** In Play mode, **Reachoreo > Test > Companion sync check** plays a stretch of
   every song with all robots and reports how closely each one follows the coach.

### Songs and Mixamo files

Two kinds of files are kept out of git on purpose:

- **Song audio** (`song.ogg`). The built-in dances in `Assets/StreamingAssets/Dances/<id>/dance.json` are in the repo,
  but their songs aren't. Without one, the dance plays a click track at the song's tempo. The five built-in songs are
  Kevin MacLeod's (CC BY 4.0, incompetech.com); the web app's `tools/export_dance.py` writes `dance.json` and
  `song.ogg` together. Your own songs go only on the headset, in
  `/sdcard/Android/data/com.reachoreo.vr/files/Dances/<id>/`.
- **Mixamo animations** (`Assets/Reachoreo/Levels/Mixamo`). Adobe's terms don't allow sharing them. Download the
  clips listed in each level's spec from mixamo.com, then run **Reachoreo > Levels > Import Mixamo files from
  Downloads** and **Make all levels**. Until then, the coach uses its simpler built-in dance.

### Connecting the real Reachy Minis (optional)

Copy [`Tools/reachy.env.example`](Tools/reachy.env.example) to `Tools/reachy.env` and set your robots' USB ports, then:

```bash
Tools/reachy_link.sh
```

It starts each robot's daemon (Reachy A on port 8000, B on 8001) and uses `adb reverse` so the headset reaches them
over its USB cable, on any Wi-Fi. In the game, open **Settings** and turn on **Real Reachy Minis → Send moves** (Follow me and Freestyle turn it on by themselves). `Tools/reachy_link.sh --sim` tests
the link with a simulated robot.

## Where things are

| You see in the game | Code | Start reading at |
|---|---|---|
| Menus, song selection, setup screen | [`Game/Menus`](Assets/Reachoreo/Game/Menus) | `MenuFlow.cs` (every screen and button) |
| The dance clock, scoring, pause, results | [`Game/Performance`](Assets/Reachoreo/Game/Performance) | `PerformanceDirector.cs` |
| Ratings, combo and score next to the coach | [`Game/Performance`](Assets/Reachoreo/Game/Performance) | `DanceFeedback.cs`, `FreestyleScore.cs` |
| Built-in and personal songs | [`Game/Songs`](Assets/Reachoreo/Game/Songs), `Assets/StreamingAssets/Dances` | `DanceLibrary.cs` |
| The coach and its moves for each level | [`Coach`](Assets/Reachoreo/Coach), [`Levels`](Assets/Reachoreo/Levels) | `MixamoCoach.cs`, `Levels/Editor/LevelTools.cs` |
| The Reachy Minis (game and real robots) | [`Robots/Reachy`](Assets/Reachoreo/Robots/Reachy) | `ReachyDancePlayer.cs`, `ReachyLink.cs`, `FollowMe.cs` |
| Reachy moods and sounds | [`Robots/Reachy`](Assets/Reachoreo/Robots/Reachy) | `ControllerExpressionInput.cs`, `PerformanceReactions.cs` |
| Stretch 3, Sprout, gitamini | [`Robots/Companions`](Assets/Reachoreo/Robots/Companions) | `CompanionCrew.cs`, `DanceSense.cs` |
| Your body, hands and controllers | [`Player`](Assets/Reachoreo/Player) | `SelfAvatar.cs`, `InputModes.cs` |
| Places, the mirror | [`Places`](Assets/Reachoreo/Places) | `PlaceRig.cs`, `MirrorWorld.cs`, `Places.cs` |
| Simulated player, presentation videos | [`Game/Demo`](Assets/Reachoreo/Game/Demo) | `DemoDancer.cs`, `PresentationRun.cs` |
| Build and checks | [`Editor/Build`](Assets/Reachoreo/Editor/Build), [`Tests/Editor`](Assets/Reachoreo/Tests/Editor) | `CommandLineBuild.cs`, `ProjectChecks.cs` |
| Song analysis, robot models, real-robot scripts | [`Tools`](Tools) | [`Tools/README.md`](Tools/README.md) |

All paths are under `Assets/Reachoreo/` unless they start with `Assets/StreamingAssets` or `Tools`. The scenes are in
`Assets/Reachoreo/Scenes` (`Place_DanceStudio` is the main one).

**Docs:**
- [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md): how the pieces connect, with one button press followed all the way
  through.
- [CONTRIBUTING.md](CONTRIBUTING.md): how to make and check a change.
- [docs/TROUBLESHOOTING.md](docs/TROUBLESHOOTING.md): problems we've hit and how we fixed them.
- [docs/REPO-CHANGES.md](docs/REPO-CHANGES.md): where files moved in the December 2026 reorganization.
- [docs/PLAN.md](docs/PLAN.md): the original game plan.

## Credits

- **Reachy Mini** model and rig by Clément Plays, published by Pollen Robotics (Apache-2.0); the expressions come from
  Pollen's emotions library (Apache-2.0). See `Assets/Reachoreo/Robots/Reachy/NOTICE.txt`.
- **Stretch 3** from Hello Robot's stretch_urdf (Clear BSD); **Sprout** from Fauna Robotics' published views (CC BY
  4.0); **gitamini** from our own photo scan. See the `NOTICE.txt` in each folder under `Robots/Companions`.
- **Music** in the demos and built-in dances: Kevin MacLeod (incompetech.com), CC BY 4.0.
- **Dance animations**: Adobe Mixamo (used under Mixamo's terms; not redistributed).
- Built on Unity's Mixed Reality template, the XR Interaction Toolkit and the Meta XR SDKs.
