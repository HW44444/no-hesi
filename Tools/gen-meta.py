#!/usr/bin/env python3
"""Generates Unity .meta files for assets under Assets/ that do not have one, and checks the pinned GUIDs.

Unity would create .meta files itself on first import, but scene and settings YAML
reference scripts and assets by GUID, so those GUIDs must be stable and known ahead
of time. A NEW meta gets GUID = md5 of the repository-relative path (lower-case,
forward slashes), unless the path is in PINNED below. Existing metas are never
rewritten, and many of them were created by other means, so most GUIDs in the
repository are NOT the md5 of their path: do not delete metas expecting this script
to reproduce them. Only the GUIDs that something references are reproducible:

  * the five scene bootstrap scripts (md5 of the path, referenced by Assets/Scenes/*.unity),
  * the five scenes (1a0b...3c01..05, referenced by ProjectSettings/EditorBuildSettings.asset),
  * the URP assets under Assets/Settings (2b1c...5d01..03, the renderer and the global
    settings, referenced by QualitySettings.asset / GraphicsSettings.asset / each other).

Usage:  python3 Tools/gen-meta.py            # create missing metas (pinned GUIDs for pinned paths)
        python3 Tools/gen-meta.py --print Assets/Scripts/Runtime/Foo.cs   # the guid a new meta would get
        python3 Tools/gen-meta.py --check    # verify pinned GUIDs, GUID references, duplicates and orphans
"""
import hashlib, os, re, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

def md5_guid(rel_path: str) -> str:
    rel = rel_path.replace("\\", "/").lower()
    return hashlib.md5(rel.encode("utf-8")).hexdigest()

# GUIDs that scene / settings YAML references and that therefore must never change (keys are lower-case paths).
PINNED = {
    "assets/scenes/boot.unity": "1a0b1c2d3e4f5a6b7c8d9e0f1a2b3c01",
    "assets/scenes/mainmenu.unity": "1a0b1c2d3e4f5a6b7c8d9e0f1a2b3c02",
    "assets/scenes/gameplay.unity": "1a0b1c2d3e4f5a6b7c8d9e0f1a2b3c03",
    "assets/scenes/shop.unity": "1a0b1c2d3e4f5a6b7c8d9e0f1a2b3c04",
    "assets/scenes/physicstest.unity": "1a0b1c2d3e4f5a6b7c8d9e0f1a2b3c05",
    "assets/settings/urp-low.asset": "2b1c3d4e5f6a7b8c9d0e1f2a3b4c5d01",
    "assets/settings/urp-medium.asset": "2b1c3d4e5f6a7b8c9d0e1f2a3b4c5d02",
    "assets/settings/urp-high.asset": "2b1c3d4e5f6a7b8c9d0e1f2a3b4c5d03",
    "assets/settings/urp-renderer.asset": "47dd9508c76f8079f0637bad76fcecb4",
    "assets/settings/universalrenderpipelineglobalsettings.asset": "3c2d4e5f6a7b8c9d0e1f2a3b4c5d6e01",
}
# The bootstrap scripts are pinned to the md5 of their path (what the scene files were written against).
for _name in ("Boot", "MainMenu", "Gameplay", "Shop", "PhysicsTest"):
    _path = f"assets/scripts/runtime/scenes/{_name.lower()}bootstrap.cs"
    PINNED[_path] = md5_guid(_path)

# GUIDs that live in Unity packages (URP 17 / Core RP 17), referenced by the hand-written settings assets.
PACKAGE_GUIDS = {
    "bf2edee5c58d82540a51f03df9d42094": "UniversalRenderPipelineAsset (script)",
    "de640fe3d0db1804a85f9fc8f5cadab6": "UniversalRendererData (script)",
    "2ec995e51a6e251468d2a3fd8a686257": "UniversalRenderPipelineGlobalSettings (script)",
    "41439944d30ece34e96484bdb6645b55": "PostProcessData.asset",
    "933532a4fcc9baf4fa0491de14d08ed7": "Universal Render Pipeline/Lit",
    "8d2bb70cbf9db8d4da26e15b26e74248": "Universal Render Pipeline/Simple Lit",
    "650dd9526735d5b46b79224bc6e94025": "Universal Render Pipeline/Unlit",
    "0406db5a14f94604a8c57ccfbc9f3b46": "Universal Render Pipeline/Particles/Unlit",
    "b7839dad95683814aa64166edc107ae2": "Universal Render Pipeline/Particles/Lit",
}
BUILTIN_GUIDS = {"0000000000000000e000000000000000", "0000000000000000f000000000000000"}

def guid_for(rel_path: str) -> str:
    rel = rel_path.replace("\\", "/").lower()
    return PINNED.get(rel) or md5_guid(rel)

FOLDER = """fileFormatVersion: 2
guid: {guid}
folderAsset: yes
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
SCRIPT = """fileFormatVersion: 2
guid: {guid}
MonoImporter:
  externalObjects: {{}}
  serializedVersion: 2
  defaultReferences: []
  executionOrder: {order}
  icon: {{instanceID: 0}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
ASMDEF = """fileFormatVersion: 2
guid: {guid}
AssemblyDefinitionImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
DEFAULT = """fileFormatVersion: 2
guid: {guid}
DefaultImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
NATIVE = """fileFormatVersion: 2
guid: {guid}
NativeFormatImporter:
  externalObjects: {{}}
  mainObjectFileID: {mainid}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
SHADER = """fileFormatVersion: 2
guid: {guid}
ShaderImporter:
  externalObjects: {{}}
  defaultTextures: []
  nonModifiableTextures: []
  preprocessorOverride: 0
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""
# UI Toolkit assets are imported by built-in ScriptedImporters; the meta names the importer by its fileID in the
# editor's built-in script table (StyleSheetImporter 12385, ThemeStyleSheetImporter 12388, UXML importer 13804).
# A DefaultImporter meta would leave a .tss/.uss/.uxml unimported (Resources.Load<ThemeStyleSheet> returns null).
UITK = """fileFormatVersion: 2
guid: {guid}
ScriptedImporter:
  internalIDToNameTable: []
  externalObjects: {{}}
  serializedVersion: 2
  userData: 
  assetBundleName: 
  assetBundleVariant: 
  script: {{fileID: {importer}, guid: 0000000000000000e000000000000000, type: 0}}
  disableValidation: 0
"""
UITK_IMPORTERS = {".uss": 12385, ".tss": 12388, ".uxml": 13804}
TEXT = """fileFormatVersion: 2
guid: {guid}
TextScriptImporter:
  externalObjects: {{}}
  userData: 
  assetBundleName: 
  assetBundleVariant: 
"""

# Scripts that must run before/after the default order.
EXEC_ORDER = {
    "assets/scripts/runtime/shared/gameservices.cs": -500,
    "assets/scripts/runtime/shared/bootstrapbase.cs": -400,
}

def meta_text(rel, full):
    g = guid_for(rel)
    if os.path.isdir(full):
        return FOLDER.format(guid=g)
    ext = os.path.splitext(rel)[1].lower()
    if ext == ".cs":
        return SCRIPT.format(guid=g, order=EXEC_ORDER.get(rel.lower(), 0))
    if ext == ".asmdef":
        return ASMDEF.format(guid=g)
    if ext in (".unity",):
        return DEFAULT.format(guid=g)
    if ext in (".asset", ".mat", ".physicMaterial", ".prefab", ".mixer"):
        main = 100100000 if ext == ".prefab" else 11400000
        if ext == ".mat": main = 2100000
        if ext == ".physicMaterial": main = 13400000
        return NATIVE.format(guid=g, mainid=main)
    if ext == ".shader":
        return SHADER.format(guid=g)
    if ext in UITK_IMPORTERS:
        return UITK.format(guid=g, importer=UITK_IMPORTERS[ext])
    if ext in (".json", ".txt", ".md"):
        return TEXT.format(guid=g)
    return DEFAULT.format(guid=g)

GUID_LINE = re.compile(r"^guid:\s*([0-9a-f]{32})\s*$", re.M)
GUID_REF = re.compile(r"guid:\s*([0-9a-f]{32})")

def read_text(path):
    with open(path, "r", encoding="utf-8", errors="replace") as f:
        return f.read()

def check() -> int:
    """Verifies the pinned GUIDs and every GUID reference in the scene / settings YAML. Returns the error count."""
    errors = []
    assets = os.path.join(ROOT, "Assets")
    by_guid = {}      # guid -> repository-relative asset path
    for dirpath, dirnames, filenames in os.walk(assets):
        dirnames[:] = [d for d in dirnames if not d.startswith(".")]
        names = set(dirnames) | set(filenames)
        for name in sorted(names):
            if name.startswith("."):
                continue
            full = os.path.join(dirpath, name)
            rel = os.path.relpath(full, ROOT).replace(os.sep, "/")
            if name.endswith(".meta"):
                if name[:-5] not in names:
                    errors.append(f"orphan meta (no asset beside it): {rel}")
                    continue
                m = GUID_LINE.search(read_text(full))
                if not m:
                    errors.append(f"no guid line in {rel}")
                    continue
                asset = rel[:-5]
                if m.group(1) in by_guid:
                    errors.append(f"duplicate guid {m.group(1)}: {by_guid[m.group(1)]} and {asset}")
                by_guid[m.group(1)] = asset
            elif name + ".meta" not in names:
                errors.append(f"asset without a meta (run Tools/gen-meta.py): {rel}")
    by_path = {path.lower(): guid for guid, path in by_guid.items()}

    for path, expected in sorted(PINNED.items()):
        actual = by_path.get(path)
        if actual is None:
            errors.append(f"pinned asset or its meta is missing: {path} (expected guid {expected})")
        elif actual != expected:
            errors.append(f"pinned guid changed: {path} has {actual}, expected {expected}")

    # Every guid mentioned by project settings, scenes and settings assets must resolve.
    referrers = [os.path.join(ROOT, "ProjectSettings", f) for f in sorted(os.listdir(os.path.join(ROOT, "ProjectSettings"))) if f.endswith(".asset")]
    for dirpath, dirnames, filenames in os.walk(assets):
        referrers += [os.path.join(dirpath, f) for f in sorted(filenames) if f.endswith((".unity", ".asset", ".prefab", ".mat"))]
    for full in referrers:
        rel = os.path.relpath(full, ROOT).replace(os.sep, "/")
        for guid in sorted(set(GUID_REF.findall(read_text(full)))):
            if guid in BUILTIN_GUIDS or guid in PACKAGE_GUIDS or guid in by_guid:
                continue
            errors.append(f"{rel} references guid {guid}, which is neither an asset of this project nor a known package asset")

    # EditorBuildSettings lists each scene by path and guid: the two must agree.
    ebs = read_text(os.path.join(ROOT, "ProjectSettings", "EditorBuildSettings.asset"))
    for path, guid in re.findall(r"path:\s*(\S+)\s*\n\s*guid:\s*([0-9a-f]{32})", ebs):
        if by_path.get(path.lower()) != guid:
            errors.append(f"EditorBuildSettings: {path} is listed with guid {guid} but its meta has {by_path.get(path.lower())}")

    for e in errors:
        print("ERROR: " + e)
    print(f"checked {len(by_guid)} metas, {len(PINNED)} pinned guids, {len(referrers)} referring files: {len(errors)} error(s)")
    return len(errors)

def main():
    if len(sys.argv) > 2 and sys.argv[1] == "--print":
        print(guid_for(sys.argv[2])); return
    if len(sys.argv) > 1 and sys.argv[1] == "--check":
        sys.exit(1 if check() else 0)
    assets = os.path.join(ROOT, "Assets")
    created = 0
    for dirpath, dirnames, filenames in os.walk(assets):
        dirnames[:] = [d for d in dirnames if not d.startswith(".")]
        entries = [os.path.join(dirpath, d) for d in dirnames] + [os.path.join(dirpath, f) for f in filenames]
        for full in entries:
            if full.endswith(".meta") or os.path.basename(full).startswith("."):
                continue
            rel = os.path.relpath(full, ROOT).replace(os.sep, "/")
            meta = full + ".meta"
            if not os.path.exists(meta):
                with open(meta, "w", newline="\n") as f:
                    f.write(meta_text(rel, full))
                created += 1
    print(f"created {created} .meta files")

if __name__ == "__main__":
    main()
