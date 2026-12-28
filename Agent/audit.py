"""Offline source audit. Does not start VMM, inspect user settings or contact listeners."""

import argparse
import json
from pathlib import Path
import re
import xml.etree.ElementTree as ET


ROOT = Path(__file__).resolve().parents[1]
WPF = ROOT / "WPF/VMagicMirrorConfig"
UNITY = ROOT / "VMagicMirror/Assets/Baku/VMagicMirror/Scripts"


def source(path):
    text = path.read_text(encoding="utf-8-sig")
    return re.sub(r"//[^\n]*|/\*.*?\*/", "", text, flags=re.S)


def commands():
    enum = source(UNITY / "Interprocess/IpcMessage/VmmCommands.cs")
    names = re.findall(r"^\s*(\w+)\s*(?:=\s*\d+)?\s*,", enum, re.M)
    names = [x for x in names if x not in {"Unknown", "LastCommandId"}]
    factory = source(WPF / "Model/InterProcess/Core/MessageFactory.cs")
    wire = {name: kind for kind, name in re.findall(r"=>\s*(\w+)\(VmmCommands\.(\w+)", factory)}
    registered = {}
    for path in sorted(UNITY.rglob("*.cs")):
        if "AvatarAgent" in path.parts:
            continue
        for name in re.findall(r"(?:Assign(?:Command|Query)Handler|Bind\w+)\s*\(\s*VmmCommands\.(\w+)",
                               source(path)):
            registered.setdefault(name, []).append(path.relative_to(UNITY).as_posix())

    protocol = source(UNITY / "AvatarAgent/AvatarProtocol.cs").split("public static object Execute")[0]
    schemas = source(UNITY / "AvatarAgent/AgentSchemas.cs").split("private void Named(")[0]
    schema = {name: "animation" for name in re.findall(r"VmmCommands\.(\w+)", protocol)}
    for name, kind in re.findall(r'Add\(VmmCommands\.(\w+), "(\w+)"', schemas):
        schema[name] = kind
    for name in re.findall(r"Named\(VmmCommands\.(\w+)\)", schemas):
        schema[name] = "named"
    if set(names) != schema.keys() or len(names) != len(schema):
        raise SystemExit(f"VmmCommands/schema drift: {sorted(set(names) ^ schema.keys())}")
    missing = {name for name in names if not registered.get(name)}
    if missing != {name for name, kind in schema.items() if kind == "unavailable"}:
        raise SystemExit(f"Review unmatched Unity receiver assignments: {sorted(missing)}")
    return {name: {"kind": schema[name], "factory": wire.get(name), "receivers": registered.get(name, [])}
            for name in names}


def settings():
    props = {}
    for path in sorted((WPF / "Model/SettingModel").glob("*SettingModel.cs")):
        group = path.stem.removesuffix("SettingModel")
        for kind, name in re.findall(r"^\s*public\s+RProperty<(.+?)>\s+(\w+)\b", source(path), re.M):
            props[f"{group}.{name}"] = kind

    bindings = {}
    for path in sorted((WPF / "Model/Agent").glob("Agent*.cs")):
        for match in re.finditer(r'\b(Bool|Int|Float|Property|Action|Reset|_items\.Add)\(\s*"([\w.]+)"([^;]*)',
                                 source(path)):
            kind, name, tail = match.groups()
            if kind in ("Action", "Reset"):
                mode = "invoke"
            elif kind == "_items.Add" or (kind == "Property" and
                                         not re.match(r'\s*,\s*\w+\.\w+,\s*"\w+"\s*,', tail)):
                mode = "read"
            else:
                mode = "read/write"
            if name in bindings:
                raise SystemExit(f"Duplicate WPF control: {name}")
            bindings[name] = mode
    return props, bindings


def presentation():
    commands = []
    for path in sorted((WPF / "ViewModel").rglob("*.cs")):
        owner = ""
        for match in re.finditer(r"\bclass\s+(\w+)|^\s*public\s+\w*Command(?:<[^>]+>)?\??\s+(\w+)\b",
                                 source(path), re.M):
            if match[1]:
                owner = match[1]
            else:
                commands.append(f"{owner}.{match[2]}")
    bindings = []
    # Inventory visible markup separately. Many buttons share a command and
    # many model properties have several views, converters or no widget.
    inputs = {"IsChecked", "Value", "SelectedItem", "SelectedIndex", "SelectedValue", "Text"}
    events = {"Click", "DoubleClick", "MouseDoubleClick", "Checked", "Unchecked", "SelectionChanged", "ValueChanged"}
    for path in sorted((WPF / "View").rglob("*.xaml")):
        for node in ET.parse(path).iter():
            for attr, value in node.attrib.items():
                attr = attr.split("}")[-1]
                is_binding = value.startswith("{Binding") and (
                    attr.endswith("Command") or attr in inputs or attr in events)
                if is_binding or (attr in events and not value.startswith("{")):
                    bindings.append((path.relative_to(WPF).as_posix(), node.tag.split("}")[-1], attr, value))
    return commands, bindings


def action_targets():
    # Explicit routes from command declarations to the underlying operation,
    # not permission to run arbitrary ICommand instances or navigate dialogs.
    routes = {}

    def route(owner, name, *targets):
        routes[f"{owner}ViewModel.{name}Command"] = targets

    for owner in ("LayoutSetting", "Camera"):
        for op in ("QuickSaveViewPoint", "QuickLoadViewPoint"):
            route(owner, op, f"wpf.Layout.{op}")
        route(owner, "ResetCameraPosition", "wpf.Layout.RequestResetCameraPosition")
    for owner in ("DeviceLayout", "LayoutSetting"):
        route(owner, "ResetDeviceLayout", "unity.ResetDeviceLayout")
    for owner in ("LayoutSetting", "DeviceConnection"):
        route(owner, "ResetMidiSetting", "wpf.Layout.ResetMidiSetting")
    route("LayoutSetting", "ResetCameraSetting", "wpf.Layout.ResetCameraSetting")
    route("LayoutSetting", "ResetDeviceVisibilityAndEffect", "wpf.Layout.ResetHidSetting", "wpf.Gamepad.ResetVisibility")
    route("EffectSetting", "ResetImageQualitySetting", "wpf.Light.ResetImageQuality")
    for effect in ("Light", "Shadow", "Bloom", "AmbientOcclusion", "OutlineEffect", "Rim", "Wind"):
        route("EffectSetting", f"Reset{effect}Setting", f"wpf.Light.Reset{effect}Setting")
        if effect != "Wind":
            route("EffectSetting", f"Edit{effect}Color", *(f"wpf.Light.{effect}{c}" for c in "RGB"))
    for section in ("BackgroundColor", "Opacity", "SpoutOutput", "Crop"):
        route("WindowSetting", f"Reset{section}Setting", f"wpf.Window.Reset{section}")
    route("WindowSetting", "EditBackgroundColor", *(f"wpf.Window.{c}" for c in "RGB"))
    route("WindowSetting", "EditCropBorderColor", *(f"wpf.Window.CropBorder{c}" for c in "RGB"))
    for owner in ("WindowSetting", "Window"):
        for op in ("BackgroundImageSet", "BackgroundImageClear"):
            route(owner, op, "unity.SetBackgroundImagePath")
    for section in ("Arm", "ShoulderAndBack", "Hand"):
        route("MotionSetting", f"Reset{section}MotionSetting", f"wpf.Motion.Reset{section}Setting")
    route("MotionSetting", "ResetWaitMotionSetting", "wpf.Motion.ResetWaitMotionSetting")
    for section in ("FaceEye", "FaceBlendShape", "PerfectSync"):
        route("FaceSetting", f"Reset{section}Setting", f"wpf.Motion.Reset{section}Setting")
    route("MotionSetting", "ResetCustomHandDownPose", "unity.ResetCustomHandDownPose")
    route("Face", "CalibrateFace", "unity.CalibrateFace")
    route("FaceTracker", "CalibrateWebCamera", "unity.CalibrateFace")
    route("FaceTracker", "Calibrate", "unity.ExTrackerCalibrate")
    route("Home", "ChooseEmbeddedAvatar", "wpf.Avatar.LoadEmbeddedAvatar")
    route("Home", "AutoAdjust", "unity.RequestAutoAdjust")
    route("Home", "LoadVrm", "unity.OpenVrm")
    route("Home", "LoadVrmByFilePath", "unity.OpenVrm")
    route("Home", "TakeScreenshot", "unity.TakeScreenshot")
    route("Home", "OpenScreenshotFolder", "unity.OpenScreenshotFolder")
    route("Home", "ConnectToVRoidHub", "unity.OpenVRoidSdkUi")
    route("WordToMotionItem", "Play", "wpf.WordToMotion.Play")
    for clip in ("Clap", "Nod", "Shake"):
        route("InstantWtm", clip, "unity.PlayWordToMotionItem")
    route("AccessorySetting", "ReloadFiles", "unity.ReloadAccessoryFiles")
    route("AccessorySetting", "Reset", "unity.RequestResetAllAccessoryLayout")
    route("AccessoryItem", "Reset", "unity.RequestResetAccessoryLayout")
    route("BuddyProperty", "InvokeAction", "unity.BuddyInvokeAction")
    return routes


def run():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--json", action="store_true", help="Print full offline inventory instead of counts")
    parser.add_argument("--check", action="store_true", help="Check the reviewed source baseline")
    args = parser.parse_args()
    unity = commands()
    props, bindings = settings()
    actions, markup = presentation()
    routes = action_targets()
    available = ({f"wpf.{k}" for k, mode in bindings.items() if mode != "read"} |
                 {f"unity.{k}" for k, item in unity.items() if item["kind"] not in {"internal", "unavailable"}})
    for name, targets in routes.items():
        if name not in actions or not set(targets).issubset(available):
            raise SystemExit(f"Check action mapping: {name}: {targets}")
    excluded = sorted(props.keys() - bindings.keys())
    counts = {
        "unity_enum": len(unity),
        "unity_factory": sum(bool(item["factory"]) for item in unity.values()),
        "unity_receiver_refs": sum(bool(item["receivers"]) for item in unity.values()),
        "unity_named": sum(item["kind"] == "named" for item in unity.values()),
        "unity_unavailable": sum(item["kind"] in {"internal", "unavailable"} for item in unity.values()),
        "wpf_properties": len(props),
        "wpf_properties_readable": len(props.keys() & bindings.keys()),
        "wpf_properties_writable": sum(bindings.get(key) == "read/write" for key in props),
        "wpf_catalog": len(bindings),
        "wpf_actions": sum(mode == "invoke" for mode in bindings.values()),
        "viewmodel_commands": len(actions),
        "viewmodel_related_routes": len(routes),
        "xaml_binding_or_event_sites": len(markup),
        "xaml_command_bindings": sum(row[2].endswith("Command") for row in markup),
    }
    if args.json:
        print(json.dumps(dict(counts=counts, unity=unity, wpfProperties=props, wpfControls=bindings,
                              wpfExcluded=excluded, viewModelCommands={name: routes.get(name) for name in actions}, xaml=markup),
                         ensure_ascii=True, indent=2))
    else:
        for key, value in counts.items():
            print(f"{key}: {value}")
        print("No direct receiver reference:", ", ".join(k for k, v in unity.items() if not v["receivers"]))
        print("No WPF property binding:", ", ".join(excluded))
    if args.check and counts != BASELINE:
        raise SystemExit("Source counts changed. Review the --json inventory and update the baseline intentionally.")


BASELINE = {
    "unity_enum": 214,
    "unity_factory": 212,
    "unity_receiver_refs": 212,
    "unity_named": 15,
    "unity_unavailable": 5,
    "wpf_properties": 200,
    "wpf_properties_readable": 186,
    "wpf_properties_writable": 150,
    "wpf_catalog": 222,
    "wpf_actions": 30,
    "viewmodel_commands": 165,
    "viewmodel_related_routes": 62,
    "xaml_binding_or_event_sites": 612,
    "xaml_command_bindings": 169,
}


if __name__ == "__main__":
    run()
