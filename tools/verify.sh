#!/bin/sh
# Runs every check that does not need the Unity editor. Exit code 0 = everything passed.
#   sh tools/verify.sh            checks only
#   sh tools/verify.sh --render   also renders the deformed test meshes with Blender
set -e
cd "$(dirname "$0")/.."
ROOT="$(pwd)"

echo "### 1/4 Physics core: solver verification suite"
dotnet run -c Release --project tests/Harness -- "$ROOT/results"

echo
echo "### 2/4 Unity scripts: compile against Unity reference assemblies"
dotnet build -c Release tests/UnityCompileCheck -v quiet -nologo

echo
dotnet build -c Release game/CrashSim.Game.csproj -v quiet -nologo

echo
echo "### 3/4 Go tool: vet, tests, build"
(cd tools/ctsd && go vet ./... && go test ./... && go build -o "$ROOT/bin/ctsd" .)

echo
echo "### 4/4 Structure files and recorded runs"
"$ROOT/bin/ctsd" validate results/structures/*.json
"$ROOT/bin/ctsd" compare results/runs/*.jsonl

if [ "$1" = "--render" ]; then
    echo
    echo "### Rendering deformed meshes"
    /Applications/Blender.app/Contents/MacOS/Blender -b -P tools/render_meshes.py -- results/meshes results/renders | grep rendered
fi
echo
echo "ALL CHECKS PASSED"
