# Avatar control over MCP (experimental)

Optional independent features: [connected speech](speech-plugin/README.md) and [two Word to Motion shortcut banks](motion-keys/README.md). Neither requires MCP.

Using the stock Windows release? See the
[Optional BepInEx 5 adapter for the stock Windows 5.4.0 player](player-plugin/README.md)
for a Unity backend without rebuilding the player. This does not add the
fork's WPF settings backend to the upstream configuration window.

The Rust **vmm-mcp** server (rmcp) connects to two independent, opt-in backends:
[Unity](../VMagicMirror/Assets/Baku/VMagicMirror/Scripts/AvatarAgent) for the
current scene and [WPF](../WPF/AgentHost/README.md) for settings and presets.
You can run one or both. The source integration needs no private plugin,
patching or extra scene object. Unmodified upstream builds do not include it.
The 19 MCP tools include five registry operations, not one tool per setting.

## Connect

1. Build the Unity player from this fork using the [project instructions](../README_en.md).
   The adapter is **off by default**. To opt in, add exactly one argument to
   **VMagicMirror.exe**, not to the configuration window:

   | Unity argument | Access |
   | --- | --- |
   | `--avatar-agent-inspect` | Read-only, including for direct loopback requests |
   | `--avatar-agent` | Animation, lighting and virtual camera controls |
   | `--avatar-agent-full` | **Privileged**: also allows explicit requests for device, network, screenshot, desktop lighting, avatar, window and other controls |

   If multiple are present, inspect wins. Use full only with trusted clients. The Unity adapter listens only on
   `127.0.0.1:47800`. To use another free port, set `VMM_BRIDGE_PORT` in **both**
   processes before starting them. The environment variable alone never enables
   the adapter. Do not run another bridge on that port. On a bind failure the
   adapter stays disabled; VMM can still run.

   To use settings, also build the fork's WPF project. In the configuration
   process's environment set `VMM_WPF_AGENT=inspect` or `VMM_WPF_AGENT=control`.
   It listens on `127.0.0.1:47801`; override `VMM_WPF_PORT` in WPF and Rust.
   Set variables per process, not globally. A WPF change can persist through
   normal autosave. See the [WPF guide](../WPF/AgentHost/README.md) for the
   independent `VMM_WPF_PRESETS=save` mode and optional `VMM_WPF_EDIT` groups.
   The latter can expose private mappings or enable interactive commands.
   Start with the fewest groups needed, never a global environment setting.

2. From the repository root with a current stable Rust toolchain:

   ```sh
   cargo build --locked --release --manifest-path Agent/vmm-mcp/Cargo.toml
   ```

3. Prefer stdio. Example client configuration (replace the executable path):

   ```json
   {
     "mcpServers": {
       "vmagicmirror": {
         "command": "C:/path/to/VMagicMirror/Agent/vmm-mcp/target/release/vmm-mcp.exe",
         "args": ["--inspect"]
       }
     }
   }
   ```

   Remove `--inspect` from the Rust arguments for control. It hides and rejects
   mutating tools on this server only; it cannot restrict other processes that
   connect directly to either backend. For Streamable HTTP, run the Rust executable
   with `--http` (optionally also `--inspect`) and use
   `http://127.0.0.1:8798/mcp`. Do not point an MCP client at either backend port.

4. For Unity, call `avatar_status`. Expect `bridge: "avatar-agent/1"`, `state: "ready"`
   and the effective `readOnly` flag. With `no-avatar`, load an avatar in VMM.
   Check `avatar_expressions`, `avatar_skeleton` and `avatar_motions` before
   issuing commands. An acknowledgement means **accepted**, not rendered.

## Settings, actions and readback

Call `vmm_catalog` on each enabled backend. Use the exact IDs it returns;
`contains` is an optional case-insensitive substring filter. It does not turn
an unsupported operation into a supported one. The MCP profile and each
backend both enforce their own write restrictions.

| Tool | Example arguments |
| --- | --- |
| `vmm_catalog` | `{"backend":"wpf","contains":"Layout."}` or `{"backend":"unity","contains":"Camera"}` |
| `vmm_snapshot` | `{"backend":"unity","contains":"Light"}`. Bulk values; Unity includes per-ID sources and never enumerates devices in this call. |
| `vmm_get` | `{"id":"unity.CurrentCameraPosition"}`, `{"id":"wpf.Layout.CameraFov"}` |
| `vmm_set` | `{"id":"wpf.Layout.CameraFov","value":53}` or `{"id":"unity.SetCustomCameraPosition","value":{"values":[0,1.4,2,0,180,0]}}` |
| `vmm_invoke` | `{"id":"wpf.Layout.QuickSaveViewPoint","arguments":{"slot":2}}` |

For a virtual camera preset, set FOV in WPF, set the camera transform in
Unity, check `unity.CurrentCameraPosition`, then invoke
`wpf.Layout.QuickSaveViewPoint` with a slot 1–3 (overwrites that slot).
Read `wpf.Layout.QuickSave2` for slot 2. Invoke `wpf.Layout.QuickLoadViewPoint`
with that same slot to restore; query `unity.CameraFov` and the current
transform afterwards. The rendered camera FOV can differ from the WPF
base FOV under Spout. For an embedded character, read
`wpf.Avatar.EmbeddedAvatars`, then invoke `wpf.Avatar.LoadEmbeddedAvatar`
with `{"avatarId":"<listed id>"}` on a build with embedded avatars.

A write to a readable setting triggers an independent GET-equivalent
`/get` call. Compare `readback`, `readbackMatches`, `verified` and
`verification`. In Unity, `live` means a camera property or a native query;
`last-handled` is only the most recently accepted scalar value since attachment.
Before observation it can be null (`unobserved`). A successful command
handler is **not** confirmation of an animation, device switch or loaded file.
Action and write-only results may be unverified. WPF readback confirms the
model, not the rendered frame. Recheck state after a timeout rather than
automatically replaying a command. Unity-only settings can be superseded by WPF.

### Named targets (privileged Unity mode)

15 commands, including local VRM loading, require an additional operator
allowlist. Set `VMM_AGENT_BINDINGS` **only in the player environment**, e.g.:

```json
{"OpenVrm":{"demo":"C:/Avatars/Example.vrm"},"SetBackgroundImagePath":{"clear":"","studio":"C:/Scenes/studio.png"}}
```

The client sees token names, not values. Example: invoke `unity.OpenVrm`
with `{"token":"demo"}`, never with a file path. The file must already be
available and licensed for your use. Only name trusted targets. Local paths
require an absolute drive-letter path; no URLs, UNC paths or traversal.
Buddy enable/disable targets are **trusted local script directories**;
other complex targets such as VMCP settings are operator-prepared JSON
objects in the corresponding VMM format. Objects are not validated against
every upstream field; never copy untrusted settings into this environment.
Missing choices disable the command. Malformed configuration disables the
agent. No binding is executed merely by enabling the adapter.

## Direct avatar tools

| Tool | Input or result |
| --- | --- |
| `avatar_status` | State, access, allowed flags, numeric settings as [name, min, max] and RGB keys. |
| `avatar_expressions` | Exact preset/custom names and base weights before this layer. |
| `avatar_skeleton` | Hand IK targets relative to their respective parents; upper-body bones in right-hand parent space. Metres, Euler degrees. |
| `avatar_motions` | Available built-in clips and already loaded VRMA basenames, never full paths. |
| `avatar_face` | `{"keys":{"Happy":0.5},"fade":0.2}`. Weights 0–1; additive by default, `override_mode:true` can override at zero. `replace:false` retains other channels; empty keys release the face. |
| `avatar_pose` | Partial left/right hand IK, fingers and body. Hand `weight:0` relinquishes that hand. Finger IDs 0–4 left, 5–9 right, thumb to little finger. `release_fingers:true` clears the agent's finger overrides before new ones. |
| `avatar_look` | `{"mode":"point","x":0.35,"y":0.45}` in normalized top-left coordinates; also `camera` or `release`. No OS cursor movement. |
| `avatar_motion` | `{"clip":"Wave","built_in":true}` or `{"clip":"Example.vrma"}` if listed. Uses Word to Motion, not a file loader. |
| `avatar_camera` | `{"position":[0,1.4,2],"rotation":[0,180,0]}` changes the virtual camera only. |
| `avatar_reset_camera` | Reset the virtual camera transform, not the field of view. |
| `avatar_toggle` | `{"key":"EnableWaitMotion","enabled":true}`. |
| `avatar_level` | `{"key":"CameraFov","value":40}`. See status for all ranges. |
| `avatar_color` | `{"key":"LightColor","rgb":[255,235,215]}`. |
| `avatar_release` | Clear agent face, gaze, hands, fingers and body, and stop the agent's clip if still current. Does not reset the camera or settings. |

Example `avatar_pose` arguments (adapt to your avatar's skeleton):

```json
{
  "right": {"pos":[0.3,1.35,0.15],"rot":[0,0,20],"weight":0.65},
  "body": {"offset":[0,0,0],"pitch":3,"yaw":5,"roll":0},
  "fingers": [{"finger":6,"angle":10}],
  "fade":0.3
}
```

Hand and body transitions and facial fades take 0–10 seconds (default 0.18).
Finger overrides are direct. VMM still controls IK availability: preview,
tracking, pen/presentation modes, game input and active animations can take
precedence. Settings use existing VMM handlers; they are not edits to WPF
settings files and may be superseded by the configuration window.

## Trust and implementation

Only use on a trusted computer. Loopback is **not authentication**: other
local applications can use the listener. Never port-forward or proxy it.
The adapter checks the exact loopback host and peer address, rejects browser
origins and Fetch Metadata, requires a custom header, and accepts only fixed
GET routes or a bounded JSON POST. It queues one request for the Unity main
thread, cancels unclaimed work on timeout and closes on scene disposal.

The C# executor independently validates names, types, ranges and active
expression/motion membership. No generic IPC, OS input injection, shell
or message log is exposed. The normal Unity profile excludes device starts,
screen capture and file operations. In **full** mode an explicit command
can start devices, change network output, enable desktop capture for light
adjustment, load a named Buddy script or save a screenshot. Device queries
can return local device names. Do not enable full mode for an untrusted
agent. The adapter does not launch the applications or change their normal
startup settings.

## Reproduce checks without opening VMM

From the repository root, with Rust and .NET 8 SDK:

```sh
cargo test --locked --manifest-path Agent/vmm-mcp/Cargo.toml
cargo build --locked --manifest-path Agent/vmm-mcp/Cargo.toml
dotnet run --project Agent/bridge-tests -- Agent/vmm-mcp/target/debug/vmm-mcp.exe
```

Omit `.exe` on Unix and adjust the executable path if using a custom Cargo
target directory. Tests use ephemeral loopback ports. They exercise the
actual Rust stdio process, C# HTTP listener, main-thread pump, validators,
face fades and VMM IPC codecs with a synthetic scene. They check both
profiles, every advertised tool and setting, invalid input and cancellation.
The Rust suite also checks Streamable HTTP initialization and host/origin
filtering. No real avatar, camera, microphone or running VMM is used.

Check the source inventory with Python 3.9+ (`--json` prints the full
inventory, including known omissions). For the WPF smoke test on Windows,
publish the isolated host with .NET 10, then let the script start it on a
non-default ephemeral port. It refuses writes without the test-host marker.

```powershell
python -I -B -X utf8 Agent/audit.py --check
dotnet publish WPF/AgentHost/AgentHost.csproj -c Release -r win-x86 -p:Platform=x86 --self-contained true --artifacts-path WPF/artifacts/agent-host-build -o WPF/artifacts/agent-host-final
python -I -B -X utf8 Agent/wpf-smoke.py Agent/vmm-mcp/target/debug/vmm-mcp.exe WPF/artifacts/agent-host-final/VMagicMirrorAgentHost.exe
```

### Scope and known gaps

* The source audit checks all **214** non-sentinel Unity command IDs. It
  finds 212 named factory entries and 212 receiver registration references;
  these are different sets. The headless harness exercises 209 IDs with the
  real dispatcher and **synthetic receivers** (161 readable, 169 writable,
  34 actions; reads overlap). This is the upper bound with full access,
  a complete set of fixtures, handlers, named targets and an embedded ID.
  The active player's catalog is authoritative. Mouse input, startup and
  debug transport are internal only. `RequestCustomMotionDoctor` and
  `ExTrackerSetApplicationValue` have no implementation to call.
* Of **200** public WPF `RProperty` declarations in `*SettingModel.cs`,
  186 have a read binding and 150 have write bindings. The other 14
  include private paths, devices, calibration and serialized settings.
  With all WPF options the catalog contains 322 IDs including 120 actions.
  The isolated host has 211 IDs (184 reads, 147 writes, 23 reset actions
  checked over MCP plus both camera slot operations).
* This is **not** every UI action. The static audit also records 165 public
  ViewModel command declarations and 169 XAML command bindings. These include
  duplicates, design-time data, dialogs, navigation, clipboard, account and
  file operations. 158 have a related MCP route (128 WPF, 29 Unity,
  one mixed). **65 of the 158 require an enabled command in a mounted WPF
  view** and additional opt-ins, not headless equivalents. The remaining 7
  have null targets in `--json`. A related
  route may reproduce only an underlying operation, not a dialog, file
  picker or its side effects. The markup inventory counts selected binding
  and event attributes, not unique widgets. It does not establish runtime
  DataContext resolution. Static counts are separate from test evidence.

The audit checks each unmatched command's **class and member**, not just
totals. `mountedUiRoutes` describes each command and required groups. The
[WPF guide](../WPF/AgentHost/README.md) documents target selection and result
states. `localConfirmationRoutes` checks three independent, disabled-by-default
requests: copying Buddy logs, changing a license-check preference, and
erasing settings with restart. **Only a person in the visible WPF window can
approve**; they are not remote approval or clipboard APIs. The remaining
`unmappedViewModelCommands` are five design-time dummies, a development-only
IPC test and the unimplemented motion doctor.
This is a source inventory, **not** 158 tested actions. To run the real-model
editor smoke with simulated approvals and two in-memory command owners,
append `--edit` to the `wpf-smoke.py` command above.

`relatedUnityControls` identifies native operations related to 39 of the
50 settings without WPF write access. These are **not** alternate WPF
setters. They may need named targets or full privileges, do not update WPF
state or inherit WPF argument formats, and can have device/network effects.
For instance, the external-tracker selector is related to
`unity.ExTrackerEnable`, not to a new command that starts a camera.
The audit is offline: it never invokes these operations.

For an additional compile check against a matching local Windows Mono player:

```sh
dotnet build Agent/unity-check -p:ManagedDir="C:/path/to/VMagicMirror_Data/Managed"
```

This compiles the actual adapter, modified scene hooks and their source
dependencies against local player API references. It is **not** a full Unity
build, injection check or rendered-motion test. No player DLLs are bundled.

## Independent vowel envelope

The optional `--soft-visemes` Unity argument blends five visemes from OVR
output; it is not a recognizer. Without it, the original behavior is retained.
Run `dotnet run --project Agent/vowels/Vowels.csproj` for standalone checks.
Evaluating real speech still requires an enabled build and suitable audio.
