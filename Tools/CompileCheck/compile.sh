#!/usr/bin/env bash
# Compile-checks the Unity assemblies against real UnityEngine reference assemblies using dotnet.
#   Tools/CompileCheck/compile.sh                 # Core + all Runtime + PlayMode tests
#   Tools/CompileCheck/compile.sh Physics Wheelie # Core + Runtime/Shared + Runtime/Physics + Runtime/Wheelie only
# Builds are serialised with a lock (closed before the build runs so compiler servers cannot inherit it).
set -uo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
if [ "${NOHESI_LOCKED:-}" != "1" ]; then
  exec env NOHESI_LOCKED=1 flock -w 900 -o "$HERE/.build.lock" "$0" "$@"
fi
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
"$HERE/fetch-refs.sh" >/dev/null
AREAS="$*"
status=0
build() {
  local proj="$1"; shift
  local out
  out=$(dotnet build "$HERE/$proj.csproj" -nologo -v q -clp:NoSummary -nodeReuse:false -p:UseSharedCompilation=false "$@" 2>&1)
  local rc=$?
  echo "$out" | grep -E "error CS|warning CS" | sed "s#$HERE/##" | sort -u | head -80
  if [ $rc -ne 0 ]; then echo "FAILED: $proj"; status=1; else echo "OK: $proj"; fi
}
build NoHesi.Core
if [ -n "$AREAS" ]; then
  props="$HERE/areas.generated.props"
  {
    echo '<Project><ItemGroup>'
    echo "  <Compile Include=\"$HERE/../../Assets/Scripts/Runtime/Shared/**/*.cs\" />"
    for a in $AREAS; do echo "  <Compile Include=\"$HERE/../../Assets/Scripts/Runtime/$a/**/*.cs\" />"; done
    echo '</ItemGroup></Project>'
  } > "$props"
  build NoHesi.Runtime -p:AreaBuild=true
  rm -f "$props"
else
  build NoHesi.Runtime
  build NoHesi.PlayModeTests
fi
exit $status
