# How Reachoreo VR works

The game is one Unity scene per place (`Assets/Reachoreo/Scenes/Place_*.unity`). Each place contains the same
**PlaceRig** prefab: the dance mark you stand on, the coach's spot, the mirror, the two Reachy spots, the menus, and
the game's main object, the **PerformanceDirector**. Everything else hangs off those two.

```
                  ┌──────────────── MenuFlow (Game/Menus) ────────────────┐
  you press  ───► │ screens: main, songs, setup, ready, HUD, pause, results │
  a button        └───────────────┬────────────────────────────────────────┘
                                  │ StartDance / StartFreestyle / StartFollowMe
                                  ▼
        ┌──────────── PerformanceDirector (Game/Performance) ─────────────┐
        │ state: Menu → Loading → CountIn → Playing → Finished (Paused)   │
        │ dance clock (follows the music) · beat (song's tracked counts)  │
        │ scores every count · events: Judged, Finished                   │
        └──┬──────────┬──────────────┬──────────────┬─────────────┬───────┘
           │          │              │              │             │
     ReachyDancePlayer  MixamoCoach  CompanionCrew   DanceFeedback  ReachyLink
     (Robots/Reachy)    (Coach)      (Robots/        (ratings,      (real robots,
     the Reachys'       the coach    Companions)     combo, score)  WebSocket)
     part, each frame   on the clock Stretch, Sprout,
                                     gitamini
```

## The main components

| Component | Folder | Job |
|---|---|---|
| `MenuFlow` | `Game/Menus` | Builds every screen from code (with `UiKit`) and handles every button. Holds the screen history for Back. Calls the director to start, pause and stop dances. |
| `UiKit`, `UiFeedback` | `Game/Menus` | Panels, buttons and text in the Bauhaus style; the menu's sounds (`UiSounds`), button hover/press feedback (`ButtonFx`) and motion. |
| `GameSession` | `Game/Performance` | What you chose (song, part, place, Reachys, companion robots per song) and saved settings (`PlayerPrefs`). Survives travelling between places. |
| `PerformanceDirector` | `Game/Performance` | The game loop of a dance: state machine, dance clock, count-in, click track or music, pause and resume, and the score. `BeatAt(t)` gives the music's beat from the song's tracked counts; every robot dances from it. Adds the helper components below to its own object at start. |
| `DanceFeedback`, `FreestyleScore` | `Game/Performance` | Show the rating for each count, the combo, Fever and points (listens to `Judged`); score freestyle (movement, variety, size, beat, Reachy). |
| `DanceLibrary` | `Game/Songs` | Loads the built-in dances (`StreamingAssets/Dances`, listed in `index.json`) and your own (the headset's app storage), and their songs. Defines the dance file format (`DanceFile`, schema `reachoreo.dance/1`). |
| `MixamoCoach`, `MixamoTimeline` | `Coach/Scripts` | Plays a level's coach: Mixamo clips cut into segments on the song's beats (`MixamoChoreo`, made by `Levels/Editor/LevelTools`), cross-faded and evaluated by hand on the dance clock. `DanceCoach` is the simpler built-in coach and the "facing you / back to you" setting. |
| `LevelRegistry`, `MixamoChoreo`, `LevelCues` | `Levels` | Which songs have a coach level, their moves, and the Reachys' expressions on the song's key moments. |
| `ReachyDancePlayer`, `ReachyRig` | `Robots/Reachy/Scripts` | Plays the dance file's two robot parts on the virtual Reachys, with the same unit conversion and safety limits as the real robots. |
| `ReachyLink` | `Robots/Reachy/Scripts` | Sends the Reachys' moves to the real Reachy Minis 30 times a second (WebSocket to each robot's daemon, ports 8000 and 8001). |
| `FollowMe` | `Robots/Reachy/Scripts` | Follow me and Freestyle: the Reachys copy your head, body and hands. |
| `ReachyExpressions`, `ControllerExpressionInput`, `PerformanceReactions`, `ReachyCameraWindow` | `Robots/Reachy/Scripts` | The emotions library and its player; controller buttons and sticks → a mood; reactions to how you danced; the window showing what a Reachy sees (right stick press). |
| `CompanionCrew`, `DanceSense`, `CompanionCatalog` | `Robots/Companions/Scripts` | Places Stretch 3, Sprout and gitamini for the songs you chose, plays a hidden copy of the coach slightly ahead of the music, and turns its pose into `DanceFeatures` each robot can use (or reads you, in Freestyle and Follow me). |
| `StretchRig`/`StretchDancer`, `SproutRig`/`SproutDancer`, `GitaRig` | `Robots/Companions/*` | Each robot's joints with their real ranges, speeds and accelerations, and how it dances: following the features, or its own beat routine for songs without a coach level. |
| `SelfAvatar`, `InputModes`, `PlayerAnchor` | `Player/Scripts` | Your body from Quest body tracking; hands and Touch controllers, interchangeable; putting you on the dance mark. |
| `PlaceRig`, `Places`, `MirrorWorld` | `Places/Scripts` | The shared layout of every place; the list of places and travelling between them; the mirror (a reflected copy of the room, correct in each eye). |
| `DemoDancer`, `PresentationRun`, `PresentationCapture` | `Game/Demo` | A simulated player whose body is fed to the game like body tracking, and the scripted run that records the presentation videos. |

### Data

| Data | Where | Written by |
|---|---|---|
| Dance files (`dance.json`: counts, phrases, robot parts, coach dancer) | `Assets/StreamingAssets/Dances/<id>/`, or the headset's `files/Dances/<id>/` | the web app's `tools/export_dance.py` |
| Song audio (`song.ogg`) | next to each `dance.json` (kept out of git) | the web app |
| Coach levels (`*_Choreo.asset`, `LevelRegistry.asset`) | `Assets/Reachoreo/Levels/<Level>/` | **Reachoreo > Levels > Make all levels** (from `LevelSpec` assets, `Levels.local/` songs and `Tools/analyze_song.py` maps) |
| Reachy expressions (motion + sound) | `Assets/StreamingAssets/Expressions/` | `Tools/export_emotions.py` |
| Companion robots and their spots | `Assets/Resources/CompanionRobots.asset` | by hand in the Inspector |

## One interaction, end to end: "Dance with the coach"

Here is what happens from pressing **Dance with the coach** on a song's card to seeing "Great!" next to the coach.

1. **The press.** The button was made by `UiKit.Button(..., () => StartFromSong(false))` in
   `MenuFlow.BuildSongs` (`Game/Menus/MenuFlow.cs`). Either input clicks it: a controller ray with the trigger, a
   pinch, or a poke, all through the XR Interaction Toolkit's UI input. `InputModes` keeps hands and controllers
   interchangeable, and `ButtonFx` plays the click sound.
2. **The menu hands over.** `MenuFlow.StartFromSong` hides the menu (`HideMenuForDance`) and calls
   `director.StartDance(GameSession.Song, 0)`.
3. **The director gets ready** (`PerformanceDirector.StartDance`, `Game/Performance/PerformanceDirector.cs`). It
   loads the song's robot parts into `ReachyDancePlayer`, shows or hides the coach and Reachys from `GameSession`, and
   resets the score. If the song's audio isn't loaded yet, the state is **Loading** until `DanceLibrary` has it. Then
   `BeginCountIn` sets the state to **CountIn** (four counts with a click, when Count-in is on in the setup), and then to **Playing**, starting the
   music at the first downbeat.
4. **Every frame while Playing** (`PerformanceDirector.Update`):
   - the dance clock is read from the music (`danceTime = music.time - firstDownbeat`), so nothing drifts from the
     song;
   - `robots.Drive(danceTime)` poses both virtual Reachys, and `ReachyLink` sends the same pose a little early to
     the real ones;
   - `MixamoCoach` evaluates the level's coach on the same clock;
   - `CompanionCrew` evaluates the hidden coach 0.15 s ahead, and each companion robot turns those features into its
     own joint goals, on `BeatAt(danceTime)`;
   - `Score(dt)` compares your tracked arms (`Bone("FullBody_...")`: Quest body tracking, or the `DemoDancer`) with
     the coach's, frame by frame.
5. **A count ends.** `Score` notices the count index changed (`CountIndex`, from the song's tracked counts) and
   calls `JudgeBeat`. That turns the count's match into Excellent / Great / Nice / OK / Miss, updates the combo,
   Fever and points, and raises **`Judged(rating, combo, points)`**.
6. **You see it.** `DanceFeedback.OnJudged` (`Game/Performance/DanceFeedback.cs`) shows "GREAT!", the combo and
   the new score next to the coach, with its colour and sound.
7. **The dance ends.** At the end of the part, `Finish` sets the state to **Finished** and raises **`Finished`**.
   `MenuFlow.OnDanceFinished` opens the results screen. `PerformanceReactions` makes the Reachys react to how in
   sync you were: happy above 80 %, calm and kind from 55 %, otherwise a friendly "oops".

Freestyle goes through the same path, with `StartFreestyle`, `FreestyleTick` and `FreestyleScore`, and
`FollowMe` making the Reachys copy you. Follow me has no score.

## Conventions

- **Feature folders.** Each feature's runtime code is in `<Feature>/Scripts` or directly in `Game/<Feature>`. Its
  editor-only code is in an `Editor` folder next to it. Tests and checks are in `Tests/Editor`.
- **Names say what they do.** Input handlers are named after their trigger (`ControllerExpressionInput`), reactions
  after what they react to (`PerformanceReactions`), and players after what they play (`ReachyDancePlayer`).
- **Real robot limits everywhere.** Every robot moves only within its real joints' ranges and speeds, so a
  move that works in the game also works on the real robot.
- **Everything follows the music clock.** Nothing has its own timer while a dance plays. Pausing, restarting or
  jumping to a part is just a new `danceTime`.
- **Personal and licensed media stay out of git:** personal songs, Mixamo clips and unlicensed reference photos
  (see `.gitignore`).
