# Avatar control over MCP (experimental)

This fork includes both ends: **vmm-mcp** (Rust, using rmcp) and an optional
[Unity adapter](../VMagicMirror/Assets/Baku/VMagicMirror/Scripts/AvatarAgent).
No private plugin, runtime patching or additional scene object is required.
An unmodified upstream player does not include this adapter.

## Connect

1. Build the Unity player from this fork using the [project instructions](../README_en.md).
   The adapter is **off by default**. To opt in, add exactly one argument to
   **VMagicMirror.exe**, not to the configuration window:

   | Unity argument | Access |
   | --- | --- |
   | `--avatar-agent-inspect` | Read-only, including for direct loopback requests |
   | `--avatar-agent` | Inspection and control |

   If both are present, inspect wins. The Unity adapter listens only on
   `127.0.0.1:47800`. To use another free port, set `VMM_BRIDGE_PORT` in **both**
   processes before starting them. The environment variable alone never enables
   the adapter. Do not run another bridge on that port. On a bind failure the
   adapter stays disabled; VMM can still run.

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
   connect to the Unity listener. For Streamable HTTP, run the Rust executable
   with `--http` (optionally also `--inspect`) and use
   `http://127.0.0.1:8798/mcp`. Do not point an MCP client at port 47800.

4. Call `avatar_status`. Expect `bridge: "avatar-agent/1"`, `state: "ready"`
   and the effective `readOnly` flag. With `no-avatar`, load an avatar in VMM.
   Check `avatar_expressions`, `avatar_skeleton` and `avatar_motions` before
   issuing commands. An acknowledgement means **accepted**, not rendered.

## Tools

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
expression/motion membership. IPC uses a fixed list of typed VMM commands;
no generic dispatcher, recording, screenshot, file path, hardware input
injection, device start, shell or message log is exposed. Some settings
affect how existing input drives animation. The webcam lip-sync switch is
intentionally excluded because switching sources can restart a microphone.
Normal VMM device settings remain the user's responsibility. The adapter
does not launch VMM, an MCP client, a model or a tracking process.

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
