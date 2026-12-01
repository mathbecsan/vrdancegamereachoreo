# Contributing to Reachoreo VR

Thanks for helping! This page covers making a change and checking it. [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md)
explains how the pieces fit together.

## Setup

1. Install **Unity 6000.3.28f1** with Android Build Support from Unity Hub, and open the project (see the
   [README](README.md#get-it-running)).
2. For the Python tools: Python 3 with `numpy`, and `ffmpeg` on your PATH (`brew install ffmpeg`).
3. For the real robots: copy `Tools/reachy.env.example` to `Tools/reachy.env` and fill it in. That file is ignored by
   git.

## Making a change

- **Put code with its feature** (see the [map in the README](README.md#where-things-are)): runtime code in the
  feature's folder, editor-only code in an `Editor` folder next to it, checks in `Assets/Reachoreo/Tests/Editor`.
- **Move and rename inside Unity** (Project window), or move the `.meta` file together with its file. Unity links
  scenes and prefabs to scripts by the GUID in the `.meta`; lose it and the scene shows "Missing script".
- **A component's class name must match its file name** (`ReachyDancePlayer` in `ReachyDancePlayer.cs`).
- **Keep robots within their real limits.** Joint ranges, speeds and accelerations live in each rig (`ReachyRig`,
  `StretchRig`, `SproutRig`, `GitaRig`). Set goals; don't move joints directly.
- **Time everything from the dance clock** (`PerformanceDirector.DanceTime`, `BeatAt`), never from your own timer.
- **Never commit** personal songs, Mixamo FBX files, unlicensed photos, `Tools/reachy.env`, or your local editor
  settings (`Assets/Resources/DevAgentSettings.asset`, `ProjectSettings/Packages/com.unity.probuilder/Settings.json`).
  Run `git status` before committing.

## Checking a change

1. **Project checks:** **Reachoreo > Test > Project checks** (or headless, see the README). They must pass with 0
   errors.
2. **Play it:** open `Place_DanceStudio`, press Play, and try the flow you changed. Without a headset, the simulated
   player (`DemoDancer`) stands in for you. **Reachoreo > Presentation > Capture everything** runs every mode.
3. **Robots and sync:** in Play mode, **Reachoreo > Test > Companion sync check** reports, for every song, whether
   each robot follows the coach and its timing against the coach.
4. **Build:** `Reachoreo.EditorTools.CommandLineBuild.Android` (see the README) must succeed with 0 errors before you
   put it on a headset.

## Commits and pull requests

- Branch from `main`, keep commits focused, and say in the message what changed for the player and why.
- In the pull request, say how you checked the change (checks, Play mode, headset), and add a screenshot or GIF when
  something on screen changed. Demo media goes in `docs/media` (see [docs/media/README.md](docs/media/README.md)).
- Credit any new third-party asset in a `NOTICE.txt` next to it, and check that its licence allows sharing.
