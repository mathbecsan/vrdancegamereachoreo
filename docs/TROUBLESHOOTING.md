# Troubleshooting

Problems we've hit while building and testing Reachoreo VR, and what fixed them.

## Unity and the project

**The first import fails with "No space left on device", or Unity shows "Opening file failed".**
The project's `Library` folder grows to about 13 GB on its first import. Free at least 15 GB, then press **Try Again**
in Unity's dialog (or reopen the project).

**A scene shows "The referenced script (Unknown) on this Behaviour is missing".**
A script was moved or renamed without its `.meta` file. Run **Reachoreo > Test > Project checks** to find which
object has it. Bring back the `.meta` (`git log --follow` on the file helps), or reassign the script.

**The coach dances a simple routine instead of the level's moves.**
The Mixamo animation files aren't in the repo (Adobe's terms). Download the clips each level lists, then run
**Reachoreo > Levels > Import Mixamo files from Downloads** and **Make all levels**. Project checks lists which
levels are missing clips.

**A built-in song plays only a click track.**
Its `song.ogg` isn't in the repo. Put the song next to its `dance.json` in `Assets/StreamingAssets/Dances/<id>/`
(the web app's `tools/export_dance.py` writes both).

**Builds started from a script never begin, or Play mode is very slow.**
Unity slows down when it isn't the front app. Click on the Unity window, or run builds headless (`-batchmode`, see
the README).

## Headset

**The headset doesn't show up in `adb devices`.**
Use a data USB-C cable, wake the headset and put it on, and accept **Allow USB debugging** (tick "Always allow"). If it
shows as `unauthorized`, unplug it, run `adb kill-server`, plug it back in and accept again.

**"Developer mode must be allowed to use this app… your parent or guardian must allow you to use developer mode."**
Horizon OS thinks the headset's main account is supervised (a teen account, or an old Family Center link), so it
blocks apps installed from a computer. It isn't a problem with the game. In the Meta Horizon phone app, check
**Menu → Family Center / Supervision** and remove any supervisor, or confirm your age if asked. Otherwise contact
Meta support, or have the lab admin set up the headset with an adult account as its only main account.

**Your own songs don't show up under "My songs".**
Push each file on its own; pushing a whole folder can stall:
```bash
adb push dance.json /sdcard/Android/data/com.reachoreo.vr/files/Dances/<id>/dance.json
```
```bash
adb push song.ogg /sdcard/Android/data/com.reachoreo.vr/files/Dances/<id>/song.ogg
```
Then restart the game.

**Body tracking says "waiting to see you".**
Allow body tracking for Reachoreo when the headset asks, or later in the headset's settings under movement tracking.
Then stand on the orange cross and keep your arms in view for a moment. The ready check before a dance shows the
tracking status in plain words.

**On campus Wi-Fi (Stanford Visitor), Meta shows "token fetch rejected".**
Open the browser on the headset and accept the network's sign-in page. The game itself works offline.

## Real Reachy Minis

**The game can't reach the robots ("Reachy A link failed (127.0.0.1:8000)").**
Run `Tools/reachy_link.sh` with the headset plugged in. It starts the daemons and runs `adb reverse` for ports 8000
and 8001. Campus networks block devices from talking to each other, so the link uses the USB cable, not Wi-Fi.

**"Port 8000 is taken by a robot simulator".**
Another program is running a simulated Reachy. Close it (or `Tools/reachy_link.sh --stop`) and run the script again.

**A robot is "not plugged in".**
Check its serial port with `ls /dev/cu.usbmodem*` and put it in `Tools/reachy.env` (`SERIAL_A`, `SERIAL_B`).

**Don't run the reachy-dance app's robot agents at the same time:** both would steer the same robots.
