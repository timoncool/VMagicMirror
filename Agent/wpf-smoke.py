"""End-to-end profile smoke against an isolated WPF settings host only."""

import argparse
import json
import os
import socket
from pathlib import Path
import subprocess


def smoke(executable: Path, port: int, editors: bool) -> None:
    if not 1 <= port <= 65535 or port in {47800, 47801}:
        raise ValueError("Pass the isolated test host's non-default port.")
    env = dict(os.environ, VMM_WPF_PORT=str(port), VMM_BRIDGE_PORT="47800")
    with subprocess.Popen([str(executable.resolve())], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, encoding="utf-8", env=env) as proc:
        serial = 0

        def request(method, params, notify=False):
            nonlocal serial
            serial += 1
            msg = dict(jsonrpc="2.0", method=method, params=params)
            if not notify:
                msg["id"] = serial
            proc.stdin.write(json.dumps(msg) + "\n")
            proc.stdin.flush()
            if not notify:
                answer = json.loads(proc.stdout.readline())
                if answer.get("id") != serial or "error" in answer:
                    raise RuntimeError(f"{method} failed")
                return answer["result"]

        def call(name, **arguments):
            result = request("tools/call", dict(name=name, arguments=arguments))
            if result.get("isError"):
                raise RuntimeError(f"{name} failed: {arguments.get('id', '')}")
            return json.loads(result["content"][0]["text"])

        try:
            request("initialize", dict(protocolVersion="2025-11-25", capabilities={},
                                      clientInfo=dict(name="wpf-smoke", version="1")))
            request("notifications/initialized", {}, notify=True)
            names = {t["name"] for t in request("tools/list", {})["tools"]}
            required = {"vmm_catalog", "vmm_snapshot", "vmm_get", "vmm_set", "vmm_invoke"}
            if not required <= names:
                raise RuntimeError("incomplete tool catalog")
            catalog = call("vmm_catalog", backend="wpf")
            # Only run writes on an explicit test double. Never use the real configuration host.
            if catalog.get("testHost") is not True:
                raise RuntimeError("expected an isolated WPF test host")
            counts = {"read": 0, "write": 0, "reset": 0}
            for item in catalog["items"]:
                key = item["id"]
                if item["read"]:
                    current = call("vmm_get", id=key)
                    assert current["id"] == key and "value" in current, key
                    counts["read"] += 1
                    if item["write"]:
                        updated = call("vmm_set", id=key, value=current["value"])
                        assert updated["verified"] and updated["readbackMatches"], key
                        counts["write"] += 1
                if item["invoke"] and key.rsplit(".", 1)[1].startswith("Reset") and not item.get("arguments"):
                    reset = call("vmm_invoke", id=key)
                    assert reset["verified"], key
                    counts["reset"] += 1
            print(f"Isolated WPF MCP round trips: {counts}")
            if editors:
                def act(control, **args):
                    result = call("vmm_invoke", id="wpf." + control, arguments=args)
                    assert result["verified"], control
                    return result["value"]

                index = act("WordToMotion.Add")["index"]
                patch = dict(word="smoke", motionType=1, clip="Nod", accessory="hat.png",
                             face={"Happy": 80}, extraFace={"Custom": 50}, duration=1.5)
                act("WordToMotion.Edit", index=index, patch=patch)
                entry = call("vmm_get", id="wpf.WordToMotion.Entries")["value"][index]
                assert entry["word"] == "smoke" and entry["face"]["Happy"] == 80
                act("WordToMotion.MoveUp", index=index)
                act("WordToMotion.MoveDown", index=index - 1)
                act("WordToMotion.SetMidiNote", index=0, note=56)
                act("WordToMotion.ForgetClip", name="Custom")
                act("WordToMotion.Delete", index=index)
                act("WordToMotion.ResetByDefaultItems")
                print("PASS: motion editor and MIDI (simulated approvals)")
                act("HotKey.Reset")
                key = act("HotKey.Add")["index"]
                act("HotKey.Bind", index=key, key="F7", modifiers=["Control"], action="CallWtm", number=1)
                act("HotKey.MoveUp", index=key)
                act("HotKey.MoveDown", index=key - 1)
                act("HotKey.Delete", index=key)
                act("HotKey.Reset")
                act("GameInput.SetKey", action="Jump", key="F5")
                act("GameInput.SetKey", action="Jump", key="None")
                act("GameInput.SetButton", button="pad.B", action="Punch")
                assert call("vmm_get", id="wpf.GameInput.Bindings")["value"]["buttons"]["pad.B"] == "Punch"
                act("GameInput.Reset", allowDevices=False)
                print("PASS: binding edits; no hardware or hotkey registration")
                act("ExternalTracker.ResetFaceSwitchSetting", confirm=True)
                act("ExternalTracker.ResetExternalTrackerSettings", confirm=True, allowDevices=True, allowNetwork=True)
                for key in ("Motion.ResetWebCameraHighPowerModeSettings", "Motion.ResetFaceBasicSetting",
                            "Gamepad.ResetGamepadSetting"):
                    act(key, confirm=True, allowDevices=True)
                print("PASS: five category resets with group opt-ins and simulated decisions")
                targets = call("vmm_get", id="wpf.Ui.Targets")["value"]
                assert len(targets) == 2
                for site in targets:
                    assert site["id"] in {"Ui.UpdateNotification.SkipThisVersion",
                                         "Ui.MidiNoteToMotionEditor.ResetToCurrentSetting"}
                    result = call("vmm_invoke", id="wpf." + site["id"],
                                  arguments={"target": site["target"], "effects": site["effects"]})
                    run = call("vmm_get", id="wpf.Ui.LastRun")["value"]
                    assert run["ticket"] == result["value"]["ticket"] and not result["verified"]
                    assert run["state"] == "command-returned"
                print("PASS: real in-memory MIDI and update viewmodel commands; no UI")
            fov = "wpf.Layout.CameraFov"
            saved = "wpf.Layout.QuickSave2"
            old = call("vmm_get", id=fov)["value"]
            snapshot = call("vmm_snapshot", backend="wpf", contains="Layout.")
            assert snapshot["values"][fov] == old
            for value, action in [(53, "QuickSaveViewPoint"), (41, "QuickLoadViewPoint")]:
                updated = call("vmm_set", id=fov, value=value)
                assert updated["readbackMatches"] and updated["readback"] == value
                result = call("vmm_invoke", id=f"wpf.Layout.{action}", arguments={"slot": 2})
                assert result["value"]["fov"] == 53
            assert call("vmm_get", id=fov)["value"] == 53
            assert json.loads(call("vmm_get", id=saved)["value"])["fov"] == 53
            print(f"PASS: {len(names)} MCP tools, {catalog['total']} WPF items; FOV, save, load, readback")
        finally:
            proc.stdin.close()
            proc.wait(timeout=6)


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("executable", type=Path)
    parser.add_argument("host", type=Path, help="VMagicMirrorAgentHost.exe, never a real VMM executable")
    parser.add_argument("--edit", action="store_true", help="test isolated editors with simulated decisions")
    args = parser.parse_args()
    if args.host.stem != "VMagicMirrorAgentHost":
        parser.error("Expected isolated test executable VMagicMirrorAgentHost")
    with socket.socket() as probe:
        probe.bind(("127.0.0.1", 0))
        port = probe.getsockname()[1]
    with subprocess.Popen([str(args.host.resolve()), "edit" if args.edit else "control", str(port)], stdin=subprocess.PIPE,
                          stdout=subprocess.PIPE, encoding="utf-8") as host:
        try:
            if not host.stdout.readline().strip().lower().startswith("ready"):
                raise RuntimeError("WPF test host failed to start")
            smoke(args.executable, port, args.edit)
        finally:
            host.communicate(input="\n", timeout=6)
