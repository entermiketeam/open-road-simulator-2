#!/bin/sh
# Starts the game:  ./start.sh        (run it from the project folder)
# Builds if needed, picks a free port (8080 by default), waits until the server really answers,
# then opens the browser. Stop with Ctrl+C.
cd "$(dirname "$0")" || exit 1
for d in /opt/homebrew/bin /usr/local/share/dotnet /usr/local/bin "$HOME/.dotnet"; do
    [ -x "$d/dotnet" ] && case ":$PATH:" in *":$d:"*) ;; *) PATH="$d:$PATH" ;; esac
done
if ! command -v dotnet >/dev/null 2>&1; then
    echo ".NET SDK not found. Install it with:  brew install dotnet   — then run ./start.sh again."
    exit 1
fi

PORT="${PORT:-8080}"
if curl -s -m 2 "http://localhost:$PORT/api/meta" 2>/dev/null | grep -q '"cars"'; then
    echo "The game is already running: http://localhost:$PORT"
    [ -z "$NO_BROWSER" ] && open "http://localhost:$PORT"
    exit 0
fi
while lsof -nP -iTCP:"$PORT" -sTCP:LISTEN >/dev/null 2>&1; do
    echo "Port $PORT is used by another program, trying $((PORT + 1))."
    PORT=$((PORT + 1))
done

echo "Building the game (about a minute the first time)..."
if ! dotnet build -c Release game/CrashSim.Game.csproj -v quiet -nologo > /tmp/crashsim-build.log 2>&1; then
    cat /tmp/crashsim-build.log
    echo "The build failed (details above)."
    exit 1
fi

cd game || exit 1
dotnet bin/Release/net11.0/CrashSim.Game.dll --port "$PORT" &
SERVER=$!
trap 'kill $SERVER 2>/dev/null; exit 0' INT TERM
i=0
until curl -s -m 1 "http://localhost:$PORT/api/meta" 2>/dev/null | grep -q '"cars"'; do
    i=$((i + 1))
    if ! kill -0 $SERVER 2>/dev/null || [ $i -gt 60 ]; then echo "The game server did not start."; kill $SERVER 2>/dev/null; exit 1; fi
    sleep 0.5
done
echo
echo "READY. Open in your browser:  http://localhost:$PORT"
echo "To stop the game: Ctrl+C in this window."
[ -z "$NO_BROWSER" ] && open "http://localhost:$PORT"
wait $SERVER
