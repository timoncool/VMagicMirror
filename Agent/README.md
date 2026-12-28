# Avatar agent (experimental)

The Rust service is a local client of VMM Bridge. It is not a plugin for
an unmodified VMagicMirror installation. The bridge is a separate local
dependency, not bundled here. Use only with a trusted loopback bridge.
The development lab uses VMM_BRIDGE_PORT=38617, separate from the normal
bridge on 47800. Do not expose either listener to a network.

* Build/test: cargo test --manifest-path Agent/vmm-mcp/Cargo.toml
* stdio: cargo run --manifest-path Agent/vmm-mcp/Cargo.toml -- --inspect
* Streamable HTTP: pass --http for http://127.0.0.1:8798/mcp
* Omit --inspect to allow changes to the avatar. There is no general IPC,
  shell-command, file-read, or device-start tool. This does not prevent other
  local processes from talking to an existing bridge.

Inspection: avatar_status, avatar_skeleton, avatar_expressions.
Controls: avatar_face, avatar_pose, avatar_look, avatar_motion (local VRMA
name), avatar_camera, avatar_toggle, avatar_level, avatar_release.
Command acknowledgements mean queued, not rendered. Check the application
after changing state. This does not cover every setting in the WPF GUI.

The optional --soft-visemes Unity launch flag is independent of MCP. Without
it Unity retains original behavior. It blends five visemes from OVR output,
not a new recognizer. Run dotnet run --project Agent/vowels/Vowels.csproj
for the standalone regression checks. A Unity build with the optional flag
and a recording from the speaker are still needed to evaluate real speech.
No audio or avatar assets are committed.
