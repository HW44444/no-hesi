#!/usr/bin/env bash
# Runs the engine-independent EditMode tests with dotnet + NUnit (serialised with a lock).
#   Tools/CoreTests/test.sh                      # all
#   Tools/CoreTests/test.sh --filter Name~Wheelie
set -uo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
if [ "${NOHESI_LOCKED:-}" != "1" ]; then
  exec env NOHESI_LOCKED=1 flock -w 900 -o "$HERE/.test.lock" "$0" "$@"
fi
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
dotnet test "$HERE/NoHesi.CoreTests.csproj" -nologo -v q -nodeReuse:false -p:UseSharedCompilation=false "$@" 2>&1 | grep -vE "VSTEST_ARTIFACTS|^$|Copyright|Test Execution Command"
