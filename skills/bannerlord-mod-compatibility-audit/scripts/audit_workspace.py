#!/usr/bin/env python3
"""Read-only Bannerlord inventory, conservative invalidation and atomic checkpoints.

Python standard library only. No DLL loading, log reading or game invocation.
"""
import argparse
import hashlib
import json
import os
import re
import sys
import tempfile
import xml.etree.ElementTree as ET
from pathlib import Path

SCHEMA_VERSION = 1
RULE_VERSION = "1"
EXCLUDED_DIRS = {"logs", "log", "game saves", "saves", "crashreports", "crashdumps"}
EXCLUDED_SUFFIXES = {".log", ".sav", ".dmp"}
STATUSES = {"pending", "in_progress", "complete", "blocked", "stale", "not_applicable"}


def digest(value):
    return hashlib.sha256(json.dumps(value, sort_keys=True, ensure_ascii=False,
                                     separators=(",", ":")).encode("utf-8")).hexdigest()


def path_id(path):
    return os.path.normcase(str(Path(path).resolve()))


def inside(path, root):
    return Path(path).resolve().is_relative_to(Path(root).resolve())


def read_json(path):
    return json.loads(Path(path).read_text(encoding="utf-8-sig"))


def file_record(path):
    path = Path(path)
    try:
        before = path.stat()
        sha = hashlib.sha256()
        with path.open("rb") as stream:
            for block in iter(lambda: stream.read(1024 * 1024), b""):
                sha.update(block)
        after = path.stat()
        if (before.st_size, before.st_mtime_ns) != (after.st_size, after.st_mtime_ns):
            return {"error": "file_changed_during_read"}
        return {"size": after.st_size, "sha256": sha.hexdigest()}
    except OSError as error:
        return {"error": str(error)}


def atomic_json(path, data):
    path = Path(path)
    path.parent.mkdir(parents=True, exist_ok=True)
    name = None
    try:
        with tempfile.NamedTemporaryFile(mode="w", encoding="utf-8", dir=path.parent,
                                         suffix=".tmp", delete=False) as stream:
            name = stream.name
            json.dump(data, stream, ensure_ascii=False, indent=2)
            stream.write("\n")
            stream.flush()
            os.fsync(stream.fileno())
        os.replace(name, path)
    finally:
        if name and Path(name).exists():
            Path(name).unlink()


def local_tag(element):
    return element.tag.rsplit("}", 1)[-1]


def excluded(path):
    path = Path(path)
    named_log = path.suffix.lower() == ".txt" and bool(re.search(
        r"(^|[_. -])(logs?|crash(?:dump|report)?)([_. -]|$)", path.stem, re.I))
    return named_log or path.suffix.lower() in EXCLUDED_SUFFIXES or any(
        part.casefold() in EXCLUDED_DIRS for part in path.parts)


def walk_records(root):
    """Follow module junctions, stop link cycles, retain all read errors."""
    root = Path(root)
    records, errors, visited = {}, [], set()
    def onerror(error):
        errors.append(str(error))
    for directory, dirs, files in os.walk(root, followlinks=True, onerror=onerror):
        identity = path_id(directory)
        if identity in visited:
            dirs[:] = []
            errors.append("repeated_link_target: " + str(Path(directory).relative_to(root)))
            continue
        visited.add(identity)
        dirs[:] = sorted(d for d in dirs if d.casefold() not in EXCLUDED_DIRS)
        for name in sorted(files):
            path = Path(directory) / name
            relative = path.relative_to(root)
            if excluded(relative):
                continue
            record = file_record(path)
            records[relative.as_posix()] = record
            if "error" in record:
                errors.append(relative.as_posix() + ": " + record["error"])
    return records, errors


def parse_module(folder):
    result = {"module_id": None, "name": folder.name, "declared_version": None,
              "official_claimed": False, "dependencies": [], "dll_names": [],
              "dependency_contracts": [], "descriptor_error": None}
    candidates = [p for p in folder.iterdir() if p.name.casefold() == "submodule.xml"]
    if len(candidates) != 1:
        result["descriptor_error"] = "missing_or_ambiguous_SubModule.xml"
        return result
    try:
        content = candidates[0].read_bytes()
        result["descriptor_sha256"] = hashlib.sha256(content).hexdigest()
        if b"<!DOCTYPE" in content.upper() or b"<!ENTITY" in content.upper():
            raise ValueError("DTD/entity declarations are not supported")
        root = ET.fromstring(content)
        if local_tag(root).casefold() != "module":
            raise ValueError("expected Module root")
        for child in root:
            tag = local_tag(child).casefold()
            value = child.get("value", child.get("Value", (child.text or "").strip()))
            if tag == "id":
                result["module_id"] = value or None
            elif tag == "name":
                result["name"] = value or folder.name
            elif tag == "version":
                result["declared_version"] = value
            elif tag == "official":
                result["official_claimed"] = value.casefold() == "true"
        for element in root.iter():
            tag = local_tag(element).casefold()
            attrs = {k.casefold(): v for k, v in element.attrib.items()}
            if tag in {"dependedmodule", "dependedmodulemetadata"}:
                dep = attrs.get("id", attrs.get("moduleid"))
                if dep:
                    result["dependencies"].append(dep)
            if "depend" in tag:
                result["dependency_contracts"].append(ET.tostring(element, encoding="unicode"))
            if tag == "dllname":
                result["dll_names"].append(attrs.get("value", (element.text or "").strip()))
        if not result["module_id"]:
            result["descriptor_error"] = "missing_ModuleId"
    except (OSError, ET.ParseError, ValueError) as error:
        result["descriptor_error"] = str(error)
    return result


def scan(game_root, output=None, configs=()):
    game = Path(game_root).resolve()
    modules_dir = game / "Modules"
    if not modules_dir.is_dir():
        raise ValueError("game root must contain Modules")
    env = digest(path_id(game))[:16]
    snapshot = {"schema_version": SCHEMA_VERSION, "rule_version": RULE_VERSION,
                "environment_id": env, "game_root": str(game), "modules": [],
                "external_configs": {}, "errors": [], "excluded_inputs":
                {"directory_names": sorted(EXCLUDED_DIRS), "suffixes": sorted(EXCLUDED_SUFFIXES)}}
    entries = sorted(modules_dir.iterdir(), key=lambda p: p.name.casefold())
    directories = [p for p in entries if p.is_dir()]
    if output:
        target = Path(output).resolve()
        if target.name == "snapshot.baseline.json":
            raise ValueError("scan cannot write the committed baseline; use snapshot.current.json")
        protected = [game, modules_dir] + [p.resolve() for p in directories]
        if any(inside(target, root) for root in protected):
            raise ValueError("report output must be outside game and module targets")
        if any(target == Path(c).resolve() for c in configs):
            raise ValueError("output must not overwrite an input config")
    for entry in entries:
        if not entry.is_dir():
            if not excluded(entry.relative_to(modules_dir)):
                snapshot["errors"].append("unstructured_Modules_entry: " + entry.name)
            continue
        try:
            metadata = parse_module(entry)
            records, errors = walk_records(entry)
            for name, record in records.items():
                if name.casefold() == "submodule.xml" and metadata.get("descriptor_sha256") and record.get("sha256") != metadata["descriptor_sha256"]:
                    errors.append("SubModule.xml changed between parsing and hashing")
        except OSError as error:
            metadata = {"module_id": None, "name": entry.name, "declared_version": None,
                        "official_claimed": False, "dependencies": [], "dll_names": [],
                        "dependency_contracts": [], "descriptor_error": str(error)}
            records, errors = {}, [str(error)]
        key = digest([env, entry.name])[:16]
        module = dict(metadata, module_key=key, directory=entry.name,
                      path=str(entry.resolve()), files=records, errors=errors,
                      content_fingerprint=digest(records), analysis_status="unreviewed")
        snapshot["modules"].append(module)
        if errors or metadata["descriptor_error"]:
            snapshot["errors"].append("module_input_gap: " + entry.name)
    by_id = {}
    for module in snapshot["modules"]:
        if module["module_id"]:
            by_id.setdefault(module["module_id"].casefold(), []).append(module["module_key"])
    snapshot["duplicate_module_ids"] = {k: v for k, v in by_id.items() if len(v) > 1}
    snapshot["missing_declared_dependencies"] = [
        {"module_key": m["module_key"], "dependency": dep,
         "note": "inspect original declaration for optionality/order/version"}
        for m in snapshot["modules"] for dep in m["dependencies"] if dep.casefold() not in by_id]
    core = {}
    if (game / "bin").exists():
        core, errors = walk_records(game / "bin")
        snapshot["errors"].extend("game_bin: " + e for e in errors)
    else:
        snapshot["errors"].append("game_bin_missing: version/baseline not identified")
    snapshot["game_files"] = core
    snapshot["game_fingerprint"] = digest([core, {
        m["module_key"]: m["content_fingerprint"] for m in snapshot["modules"] if m["official_claimed"]}])
    for config in configs:
        path = Path(config).resolve()
        if excluded(path):
            raise ValueError("logs/save files cannot be configuration inputs")
        record = file_record(path)
        snapshot["external_configs"][path_id(path)] = record
        if "error" in record:
            snapshot["errors"].append("external_config: " + str(path))
    snapshot["inventory_complete"] = not snapshot["errors"]
    from inspect_assembly import tool_info
    snapshot["analysis_tools"] = {"python": sys.version.split()[0], "ilspycmd": tool_info()}
    snapshot["snapshot_id"] = digest(snapshot)
    if output:
        atomic_json(output, snapshot)
    return snapshot


def discover(previous=None, hints=()):
    candidates = []
    def add(path, source):
        path = Path(path)
        if (path / "Modules").is_dir():
            identity = path_id(path)
            if not any(c["identity"] == identity for c in candidates):
                candidates.append({"game_root": str(path.resolve()), "source": source, "identity": identity})
    if previous:
        saved = read_json(previous)
        add(saved["game_root"], "saved_environment")
        if candidates:
            return {"candidates": candidates, "note": "validated saved path; no repeated broad scan"}
    for hint in hints:
        add(hint, "user_hint")
    bases = [Path(os.environ.get("PROGRAMFILES(X86)", "C:/Program Files (x86)")) / "Steam",
             Path(os.environ.get("PROGRAMFILES", "C:/Program Files")) / "Steam"]
    if os.name == "nt":
        import winreg
        for hive, key, value in [(winreg.HKEY_CURRENT_USER, r"Software\Valve\Steam", "SteamPath"),
                                 (winreg.HKEY_LOCAL_MACHINE, r"SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath")]:
            try:
                with winreg.OpenKey(hive, key) as handle:
                    bases.append(Path(winreg.QueryValueEx(handle, value)[0]))
            except OSError:
                pass
        for key in [r"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall",
                    r"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"]:
            try:
                with winreg.OpenKey(winreg.HKEY_LOCAL_MACHINE, key) as parent:
                    for index in range(winreg.QueryInfoKey(parent)[0]):
                        try:
                            with winreg.OpenKey(parent, winreg.EnumKey(parent, index)) as child:
                                name = winreg.QueryValueEx(child, "DisplayName")[0]
                                if "bannerlord" in str(name).casefold():
                                    add(winreg.QueryValueEx(child, "InstallLocation")[0], "uninstall_registry")
                        except OSError:
                            pass
            except OSError:
                pass
    for base in list(bases):
        vdf = base / "steamapps/libraryfolders.vdf"
        if vdf.is_file():
            text = vdf.read_text(encoding="utf-8-sig", errors="replace")
            bases.extend(Path(p.replace("\\\\", "\\")) for p in re.findall(r'"path"\s*"([^"]+)"', text))
    for base in bases:
        manifest = base / "steamapps/appmanifest_261550.acf"
        if manifest.is_file():
            text = manifest.read_text(encoding="utf-8-sig", errors="replace")
            match = re.search(r'"installdir"\s*"([^"]+)"', text)
            if match:
                add(base / "steamapps/common" / match.group(1), "Steam_manifest")
        add(base / "steamapps/common/Mount & Blade II Bannerlord", "Steam_common")
    epic = Path(os.environ.get("PROGRAMDATA", "C:/ProgramData")) / "Epic/EpicGamesLauncher/Data/Manifests"
    if epic.is_dir():
        for file in epic.glob("*.item"):
            try:
                item = read_json(file)
                if "bannerlord" in str(item.get("DisplayName", "")).casefold():
                    add(item.get("InstallLocation", ""), "Epic_manifest")
            except (OSError, ValueError):
                pass
    for base in [Path("C:/GOG Games"), Path(os.environ.get("PROGRAMFILES", "C:/Program Files")) / "Epic Games"]:
        if base.is_dir():
            for directory in base.iterdir():
                if directory.is_dir() and "bannerlord" in directory.name.casefold():
                    add(directory, "bounded_common_directory")
    return {"candidates": candidates, "note": "verify one environment; zero candidates requires game path; no full-disk search"}


def module_map(snapshot):
    return {m["module_key"]: m for m in snapshot["modules"]}


def plan(before, after, state=None):
    if before["environment_id"] != after["environment_id"] or path_id(before["game_root"]) != path_id(after["game_root"]):
        raise ValueError("cannot compare different game installations")
    old, new = module_map(before), module_map(after)
    added, removed = set(new) - set(old), set(old) - set(new)
    changed = {k for k in old.keys() & new.keys() if old[k]["content_fingerprint"] != new[k]["content_fingerprint"]}
    dirty = added | removed | changed
    reasons = []
    if added or removed:
        reasons.append("module_set_changed: recheck all combination conclusions")
    if before["game_fingerprint"] != after["game_fingerprint"]:
        reasons.append("game_baseline_changed")
    if before.get("external_configs") != after.get("external_configs"):
        reasons.append("external_config_changed")
    if before.get("rule_version") != after.get("rule_version"):
        reasons.append("analysis_rules_changed")
    if before.get("analysis_tools") != after.get("analysis_tools"):
        reasons.append("analysis_tools_changed")
    if before.get("schema_version") != SCHEMA_VERSION or after.get("schema_version") != SCHEMA_VERSION:
        reasons.append("unsupported_snapshot_schema")
    if not before.get("inventory_complete") or not after.get("inventory_complete"):
        reasons.append("incomplete_input_inventory")
    state_valid = bool(state and state.get("schema_version") == SCHEMA_VERSION and
                       state.get("rule_version") == after.get("rule_version") and
                       state.get("snapshot_id") == before["snapshot_id"])
    if state is None:
        reasons.append("missing_semantic_review_state")
    if dirty and not (state_valid and state.get("relations_complete") is True):
        reasons.append("missing_or_incomplete_relation_index")
    if state and not state_valid:
        reasons.append("state_baseline_or_schema_mismatch")
    if state_valid and (changed | removed) - set(state.get("scope", [])):
        reasons.append("changed_object_outside_prior_scope")
    graph = {k: set() for k in old.keys() | new.keys()}
    for modules in [old, new]:
        index = {}
        for key, mod in modules.items():
            if mod["module_id"]:
                index.setdefault(mod["module_id"].casefold(), []).append(key)
        for key, mod in modules.items():
            for dep in mod["dependencies"]:
                for other in index.get(dep.casefold(), []):
                    graph[key].add(other)
                    graph[other].add(key)
    if state_valid:
        for relation in state.get("relations", []):
            members = set(relation["participants"])
            if not members <= set(graph):
                reasons.append("relation_unknown_participant")
                continue
            for key in members:
                graph[key].update(members - {key})
    if reasons:
        dirty |= set(new) | set(old)
    queue = list(dirty)
    while queue:
        key = queue.pop()
        for other in graph.get(key, set()) - dirty:
            dirty.add(other)
            queue.append(other)
    stale = []
    if state_valid:
        state_root = state.get("_state_root")
        for name, unit in state.get("units", {}).items():
            report_bad = False
            if unit.get("status") == "complete" and state_root:
                report = Path(state_root) / unit.get("report", "")
                report_bad = (not inside(report, state_root) or
                              file_record(report).get("sha256") != unit.get("report_sha256"))
            if reasons or set(unit.get("inputs", {})) & dirty or report_bad or (
                    unit.get("kind") == "overall" and dirty):
                stale.append(name)
    return {"added": sorted(added), "changed": sorted(changed), "removed": sorted(removed),
            "review_keys": sorted(dirty & new.keys()), "stale_units": sorted(stale),
            "unfinished_units": sorted(name for name, unit in (state.get("units", {}) if state_valid else {}).items()
                                        if unit.get("status") in {"pending", "in_progress", "blocked", "stale"}),
            "comparison_pool": sorted(new), "broad_recheck_reasons": sorted(set(reasons)),
            "note": "pool includes every installed module; verify official identity; inventory is not semantic review"}


def checkpoint(draft, snapshot, destination):
    target = Path(destination).resolve()
    if inside(target, snapshot["game_root"]) or any(inside(target, m["path"]) for m in snapshot["modules"]):
        raise ValueError("state must be outside game and module targets")
    if draft.get("schema_version") != SCHEMA_VERSION or draft.get("rule_version") != RULE_VERSION:
        raise ValueError("unsupported state schema/rules")
    if draft.get("snapshot_id") != snapshot["snapshot_id"]:
        raise ValueError("state snapshot mismatch")
    modules = module_map(snapshot)
    if not isinstance(draft.get("scope"), list) or not set(draft["scope"]) <= modules.keys():
        raise ValueError("scope contains unknown module keys")
    if not isinstance(draft.get("units"), dict) or not isinstance(draft.get("relations"), list):
        raise ValueError("units/relations required")
    if not isinstance(draft.get("relations_complete"), bool):
        raise ValueError("relations_complete must be boolean")
    for relation in draft["relations"]:
        if not relation.get("id") or len(relation.get("participants", [])) < 2 or not set(relation["participants"]) <= modules.keys():
            raise ValueError("relation has unknown participants")
        if not set(relation.get("units", [])) <= draft["units"].keys():
            raise ValueError("relation refers to missing review unit")
    for name, unit in draft["units"].items():
        if unit.get("kind") not in {"mod", "group", "cross", "overall"}:
            raise ValueError("invalid unit kind: " + name)
        if unit.get("status") not in STATUSES:
            raise ValueError("invalid unit status: " + name)
        if unit["status"] == "not_applicable" and not unit.get("reason"):
            raise ValueError("not_applicable requires reason: " + name)
        if unit["status"] != "complete":
            continue
        if unit.get("snapshot_id") != snapshot["snapshot_id"]:
            raise ValueError("completed unit snapshot mismatch: " + name)
        inputs = unit.get("inputs")
        if not isinstance(inputs, dict) or any(k not in modules or modules[k]["content_fingerprint"] != v for k, v in inputs.items()):
            raise ValueError("completed unit input mismatch: " + name)
        if not inputs or (unit["kind"] == "mod" and (len(inputs) != 1 or not set(inputs) <= set(draft["scope"]))):
            raise ValueError("completed unit requires appropriate input scope: " + name)
        report = target.parent / unit.get("report", "")
        if not inside(report, target.parent) or not report.is_file():
            raise ValueError("completed report missing/outside output: " + name)
        if file_record(report).get("sha256") != unit.get("report_sha256"):
            raise ValueError("completed report fingerprint mismatch: " + name)
    atomic_json(target, draft)


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    subs = parser.add_subparsers(dest="command", required=True)
    p = subs.add_parser("discover")
    p.add_argument("--previous")
    p.add_argument("--hint", action="append", default=[])
    p = subs.add_parser("scan")
    p.add_argument("--game-root", required=True)
    p.add_argument("--output", required=True)
    p.add_argument("--config-file", action="append", default=[])
    p = subs.add_parser("plan")
    p.add_argument("--before", required=True)
    p.add_argument("--after", required=True)
    p.add_argument("--state")
    p = subs.add_parser("checkpoint")
    p.add_argument("--draft", required=True)
    p.add_argument("--snapshot", required=True)
    p.add_argument("--state", required=True)
    args = parser.parse_args()
    try:
        if args.command == "discover":
            result = discover(args.previous, args.hint)
        elif args.command == "scan":
            snapshot = scan(args.game_root, args.output, args.config_file)
            result = {"snapshot": str(Path(args.output).resolve()), "snapshot_id": snapshot["snapshot_id"],
                      "modules": len(snapshot["modules"]), "inventory_complete": snapshot["inventory_complete"],
                      "errors": snapshot["errors"]}
        elif args.command == "plan":
            state = read_json(args.state) if args.state else None
            if state is not None:
                state["_state_root"] = str(Path(args.state).resolve().parent)
            result = plan(read_json(args.before), read_json(args.after), state)
        else:
            checkpoint(read_json(args.draft), read_json(args.snapshot), args.state)
            result = {"state": str(Path(args.state).resolve()), "saved": True}
        print(json.dumps(result, ensure_ascii=False, indent=2))
    except (OSError, ValueError, KeyError, TypeError) as error:
        print(json.dumps({"error": str(error)}, ensure_ascii=False), file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
