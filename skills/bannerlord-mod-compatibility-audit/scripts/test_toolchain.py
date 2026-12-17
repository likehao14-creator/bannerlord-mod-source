#!/usr/bin/env python3
"""Compile isolated fixture libraries, statically decompile them, never run them."""
import argparse
import json
import shutil
import subprocess
import tempfile
from pathlib import Path

import audit_workspace as audit
import inspect_assembly as inspector


def version_key(path):
    return tuple(int(part) for part in path.name.split(".") if part.isdigit())


def build_fixture(root):
    dotnet = shutil.which("dotnet")
    if not dotnet or not inspector.tool_info()["available"]:
        raise RuntimeError("dotnet SDK and ilspycmd required for this optional isolated check")
    home = Path(dotnet).resolve().parent
    sdks = [p for p in (home / "sdk").glob("*") if (p / "Roslyn/bincore/csc.dll").is_file()]
    packs = [p for p in (home / "packs/Microsoft.NETCore.App.Ref").glob("*") if (p / "ref").is_dir()]
    if not sdks or not packs:
        raise RuntimeError("SDK compiler/reference pack unavailable")
    compiler = max(sdks, key=version_key) / "Roslyn/bincore/csc.dll"
    reference_dir = next((max(packs, key=version_key) / "ref").iterdir())
    framework_refs = sorted(reference_dir.glob("*.dll"))
    source_dir = root / "source"
    source_dir.mkdir(parents=True)
    game = root / "Game"
    (game / "bin").mkdir(parents=True)
    (game / "Modules").mkdir()
    def compile_library(name, source, output, extra_refs=()):
        code = source_dir / (name + ".cs")
        code.write_text(source, encoding="utf-8")
        response = source_dir / (name + ".rsp")
        args = ["/nologo", "/target:library", "/nostdlib+", '/out:"' + str(output) + '"']
        args += ['/reference:"' + str(p) + '"' for p in [*framework_refs, *extra_refs]]
        args.append('"' + str(code) + '"')
        response.write_text("\n".join(args), encoding="utf-8")
        run = subprocess.run([dotnet, str(compiler), "@" + str(response)], capture_output=True,
                             text=True, timeout=60, encoding="utf-8", errors="replace")
        if run.returncode:
            raise RuntimeError(run.stdout + run.stderr)
    core = game / "bin/GameCore.dll"
    compile_library("GameCore", '''using System;
namespace GameCore {
 public static class Market { public static int Quote(int baseValue) => baseValue; }
 public static class Wallet { public static int Balance = 500; }
 public class Harmony { public Harmony(string id) {} public void PatchAll() {} }
 [AttributeUsage(AttributeTargets.Class)] public class HarmonyPatch : Attribute {
  public HarmonyPatch(Type type, string method) {} }
}''', core)
    sources = {
        "MarketScale": '''using GameCore;
public class EntryPoint { public void Initialize() => new Harmony("market.scale").PatchAll(); }
[HarmonyPatch(typeof(Market), "Quote")] public static class ScalePatch {
 public static void Postfix(ref int __result) { __result *= 2; }
}''',
        "FixedQuote": '''using GameCore;
public class EntryPoint { public void Initialize() => new Harmony("market.fixed").PatchAll(); }
[HarmonyPatch(typeof(Market), "Quote")] public static class FixedPatch {
 public static bool Prefix(ref int __result) { __result = 100; return false; }
}''',
        "Ledger": '''using GameCore;
public class EntryPoint { public void Initialize() {} }
public static class Buyer { public static bool Buy(int baseValue) {
 int quote = Market.Quote(baseValue);
 if (Wallet.Balance < quote) return false;
 Wallet.Balance -= quote; return true;
} }'''
    }
    for name, source in sources.items():
        module = game / "Modules" / name
        (module / "bin/Win64_Shipping_Client").mkdir(parents=True)
        (module / "SubModule.xml").write_text(
            '<Module><Id value="' + name + '"/><Name value="' + name +
            '"/><Version value="v1.0.0"/><SubModules><SubModule><DLLName value="' + name +
            '.dll"/><SubModuleClassType value="EntryPoint"/></SubModule></SubModules></Module>', encoding="utf-8")
        compile_library(name, source, module / "bin/Win64_Shipping_Client" / (name + ".dll"), [core])
    audit.scan(game, root / "reports/snapshot.current.json")
    for name in sources:
        dll = game / "Modules" / name / "bin/Win64_Shipping_Client" / (name + ".dll")
        output = root / "reports/cache" / name
        result = inspector.decompile(game, dll, output, [game / "bin"])
        if result["status"] != "complete":
            raise RuntimeError(json.dumps(result, ensure_ascii=False))
        if not inspector.decompile(game, dll, output, [game / "bin"])["reused"]:
            raise AssertionError("matching cache was not reused")
        if "EntryPoint" not in (output / "assembly.cs").read_text(encoding="utf-8"):
            raise AssertionError("entry type missing from decompiled source")
        il = (output / "assembly.il").read_text(encoding="utf-8")
        if "[GameCore]GameCore." not in il:
            raise AssertionError("assembly reference not found in IL")
    # Alter one output and verify stale cached evidence is refused.
    output = root / "reports/cache/MarketScale"
    saved = (output / "assembly.cs").read_bytes()
    (output / "assembly.cs").write_bytes(saved + b"\n// altered")
    try:
        inspector.decompile(game, game / "Modules/MarketScale/bin/Win64_Shipping_Client/MarketScale.dll", output, [game / "bin"])
    except ValueError:
        pass
    else:
        raise AssertionError("altered cached evidence was accepted")
    (output / "assembly.cs").write_bytes(saved)
    return game


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--keep-fixture", action="store_true", help="retain temp fixture for independent static forward-testing")
    args = parser.parse_args()
    if args.keep_fixture:
        root = Path(tempfile.mkdtemp(prefix="bannerlord-skill-toolchain-"))
        game = build_fixture(root)
        print(json.dumps({"passed": True, "fixture": str(root), "game": str(game)}, ensure_ascii=False))
    else:
        with tempfile.TemporaryDirectory(prefix="bannerlord-skill-toolchain-") as directory:
            build_fixture(Path(directory))
            print(json.dumps({"passed": True, "fixture": "isolated temporary directory cleaned"}))


if __name__ == "__main__":
    main()
