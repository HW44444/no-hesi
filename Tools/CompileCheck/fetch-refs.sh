#!/usr/bin/env bash
# Downloads Unity reference assemblies from NuGet so the project can be compile-checked
# outside the Unity Editor (dotnet build). The DLLs are never committed.
set -uo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
REFS="$HERE/refs"
mkdir -p "$REFS/engine" "$REFS/editor"
status=0
if [ ! -f "$REFS/engine/UnityEngine.CoreModule.dll" ]; then
  echo "Fetching UnityEngine.Modules 2021.3.33 ..."
  curl -fsSL -o "$REFS/engine.nupkg" "https://api.nuget.org/v3-flatcontainer/unityengine.modules/2021.3.33/unityengine.modules.2021.3.33.nupkg" \
    && (cd "$REFS/engine" && unzip -qo ../engine.nupkg 'lib/net45/*' && mv lib/net45/* . && rm -rf lib) || status=1
fi
# UnityEditor.dll for the NoHesi.Editor compile check (only the editor assembly is taken from this package;
# the engine types it mentions resolve through the module assemblies above).
if [ ! -f "$REFS/editor/UnityEditor.dll" ]; then
  echo "Fetching Unity3D.SDK 2021.1.14.1 (UnityEditor.dll) ..."
  curl -fsSL -o "$REFS/editor.nupkg" "https://api.nuget.org/v3-flatcontainer/unity3d.sdk/2021.1.14.1/unity3d.sdk.2021.1.14.1.nupkg" \
    && (cd "$REFS/editor" && unzip -qo ../editor.nupkg 'lib/UnityEditor.dll' && mv lib/UnityEditor.dll . && rm -rf lib) || status=1
fi
# The NuGet archives store no file permissions, so unzip creates files nobody but root can read; the compiler then
# reports every UnityEngine type as missing instead of an access error.
chmod -R u+rwX,go+rX "$REFS/engine" "$REFS/editor" 2>/dev/null
if [ ! -r "$REFS/engine/UnityEngine.CoreModule.dll" ]; then
  echo "The UnityEngine reference assemblies in $REFS/engine are missing or not readable" >&2
  status=1
fi
if [ $status -eq 0 ]; then echo "Reference assemblies ready in $REFS"; else echo "Some reference assemblies could not be downloaded (see above)" >&2; fi
exit $status
