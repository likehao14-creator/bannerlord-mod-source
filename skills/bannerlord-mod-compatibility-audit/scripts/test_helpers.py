#!/usr/bin/env python3
"""Isolated behavioral checks; never inspect a real installation."""
import copy
import importlib.util
import json
import os
import shutil
import subprocess
import tempfile
import unittest
from pathlib import Path
from unittest.mock import patch

import audit_workspace as audit
import inspect_assembly as inspector


def make_module(game, folder, module_id, dependencies=(), official=False, body="data"):
    target = game / "Modules" / folder
    target.mkdir(parents=True, exist_ok=True)
    deps = "".join('<DependedModule Id="' + name + '" />' for name in dependencies)
    (target / "SubModule.xml").write_text(
        '<Module><Name value="' + folder + '"/><Id value="' + module_id +
        '"/><Version value="v1.0.0"/><Official value="' + str(official).lower() +
        '"/><DependedModules>' + deps + '</DependedModules></Module>', encoding="utf-8")
    (target / "data.xml").write_text(body, encoding="utf-8")
    return target


class InventoryTests(unittest.TestCase):
    def setUp(self):
        self.temp = tempfile.TemporaryDirectory(prefix="bannerlord-skill-test-")
        self.base = Path(self.temp.name)
        self.game = self.base / "游戏"
        (self.game / "Modules").mkdir(parents=True)
        (self.game / "bin").mkdir()
        (self.game / "bin" / "game.dll").write_bytes(b"mock game baseline, not executable")
        self.output = self.base / "reports"
        self.output.mkdir()
        # Inventory tests don't repeatedly probe a real external tool.
        self.probe = patch.object(inspector, "tool_info", return_value={"available": False, "reason": "fixture"})
        self.probe.start()

    def tearDown(self):
        self.probe.stop()
        self.temp.cleanup()

    def snapshot(self, configs=()):
        return audit.scan(self.game, configs=configs)

    def state(self, snapshot):
        return {"schema_version": 1, "rule_version": "1", "snapshot_id": snapshot["snapshot_id"],
                "mode": "global", "scope": list(audit.module_map(snapshot)), "relations_complete": True,
                "relations": [], "units": {}, "findings": {}}

    def test_all_installed_without_launcher(self):
        make_module(self.game, "DisabledMod", "DisabledMod")
        make_module(self.game, "Framework", "Framework")
        result = self.snapshot()
        self.assertEqual({m["module_id"] for m in result["modules"]}, {"DisabledMod", "Framework"})
        self.assertTrue(all(m["analysis_status"] == "unreviewed" for m in result["modules"]))
        self.assertEqual(self.snapshot()["snapshot_id"], result["snapshot_id"])

    def test_malformed_missing_and_duplicate_keep_separate(self):
        make_module(self.game, "A", "Duplicate")
        make_module(self.game, "B", "Duplicate")
        bad = make_module(self.game, "Broken", "Broken")
        (bad / "SubModule.xml").write_text("<not-xml", encoding="utf-8")
        (self.game / "Modules" / "NoDescriptor").mkdir()
        result = self.snapshot()
        self.assertEqual(len(result["modules"]), 4)
        self.assertEqual(len(result["duplicate_module_ids"]["duplicate"]), 2)
        self.assertFalse(result["inventory_complete"])
        self.assertEqual(len({m["module_key"] for m in result["modules"]}), 4)

    def test_official_claim_never_removes_object(self):
        make_module(self.game, "Pretender", "Pretender", official=True)
        result = self.snapshot()
        self.assertEqual(len(result["modules"]), 1)
        self.assertTrue(result["modules"][0]["official_claimed"])

    def test_logs_and_saves_are_not_read(self):
        mod = make_module(self.game, "A", "A")
        (mod / "rgl_log_1.txt").write_text("private runtime content")
        (mod / "player.sav").write_bytes(b"save")
        (mod / "Logs").mkdir()
        (mod / "Logs" / "unknown.txt").write_text("private")
        original = audit.file_record
        def guarded(path):
            if Path(path).name in {"rgl_log_1.txt", "player.sav", "unknown.txt"}:
                raise AssertionError("excluded input was read")
            return original(path)
        with patch.object(audit, "file_record", side_effect=guarded):
            result = self.snapshot()
        self.assertEqual(set(result["modules"][0]["files"]), {"SubModule.xml", "data.xml"})
        with self.assertRaises(ValueError):
            self.snapshot([mod / "player.sav"])

    def test_output_cannot_modify_game_or_baseline(self):
        make_module(self.game, "A", "A")
        with self.assertRaises(ValueError):
            audit.scan(self.game, self.game / "inventory.json")
        with self.assertRaises(ValueError):
            audit.scan(self.game, self.output / "snapshot.baseline.json")

    def test_game_environments_do_not_mix(self):
        make_module(self.game, "A", "A")
        other = self.base / "another-game"
        (other / "Modules").mkdir(parents=True)
        (other / "bin").mkdir()
        (other / "bin/game.dll").write_bytes(b"other")
        make_module(other, "A", "A")
        one, two = self.snapshot(), audit.scan(other)
        self.assertNotEqual(one["modules"][0]["module_key"], two["modules"][0]["module_key"])
        with self.assertRaises(ValueError):
            audit.plan(one, two)

    def test_same_version_content_change_and_dependency_propagation(self):
        a = make_module(self.game, "A", "A")
        make_module(self.game, "B", "B", ["A"])
        make_module(self.game, "C", "C", ["B"])
        make_module(self.game, "Unrelated", "U")
        before = self.snapshot()
        (a / "data.xml").write_text("updated", encoding="utf-8")
        result = audit.plan(before, self.snapshot(), self.state(before))
        expected = {m["module_key"] for m in before["modules"] if m["module_id"] != "U"}
        self.assertEqual(set(result["review_keys"]), expected)
        self.assertEqual(len(result["changed"]), 1)
        self.assertEqual(len(result["comparison_pool"]), 4)

    def test_new_mod_compares_all_even_without_dependencies(self):
        make_module(self.game, "A", "A")
        make_module(self.game, "B", "B")
        before = self.snapshot()
        make_module(self.game, "New", "New")
        result = audit.plan(before, self.snapshot(), self.state(before))
        self.assertEqual(len(result["comparison_pool"]), 3)
        self.assertEqual(len(result["review_keys"]), 3)
        self.assertEqual(len(result["added"]), 1)

    def test_config_game_and_tool_change_invalidate(self):
        make_module(self.game, "A", "A")
        config = self.base / "settings.json"
        config.write_text('{"enabled":true}')
        before = self.snapshot([config])
        config.write_text('{"enabled":false}')
        result = audit.plan(before, self.snapshot([config]), self.state(before))
        self.assertIn("external_config_changed", result["broad_recheck_reasons"])
        (self.game / "bin/game.dll").write_bytes(b"new baseline")
        after = self.snapshot([config])
        after["analysis_tools"] = {"changed": True}
        result = audit.plan(before, after, self.state(before))
        self.assertIn("game_baseline_changed", result["broad_recheck_reasons"])
        self.assertIn("analysis_tools_changed", result["broad_recheck_reasons"])

    def test_removed_member_invalidates_three_way_relation(self):
        folders = [make_module(self.game, name, name) for name in ["A", "B", "C"]]
        before = self.snapshot()
        state = self.state(before)
        keys = list(audit.module_map(before))
        state["relations"] = [{"id": "R1", "participants": keys, "units": ["three-way"]}]
        state["units"] = {"three-way": {"kind": "cross", "inputs": {k: audit.module_map(before)[k]["content_fingerprint"] for k in keys}}}
        shutil.rmtree(folders[0])  # Only our verified TemporaryDirectory fixture.
        result = audit.plan(before, self.snapshot(), state)
        self.assertEqual(len(result["removed"]), 1)
        self.assertEqual(len(result["review_keys"]), 2)
        self.assertIn("three-way", result["stale_units"])

    def test_missing_relationships_and_scope_expand(self):
        a = make_module(self.game, "A", "A")
        make_module(self.game, "B", "B")
        before = self.snapshot()
        (a / "data.xml").write_text("change")
        after = self.snapshot()
        result = audit.plan(before, after)
        self.assertEqual(len(result["review_keys"]), 2)
        state = self.state(before)
        state["scope"] = []
        self.assertIn("changed_object_outside_prior_scope", audit.plan(before, after, state)["broad_recheck_reasons"])

    def test_unchanged_inventory_without_semantic_state_is_not_a_completed_review(self):
        make_module(self.game, "A", "A")
        snapshot = self.snapshot()
        result = audit.plan(snapshot, snapshot)
        self.assertEqual(len(result["review_keys"]), 1)
        self.assertIn("missing_semantic_review_state", result["broad_recheck_reasons"])
        state = self.state(snapshot)
        state["units"] = {"M": {"kind": "mod", "status": "in_progress"}}
        self.assertEqual(audit.plan(snapshot, snapshot, state)["unfinished_units"], ["M"])

    def complete_state(self, snapshot):
        state = self.state(snapshot)
        key, module = next(iter(audit.module_map(snapshot).items()))
        report = self.output / "mod.md"
        report.write_text("Static fixture review", encoding="utf-8")
        state["units"] = {"mod:" + key: {"kind": "mod", "status": "complete", "snapshot_id": snapshot["snapshot_id"],
                         "inputs": {key: module["content_fingerprint"]}, "report": "mod.md",
                         "report_sha256": audit.file_record(report)["sha256"]}}
        return state

    def test_checkpoint_rejects_missing_or_stale_evidence_without_overwriting(self):
        make_module(self.game, "A", "A")
        snapshot = self.snapshot()
        state = self.complete_state(snapshot)
        target = self.output / "audit-state.json"
        audit.checkpoint(state, snapshot, target)
        committed = target.read_bytes()
        unit = next(iter(state["units"].values()))
        unit["report"] = "missing.md"
        with self.assertRaises(ValueError):
            audit.checkpoint(state, snapshot, target)
        self.assertEqual(committed, target.read_bytes())
        unit["report"] = "mod.md"
        unit["snapshot_id"] = "old"
        with self.assertRaises(ValueError):
            audit.checkpoint(state, snapshot, target)

    def test_resume_checks_report_fingerprint_even_unchanged_inputs(self):
        make_module(self.game, "A", "A")
        snapshot = self.snapshot()
        state = self.complete_state(snapshot)
        state["_state_root"] = str(self.output)
        self.assertEqual(audit.plan(snapshot, snapshot, state)["stale_units"], [])
        (self.output / "mod.md").write_text("unexpected edit")
        self.assertEqual(len(audit.plan(snapshot, snapshot, state)["stale_units"]), 1)

    def test_checkpoint_pending_not_marked_complete_and_atomic_failure(self):
        make_module(self.game, "A", "A")
        snapshot = self.snapshot()
        state = self.state(snapshot)
        state["units"] = {"M": {"kind": "mod", "status": "in_progress"}}
        target = self.output / "audit-state.json"
        audit.checkpoint(state, snapshot, target)
        committed = target.read_bytes()
        with patch.object(audit.os, "replace", side_effect=OSError("simulated interrupted commit")):
            with self.assertRaises(OSError):
                audit.checkpoint(state, snapshot, target)
        self.assertEqual(target.read_bytes(), committed)
        self.assertEqual(audit.read_json(target)["units"]["M"]["status"], "in_progress")
        self.assertFalse(list(self.output.glob("*.tmp")))

    def test_read_error_and_unsafe_xml_retained(self):
        mod = make_module(self.game, "A", "A")
        (mod / "SubModule.xml").write_text('<!DOCTYPE Module [<!ENTITY x "bad">]><Module/>')
        result = self.snapshot()
        self.assertFalse(result["inventory_complete"])
        self.assertIn("DTD", result["modules"][0]["descriptor_error"])

    def test_tool_absence_and_output_protection(self):
        dll = self.game / "bin" / "test.dll"
        dll.write_bytes(b"not executed")
        with self.assertRaises(ValueError):
            inspector.decompile(self.game, dll, self.game / "cache")
        with self.assertRaises(ValueError):
            inspector.decompile(self.game, dll, self.output / "decompiled")


if __name__ == "__main__":
    unittest.main(verbosity=2)
