#!/usr/bin/env bash
# Compile-checks the Unity assemblies against real UnityEngine reference assemblies using dotnet.
#   Tools/CompileCheck/compile.sh                 # Core + Runtime + Scenes + Editor + PlayMode tests
#   Tools/CompileCheck/compile.sh Physics         # Core + Runtime/Shared + Runtime/Physics only
#   Tools/CompileCheck/compile.sh Wheelie         # ... + Runtime/Wheelie and the areas its code refers to (deps_of below)
#   Tools/CompileCheck/compile.sh Scenes          # Core + all Runtime + the NoHesi.Scenes assembly (add Editor for NoHesi.Editor)
# The projects mirror the Unity assembly definitions: Runtime/Scenes is its own assembly (NoHesi.Scenes) on top of
# NoHesi.Runtime, and NoHesi.Scenes / NoHesi.Editor are compiled with UNITY_RENDER_PIPELINE_UNIVERSAL against the
# URP API shim in UrpShim/.
# Builds are serialised with a lock (closed before the build runs so compiler servers cannot inherit it).
set -uo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
if [ "${NOHESI_LOCKED:-}" != "1" ]; then
  exec env NOHESI_LOCKED=1 flock -w 900 -o "$HERE/.build.lock" "$0" "$@"
fi
export MSBUILDDISABLENODEREUSE=1 DOTNET_CLI_TELEMETRY_OPTOUT=1 DOTNET_NOLOGO=1
"$HERE/fetch-refs.sh" >/dev/null
if [ ! -r "$HERE/refs/engine/UnityEngine.CoreModule.dll" ]; then
  echo "FAILED: no UnityEngine reference assemblies to compile against (see the message above)"; exit 1
fi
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
build_editor() {
  if [ -f "$HERE/refs/editor/UnityEditor.dll" ]; then
    build NoHesi.Editor
  else
    echo "SKIPPED: NoHesi.Editor (refs/editor/UnityEditor.dll is missing; fetch-refs.sh could not download it)"
  fi
}
# Scenes and Editor are assemblies of their own, not folders of NoHesi.Runtime: asking for either builds the whole
# runtime (they reference all of it) and then the assembly itself.
# Which other areas' types each area's code uses. An area is built together with everything it needs, directly or not;
# add a name here when an area build reports a type of another area as missing.
deps_of() {
  case "$1" in
    Audio) echo "Crash Environment Physics Traffic" ;;
    Camera) echo "Audio Crash Environment Physics Progression Traffic UI" ;;
    Crash) echo "Physics Police Traffic Wheelie" ;;
    Environment) echo "Traffic" ;;
    Police) echo "Audio Crash Progression Traffic" ;;
    Progression) echo "Physics Police" ;;
    Traffic) echo "Crash Environment" ;;
    UI) echo "Audio Camera Physics Police Progression Traffic Wheelie" ;;
    Wheelie) echo "Crash Physics" ;;
  esac
}
with_deps() {
  local todo="$*" done="" a
  while [ -n "${todo// /}" ]; do
    set -- $todo
    a="$1"; shift; todo="$*"
    case " $done " in *" $a "*) continue ;; esac
    done="$done $a"
    todo="$todo $(deps_of "$a")"
  done
  echo "$done"
}
runtime_areas=""
want_scenes=0
want_editor=0
for a in $AREAS; do
  case "$a" in
    Scenes) want_scenes=1 ;;
    Editor) want_scenes=1; want_editor=1 ;;
    *) runtime_areas="$runtime_areas $a" ;;
  esac
done
build NoHesi.Core
if [ -n "$AREAS" ] && [ $want_scenes -eq 0 ]; then
  props="$HERE/areas.generated.props"
  {
    echo '<Project><ItemGroup>'
    echo "  <Compile Include=\"$HERE/../../Assets/Scripts/Runtime/Shared/**/*.cs\" />"
    for a in $(with_deps $runtime_areas); do echo "  <Compile Include=\"$HERE/../../Assets/Scripts/Runtime/$a/**/*.cs\" />"; done
    echo '</ItemGroup></Project>'
  } > "$props"
  build NoHesi.Runtime -p:AreaBuild=true
  rm -f "$props"
elif [ -n "$AREAS" ]; then
  build NoHesi.Runtime
  build NoHesi.Scenes
  if [ $want_editor -eq 1 ]; then build_editor; fi
else
  build NoHesi.Runtime
  build NoHesi.Scenes
  build_editor
  build NoHesi.PlayModeTests
fi
exit $status
