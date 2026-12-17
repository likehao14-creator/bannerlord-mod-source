#!/usr/bin/env python3
"""Use ILSpy as a static reader, never execute target assemblies."""
import argparse
import json
import shutil
import subprocess
import sys
from pathlib import Path

from audit_workspace import atomic_json, file_record, inside


def tool_info(tool=None):
    exe = shutil.which(tool or "ilspycmd")
    if not exe:
        return {"available": False, "tool": "ilspycmd", "reason": "not_found; no automatic installation"}
    try:
        run = subprocess.run([exe, "--version"], capture_output=True, text=True, timeout=30,
                             encoding="utf-8", errors="replace")
        return {"available": run.returncode == 0, "path": exe, "identity": file_record(exe),
                "version": run.stdout.strip(), "error": run.stderr.strip()}
    except (OSError, subprocess.TimeoutExpired) as error:
        return {"available": False, "path": exe, "reason": str(error)}


def decompile(game_root, assembly, output, references=(), tool=None):
    game, source, target = Path(game_root).resolve(), Path(assembly).resolve(), Path(output).resolve()
    if not (game / "Modules").is_dir():
        raise ValueError("game root must contain Modules")
    if not source.is_file():
        raise ValueError("assembly missing")
    protected = [game, (game / "Modules").resolve(), source.parent]
    protected += [p.resolve() for p in (game / "Modules").iterdir() if p.is_dir()]
    protected += [Path(p).resolve() for p in references]
    if any(inside(target, p) for p in protected):
        raise ValueError("decompile output must be outside game/module/input/reference directories")
    refs = [Path(p).resolve() for p in references]
    if any(not p.is_dir() for p in refs):
        raise ValueError("reference directory missing")
    info = tool_info(tool)
    if not info["available"]:
        raise ValueError("static tool unavailable: " + json.dumps(info))
    signature = {"input": file_record(source), "tool": info,
                 "reference_files": {str(p): {f.name: file_record(f) for f in sorted(p.glob("*.dll"))} for p in refs}}
    if "error" in signature["input"] or any("error" in v for files in signature["reference_files"].values() for v in files.values()):
        raise ValueError("input/reference fingerprint failed")
    manifest_path = target / "manifest.json"
    if target.exists() and any(target.iterdir()):
        if manifest_path.is_file():
            old = json.loads(manifest_path.read_text(encoding="utf-8"))
            if old.get("signature") == signature and old.get("status") == "complete" and all(
                    file_record(target / f) == record for f, record in old.get("outputs", {}).items()) and set(old.get("outputs", {})) == {"assembly.cs", "assembly.il"}:
                return dict(old, reused=True)
        raise ValueError("output contains stale/partial files; select a fresh cache directory")
    target.mkdir(parents=True, exist_ok=True)
    manifest = {"signature": signature, "status": "in_progress", "commands": [], "outputs": {}, "errors": []}
    atomic_json(manifest_path, manifest)
    for filename, flags in [("assembly.cs", []), ("assembly.il", ["--ilcode"])]:
        cmd = [info["path"], "--disable-updatecheck", *flags]
        for ref in refs:
            cmd += ["--referencepath", str(ref)]
        cmd.append(str(source))
        manifest["commands"].append(cmd)
        try:
            with (target / filename).open("w", encoding="utf-8") as stream:
                run = subprocess.run(cmd, stdout=stream, stderr=subprocess.PIPE, timeout=180,
                                     text=True, encoding="utf-8", errors="replace")
            if run.returncode != 0:
                manifest["errors"].append({"output": filename, "returncode": run.returncode, "detail": run.stderr[-8000:]})
            elif run.stderr.strip():
                manifest["errors"].append({"output": filename, "warning": run.stderr[-8000:]})
            manifest["outputs"][filename] = file_record(target / filename)
        except (OSError, subprocess.TimeoutExpired) as error:
            manifest["errors"].append({"output": filename, "error": str(error)})
        atomic_json(manifest_path, manifest)
    if file_record(source) != signature["input"] or any(
            file_record(Path(directory) / filename) != record
            for directory, files in signature["reference_files"].items() for filename, record in files.items()):
        manifest["errors"].append({"error": "input/reference changed during decompilation"})
    manifest["status"] = "complete" if not manifest["errors"] and all(
        v.get("size", 0) > 0 and "error" not in v for v in manifest["outputs"].values()) and len(manifest["outputs"]) == 2 else "partial"
    atomic_json(manifest_path, manifest)
    return manifest


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    subs = parser.add_subparsers(dest="command", required=True)
    p = subs.add_parser("tools")
    p.add_argument("--tool")
    p = subs.add_parser("decompile")
    p.add_argument("--game-root", required=True)
    p.add_argument("--assembly", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--reference", action="append", default=[])
    p.add_argument("--tool")
    args = parser.parse_args()
    try:
        if args.command == "tools":
            result = tool_info(args.tool)
            code = 0 if result["available"] else 2
        else:
            result = decompile(args.game_root, args.assembly, args.output, args.reference, args.tool)
            code = 0 if result["status"] == "complete" else 2
        print(json.dumps(result, ensure_ascii=False, indent=2))
        return code
    except (OSError, ValueError) as error:
        print(json.dumps({"error": str(error)}, ensure_ascii=False), file=sys.stderr)
        return 1


if __name__ == "__main__":
    raise SystemExit(main())
