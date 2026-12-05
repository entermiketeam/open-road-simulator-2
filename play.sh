#!/bin/sh
# Starts the game:   ./play.sh      (from the project folder)
#
# Builds the game, starts the simulation server, waits until it really answers,
# opens the browser and keeps running until you press Ctrl+C.
#
# Optional variables:  PORT=8090 ./play.sh    another port
#                      NO_BROWSER=1 ./play.sh  do not open the browser

cd "$(dirname "$0")" || { echo "Could not change to the project folder."; exit 1; }
ROOT="$(pwd)"
PORT="${PORT:-8080}"
case "$PORT" in
    ''|*[!0-9]*) echo "ERROR: PORT must be a number, for example:  PORT=8090 ./play.sh"; exit 1 ;;
esac
URL="http://localhost:$PORT"
BUILD_LOG="${TMPDIR:-/tmp}/crashsim-build.log"
SERVER_LOG="${TMPDIR:-/tmp}/crashsim-server.log"

# --- dependencies -------------------------------------------------------------
for d in /opt/homebrew/bin /usr/local/share/dotnet /usr/local/bin "$HOME/.dotnet"; do
    [ -x "$d/dotnet" ] && case ":$PATH:" in *":$d:"*) ;; *) PATH="$d:$PATH" ;; esac
done
if ! command -v dotnet >/dev/null 2>&1; then
    echo "ERROR: .NET SDK not found."
    echo "Install it with:  brew install dotnet"
    echo "and run ./play.sh again."
    exit 1
fi
if [ ! -f "$ROOT/game/CrashSim.Game.csproj" ] || [ ! -f "$ROOT/game/wwwroot/index.html" ]; then
    echo "ERROR: game files not found in $ROOT/game."
    echo "Run ./play.sh from the project root folder."
    exit 1
fi

is_game() { curl -s -m 2 "http://localhost:$1/api/meta" 2>/dev/null | grep -q '"cars"'; }
open_browser() { [ -z "$NO_BROWSER" ] && open "$1" 2>/dev/null; }

# --- already running? no second copy needed -----------------------------------
if is_game "$PORT"; then
    echo "The game is already running: $URL"
    echo "(not starting a second server; to stop the running one press Ctrl+C in its Terminal window)"
    open_browser "$URL"
    exit 0
fi
if lsof -nP -iTCP:"$PORT" -sTCP:LISTEN >/dev/null 2>&1; then
    echo "ERROR: port $PORT is used by another program:"
    lsof -nP -iTCP:"$PORT" -sTCP:LISTEN | awk 'NR>1 {print "   " $1 " (PID " $2 ")"}'
    echo "Close it or start the game on another port, for example:  PORT=8090 ./play.sh"
    exit 1
fi

# --- build ------------------------------------------------------------------
echo "Building the game (about a minute the first time)..."
if ! dotnet build -c Release "$ROOT/game/CrashSim.Game.csproj" -v quiet -nologo > "$BUILD_LOG" 2>&1; then
    echo "ERROR: the build failed. Compiler messages:"
    grep -E "error|Error" "$BUILD_LOG" | head -20
    echo "Full log: $BUILD_LOG"
    exit 1
fi
DLL="$ROOT/game/bin/Release/net11.0/CrashSim.Game.dll"
if [ ! -f "$DLL" ]; then
    echo "ERROR: $DLL not found after the build"
    exit 1
fi

# --- server ------------------------------------------------------------------
cd "$ROOT/game" || exit 1
dotnet "$DLL" --port "$PORT" > "$SERVER_LOG" 2>&1 &
SERVER=$!

stop_server() {
    trap - INT TERM
    echo
    echo "Stopping the game..."
    kill "$SERVER" 2>/dev/null
    # give the server a few seconds to close cleanly, then make sure it is really gone
    n=0
    while kill -0 "$SERVER" 2>/dev/null && [ "$n" -lt 10 ]; do sleep 0.5; n=$((n + 1)); done
    kill -9 "$SERVER" 2>/dev/null
    wait "$SERVER" 2>/dev/null
    echo "The game has stopped."
    exit 0
}
trap stop_server INT TERM

tries=0
until is_game "$PORT"; do
    tries=$((tries + 1))
    if ! kill -0 "$SERVER" 2>/dev/null; then
        echo "ERROR: the game server exited while starting. Reason:"
        grep -m 3 -iE "exception|error|denied|in use" "$SERVER_LOG" | cut -c1-300
        echo "Full server log: $SERVER_LOG"
        exit 1
    fi
    if [ "$tries" -gt 60 ]; then
        echo "ERROR: the server did not answer within 30 seconds. Its messages:"
        tail -20 "$SERVER_LOG"
        kill "$SERVER" 2>/dev/null
        exit 1
    fi
    sleep 0.5
done

echo
echo "  GAME RUNNING:  $URL"
echo "  To stop:       Ctrl+C in this window"
echo
open_browser "$URL"

# Keep running while the server is alive; Ctrl+C is handled in stop_server.
wait "$SERVER"
CODE=$?
trap - INT TERM
if [ "$CODE" -ne 0 ] && [ "$CODE" -ne 130 ] && [ "$CODE" -ne 143 ]; then
    echo "ERROR: the game server exited unexpectedly (code $CODE). Last messages:"
    tail -20 "$SERVER_LOG"
    exit 1
fi
echo "The game has stopped."
