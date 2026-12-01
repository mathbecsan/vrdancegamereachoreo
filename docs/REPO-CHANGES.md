# Where things moved (December 2026 reorganization)

Code is now grouped by the feature it implements, and a few scripts were renamed to say what triggers them or what
they do. Every file moved together with its `.meta`, so scenes and prefabs keep their references. Namespaces didn't
change.

## Renamed

| Before | After | Why |
|---|---|---|
| `EncendidoRobotPlayer` | `ReachyDancePlayer` | It plays every dance's Reachy parts, not just Encendido's. |
| `RobotExpressions` | `ControllerExpressionInput` | Triggered by the Touch controllers' buttons and sticks. |
| `RobotReactions` | `PerformanceReactions` | Reactions to how you danced (end of a dance, Follow me). |
| `RobotCamView` | `ReachyCameraWindow` | The floating window that shows what a Reachy sees. |
| `Robots/Scripts/Expressions.cs` | `Robots/Reachy/Scripts/ReachyExpressions.cs` | Holds the emotions library and `ExpressionPlayer` (classes unchanged). |
| `Game/Scripts/UiFx.cs` | `Game/Menus/UiFeedback.cs` | Menu sounds, button feedback and motion (classes unchanged). |

## Moved

| Before | After |
|---|---|
| `Game/Scripts/MenuFlow.cs`, `UiKit.cs` | `Game/Menus/` |
| `Game/Scripts/PerformanceDirector.cs`, `DanceFeedback.cs`, `FreestyleScore.cs`, `GameSession.cs` | `Game/Performance/` |
| `Game/Scripts/DanceLibrary.cs` | `Game/Songs/` |
| `Game/Scripts/DemoDancer.cs`, `PresentationRun.cs`, `Game/Editor/PresentationCapture.cs` | `Game/Demo/` (capture in `Game/Demo/Editor/`) |
| `Game/Scripts/Places.cs`, `Scripts/EstimatedDimension.cs` | `Places/Scripts/` |
| `Game/Editor/CommandLineBuild.cs` | `Editor/Build/` |
| `Game/Editor/CompanionSyncCheck.cs` | `Tests/Editor/` (with the new `ProjectChecks.cs`) |
| `Levels/Scripts/MixamoCoach.cs`, `MixamoTimeline.cs` | `Coach/Scripts/` |
| `Robots/Reachy_Mini.prefab`, `reachy_mini.glb`, `NOTICE.txt`, `LICENSE-Apache-2.0.txt` | `Robots/Reachy/` |
| `Robots/Scripts/ReachyRig.cs`, `ReachyLink.cs`, `FollowMe.cs` (and the renamed scripts above) | `Robots/Reachy/Scripts/` |
| `Dance/Data/encendido_robots.json` | `Robots/Reachy/Data/` |
| `Robots/Scripts/CompanionCrew.cs`, `CompanionCatalog.cs`, `DanceSense.cs` | `Robots/Companions/Scripts/` |
| `Robots/Stretch`, `Robots/Sprout`, `Robots/Gita` | `Robots/Companions/Stretch`, `…/Sprout`, `…/Gita` |
| `PLAN.md` | `docs/PLAN.md` |

All paths are under `Assets/Reachoreo/` except `PLAN.md`.

## Removed (unused)

- `Assets/Scenes/SampleScene.unity` and `Assets/Settings/SampleSceneProfile.asset`: the Mixed Reality template's
  sample scene. It isn't in the build; only the template's tutorial pointed at it.
- `Assets/_Recovery/0.unity`: a scene Unity saved after a crash.
- `Screenshots/`: screenshots of the November UI, which has changed since. Current images are in `docs/media/`.

## New

- `Tools/reachy.env.example`: the settings the real-robot scripts read from `Tools/reachy.env` (ignored by git).
- `Assets/Reachoreo/Tests/Editor/ProjectChecks.cs`: **Reachoreo > Test > Project checks**, also headless.
- `README.md`, `CONTRIBUTING.md`, `docs/ARCHITECTURE.md`, `docs/TROUBLESHOOTING.md`, `docs/media/`, `Tools/README.md`.

## If you have local changes from before

Git follows the moves. Rebase or merge as usual, and git applies your edits to the moved files. If you added a new
script inside an old folder (for example `Game/Scripts`), move it and its `.meta` into the matching new folder.
