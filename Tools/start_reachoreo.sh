#!/bin/bash
# Start everything for a Reachoreo session, in one go (double-click "Start Reachoreo" on the Desktop):
#   1. each real Reachy that's plugged in: its software starts (or restarts if it's stuck), and we wait until it
#      reaches its motors; if it has no motor power we say so and keep retrying until the adapter is back on;
#   2. the headset: linked to the robots over its USB cable, volume up, and the game opened.
# Safe to run again at any time: robots already running fine are left alone.
cd "$(dirname "$0")/.."
# Your own settings (copy Tools/reachy.env.example to Tools/reachy.env): its values replace the defaults below.
ENV_FILE="$(cd "Tools" && pwd)/reachy.env"
if [[ -f $ENV_FILE ]]; then set -a; source "$ENV_FILE"; set +a; fi
APP="${REACHY_DANCE:-$HOME/Downloads/reachy-dance}"
DAEMON="$APP/.venv/bin/reachy-mini-daemon"
ADB="${ADB:-/Applications/Unity/Hub/Editor/6000.3.28f1/PlaybackEngines/AndroidPlayer/SDK/platform-tools/adb}"
LOGS="$APP/logs"; mkdir -p "$LOGS"
SERIAL_A="${SERIAL_A:-/dev/cu.usbmodem5B7B0101971}"
SERIAL_B="${SERIAL_B:-/dev/cu.usbmodem5B7B0111871}"

say() { printf '%s\n' "$*"; }
status() {  # port -> "state|error|sim"
  curl -s -m 3 "http://localhost:$1/api/daemon/status" | /usr/bin/python3 -c 'import sys,json
try:
  d=json.load(sys.stdin); print("%s|%s|%s" % (d.get("state"), d.get("error") or "", "sim" if d.get("simulation_enabled") or d.get("mockup_sim_enabled") else "real"))
except Exception: print("none||")' 2>/dev/null
}
ours() { [[ -f "$LOGS/vr_daemon_$1.pid" ]] && kill -0 "$(cat "$LOGS/vr_daemon_$1.pid")" 2>/dev/null; }
listening() { lsof -nP -iTCP:"$1" -sTCP:LISTEN >/dev/null 2>&1; }

start_daemon() {  # port serial
  nohup "$DAEMON" --fastapi-port "$1" --fastapi-host 0.0.0.0 --no-preload-datasets --headless -p "$2" >"$LOGS/vr_daemon_$1.log" 2>&1 &
  echo $! >"$LOGS/vr_daemon_$1.pid"
  for _ in $(seq 1 60); do listening "$1" && break; sleep 0.5; done
}
stop_daemon() { ours "$1" && kill "$(cat "$LOGS/vr_daemon_$1.pid")" 2>/dev/null; rm -f "$LOGS/vr_daemon_$1.pid"; sleep 3; }

robot() {  # name port serial
  local name=$1 port=$2 serial=$3
  if [[ ! -e $serial ]]; then say "  $name: not plugged in (USB), skipped."; return; fi
  if listening "$port" && ! ours "$port"; then
    IFS='|' read -r st err kind <<<"$(status "$port")"
    if [[ $kind == sim ]]; then say "  $name: port $port is taken by a robot SIMULATOR another program runs, so the real $name can't start. Close that program, then run this again."; return; fi
  fi
  for attempt in $(seq 1 12); do
    if ! listening "$port"; then start_daemon "$port" "$serial"; fi
    for _ in $(seq 1 20); do IFS='|' read -r st err kind <<<"$(status "$port")"; [[ $st == running || $st == error ]] && break; sleep 2; done
    if [[ $st == running ]]; then say "  $name: awake and ready."; return; fi
    if [[ $err == *otor* || $err == *ower* ]]; then
      [[ $attempt == 1 ]] && say "  $name: its MOTORS HAVE NO POWER. Check its power adapter: plugged into the robot and the wall, switched on. Waiting for it..."
      stop_daemon "$port"; sleep 7; continue
    fi
    say "  $name: its software says: ${st} ${err}. Restarting it..."; stop_daemon "$port"
  done
  say "  $name: still no motors after 2 minutes. Check the power adapter and the USB cable, then run Start Reachoreo again."
}

say "Reachoreo: starting"
say "Robots:"
robot "Reachy A" 8000 "$SERIAL_A"
robot "Reachy B" 8001 "$SERIAL_B"

say "Headset:"
if ! "$ADB" get-state >/dev/null 2>&1; then
  say "  not connected. Plug the Quest into this Mac with its USB-C cable; in the headset choose Allow (USB debugging)."
  for _ in $(seq 1 60); do "$ADB" get-state >/dev/null 2>&1 && break; sleep 2; done
fi
if "$ADB" get-state >/dev/null 2>&1; then
  "$ADB" reverse tcp:8000 tcp:8000 >/dev/null && "$ADB" reverse tcp:8001 tcp:8001 >/dev/null && say "  linked to the robots over USB."
  # Volume: at least 10 of 15 (the music is quiet below that).
  for _ in $(seq 1 15); do
    v=$("$ADB" shell dumpsys audio | grep -A6 '^- STREAM_MUSIC:' | grep -o 'streamVolume:[0-9]*' | cut -d: -f2)
    [[ -z $v || $v -ge 10 ]] && break; "$ADB" shell input keyevent 24
  done
  say "  volume ${v:-?} of 15."
  "$ADB" shell am start -n com.reachoreo.vr/com.unity3d.player.UnityPlayerGameActivity >/dev/null 2>&1 && say "  game opened: put the headset on."
else
  say "  still not connected: the game works on its own, but the real Reachys can't follow you without the cable."
fi
say ""
say "In the game: Settings > Real Reachy Minis shows each robot (Wake up, Sleep, Restart)."
