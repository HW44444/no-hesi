#!/usr/bin/env python3
"""Generates Unity .meta files with deterministic GUIDs for every asset under Assets/.

Unity would create .meta files itself on first import, but scene and settings YAML
reference scripts and assets by GUID, so those GUIDs must be stable and known ahead
of time. GUID = md5 of the repository-relative path (lower-case, forward slashes).

Usage:  python3 Tools/gen-meta.py            # create missing metas
        python3 Tools/gen-meta.py --print Assets/Scripts/Runtime/Foo.cs   # show the guid
"""
import hashlib, os, sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))

def guid_for(rel_path: str) -> str:
    rel = rel_path.replace("\\", "/").lower()
    return hashlib.md5(rel.encode("utf-8")).hexdigest()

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
    if ext in (".uss", ".uxml", ".tss"):
        return DEFAULT.format(guid=g)
    if ext in (".json", ".txt", ".md"):
        return TEXT.format(guid=g)
    return DEFAULT.format(guid=g)

def main():
    if len(sys.argv) > 2 and sys.argv[1] == "--print":
        print(guid_for(sys.argv[2])); return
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
