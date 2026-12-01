# Tools

Scripts that run outside Unity. Run them from the repository's root folder.

| Script | What it does | Needs |
|---|---|---|
| `analyze_song.py` | Maps a song for a level: beats, bars and sections (intro / verse / chorus / bridge / outro). `python3 Tools/analyze_song.py SONG.ogg --bpm 120 --downbeat 0.5 --out song_map.json` | Python 3, numpy, ffmpeg |
| `export_emotions.py` | Exports Pollen Robotics' Reachy Mini emotions library into `Assets/StreamingAssets/Expressions` (motion in the game's units, sounds as Vorbis). `python3 -I Tools/export_emotions.py` | Python 3, ffmpeg, the library in the Hugging Face cache |
| `build_stretch_glb.py` | Builds `Robots/Companions/Stretch/stretch3.glb` from Hello Robot's official URDF and meshes. | Python 3 (see the script's header) |
| `build_sprout_glb.py` | Builds `Robots/Companions/Sprout/sprout.glb`, cut into rigid links at the joints. | Python 3 (see the script's header) |
| `build_gita_glb.py` | Builds `Robots/Companions/Gita/gitamini.glb` from a photo scan: cut out, real scale, spinning wheels. | Python 3 (see the script's header) |
| `reachy_link.sh` | Connects the game to the real Reachy Minis: starts each robot's daemon (A on port 8000, B on 8001) and runs `adb reverse` so the headset reaches them over USB. `--sim` starts a simulated robot, `--stop` stops them. | the [reachy-dance](https://github.com/mathbecsan/Reachoreo) app's daemon, adb |
| `start_reachoreo.sh` | One-click session start: robots (restarts stuck ones and waits for motor power), headset link, volume, and the game. | same as above |

## Configuration

`reachy_link.sh` and `start_reachoreo.sh` read `Tools/reachy.env` if it exists. Copy the example and fill it in:

```bash
cp Tools/reachy.env.example Tools/reachy.env
```

`Tools/reachy.env` is ignored by git. It holds the path to the reachy-dance app, adb, and your robots' USB serial
ports. Nothing in it is secret, but it's specific to your computer.
