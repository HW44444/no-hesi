#!/usr/bin/env bash
# Downloads Unity reference assemblies from NuGet so the project can be compile-checked
# outside the Unity Editor (dotnet build). The DLLs are never committed.
set -euo pipefail
HERE="$(cd "$(dirname "$0")" && pwd)"
REFS="$HERE/refs"
mkdir -p "$REFS/engine"
if [ ! -f "$REFS/engine/UnityEngine.CoreModule.dll" ]; then
  echo "Fetching UnityEngine.Modules 2021.3.33 ..."
  curl -fsSL -o "$REFS/engine.nupkg" "https://api.nuget.org/v3-flatcontainer/unityengine.modules/2021.3.33/unityengine.modules.2021.3.33.nupkg"
  (cd "$REFS/engine" && unzip -qo ../engine.nupkg 'lib/net45/*' && mv lib/net45/* . && rm -rf lib)
fi
echo "Reference assemblies ready in $REFS"
