# Configuration agent (opt-in, loopback only)

The WPF configuration window normally has **no HTTP endpoint**. In the environment
of the configuration process (inherited from the player when it launches the
window), set `VMM_WPF_AGENT=inspect` for read-only access or
`VMM_WPF_AGENT=control` for reads and changes. All other values disable it.
Set `VMM_WPF_PORT` to the same free port in WPF and the [MCP client](../../Agent/README.md)
(default 47801). The Unity agent is independent. On bind failure WPF continues
without its listener. Do not set these variables globally.

The listener accepts only HTTP on 127.0.0.1, with matching Host and
`X-VMM-Agent: 1`, no Origin or Sec-Fetch-Site, no URL parameters, and at most
65536 bytes of JSON with Content-Length on POST. These checks do **not**
authenticate other local processes. Use only on a trusted machine. In control
mode changes act like edits to the real WPF settings and normal autosave applies.
MCP's own inspect option cannot make a separately running control endpoint read-only.

## API and actual scope

* `GET /catalog` returns `readOnly`, `testHost`, and `items` with case-sensitive
  id, type, read/write/invoke capabilities and applicable min/max, choices or arguments.
  `GET /snapshot` returns `values` keyed by id.
* `POST /get` takes `{"id":"Layout.CameraFov"}`; `POST /set` adds `"value":53`.
  The HTTP ids have **no** MCP `wpf.` prefix. The returned value is read back
  from the same RProperty used by WPF, not from a shadow settings file.
* `POST /invoke` takes `{"id":"Layout.QuickSaveViewPoint","arguments":{"slot":2}}`.
  Use slots 1–3 for quick save/load; pass `{}` to reset actions.
  Quick load checks WPF FOV and queries the Unity IPC pose (six coordinates,
  tolerance 0.001). Different avatar-relative origins can produce a different
  position; inspect the actual result. Use `Motion.ClipNames` for face clips,
  `WordToMotion.Requests` for playback indices and `Avatar.EmbeddedAvatars`
  for `Avatar.LoadEmbeddedAvatar`'s `avatarId`. No path-based avatar loader.
* The response to set/invoke includes `id`, `value`, `verified`, `verification`.
  WPF readback is not proof of rendering. Camera-position reset has no known
  reference pose; playback has no acknowledgement. Both return **false**, not
  optimistic success. Embedded avatar loads require a fresh matching IPC event
  within 1.2 seconds to verify. A late result can be checked with
  `Avatar.IsLocalModelLoading` and `Avatar.LastLoadedEmbeddedAvatarId`.
  Malformed requests or refused operations are HTTP 400/403. After a timeout
  (503), inspect current state before retrying; issued commands cannot be undone.
* Separately opt in with `VMM_WPF_PRESETS=save` in WPF to list
  `SaveFile.OccupiedSlots`, `SaveFile.SaveNew` and `SaveFile.LoadAppearance`.
  The latter two take `{"slot":1}` (1–15). Save writes a standard local
  preset **only in an empty slot**. Readback compares its bytes. Appearance
  restores lighting/effects/quality and camera FOV only. Full profile loading
  could start devices/listeners or open files and is not part of this mode.

| Catalog (control mode) | Items | Read | Write | Invoke |
| --- | ---: | ---: | ---: | ---: |
| Test host: real settings, simulated messaging | 211 | 184 | 147 | 27 |
| WPF: adds Root settings and embedded avatar controls | 219 | 191 | 150 | 28 |
| WPF with separate presets opt-in | 222 | 192 | 150 | 30 |

Read and write overlap. Inspect exposes the same items but grants zero writes
or invokes. The test host has 92 booleans, 80 integers, 2 floating point values,
8 strings, 2 arrays and 27 actions. These are **not** counts of visible widgets.
At implementation time the 15 `*SettingModel.cs` files contained 200 public
RProperty declarations (including Root, excluding comments); 186 are exposed for
reading in live WPF, 150 for writing. No raw IP/device names, background paths,
tracker calibration blobs, serialized mappings, or hotkey payloads. Device starts,
desktop light capture (including via presets), network switches and license bypass
are not directly writable. The integration does not
attempt arbitrary ICommand, dialog, path, process, or IPC dispatch.

## Isolated test

From the repository root, Windows, .NET 10 SDK, PowerShell:

```powershell
dotnet test WPF/VMagicMirrorTest/VMagicMirrorTest.csproj -c Release -p:PublishProfile=FolderProfile_Standard -p:Platform=x86 --runtime win-x86 -p:SelfContained=true --artifacts-path WPF/artifacts/agent-test-release
dotnet publish WPF/AgentHost/AgentHost.csproj -c Release -r win-x86 -p:Platform=x86 --self-contained true --artifacts-path WPF/artifacts/agent-host-build -o WPF/artifacts/agent-host-final
WPF/artifacts/agent-host-final/VMagicMirrorAgentHost.exe control 42892
```

Choose a free non-default test port; replace `control` with `inspect` to test
server-side restrictions. The console exits on Enter, stdin EOF, or after ten
minutes. It uses the real dispatcher and models with an in-memory sender and
receiver. Its catalog identifies itself with `testHost:true`; live WPF returns
false. The test host never opens the GUI, connects to Unity, or loads the user
profile. NUnit exercises opt-in preset I/O on a unique disposable test file only.
The headless checks do not establish live Unity rendering, profile startup,
interactive UI behavior, or embedded-avatar loading.


## Additional editor groups

`VMM_WPF_EDIT` is a comma-separated opt-in list in the WPF process. It
does nothing by itself: WPF control or inspect must also be enabled. The
table above covers the base profiles only. Use the live MCP `vmm_catalog`
for the effective list and `vmm_invoke` for actions.

* `motion`: exposes the local trigger words, face weights, available clip
  and accessory IDs, and MIDI assignments. Read `wpf.WordToMotion.Choices`,
  `Entries` and `MidiNotes`. Invoke `wpf.WordToMotion.Add` with `{}`, then
  `wpf.WordToMotion.Edit` with e.g.
  `{"index":0,"patch":{"word":"hello","motionType":1,"clip":"Wave","useFace":true,"face":{"Happy":80}}}`.
  Indices are zero-based. Use `MoveUp`, `MoveDown`, or `SetMidiNote`
  (`{"index":0,"note":60}`, -1 clears). No MIDI input starts. The model
  serializes the saved VRM0 names and IPC VRM1 names itself.
* `dialogs`: enables native confirmation requests for the other selected
  groups. With `motion,dialogs`, also use `Delete` with an index,
  `ForgetClip` with a listed extra face name, and `ResetByDefaultItems`.
  Never treat `awaiting-native-confirmation` as success: read
  `wpf.Agent.LastApproval` for the same ticket. A rejection or stale
  target cannot apply the requested edit. Only one prompt at a time.

In the isolated host only, `edit` mode uses in-memory models and simulated
decisions. Append `--edit` to the repository's `Agent/wpf-smoke.py`
command. The NUnit suite separately checks declines and stale decisions.

### Key assignments

With `VMM_WPF_EDIT=bindings`, list `wpf.HotKey.Bindings` and
`wpf.GameInput.Bindings`. These edit the native models, **not** simulated
key presses. `HotKey.Add`, `Bind`, `MoveUp`, `MoveDown`, `Delete` use
zero-based row indices. Example Bind arguments:
`{"index":0,"key":"F7","modifiers":["Control"],"action":"SetCamera","number":2}`.
Camera and CallWtm numbers are one-based. With hotkeys already active, editing
them can register global shortcuts, so it additionally requires the
`devices` group, as do bindings that can turn on tracking or network input.

Use `GameInput.SetKey` with `{"action":"Jump","key":"F5"}` or key
`None` to clear. `GameInput.SetButton` accepts e.g.
`{"button":"pad.B","action":"Punch"}` or
`{"button":"stick.Right","action":"LookAround"}`.
Both reset actions require `dialogs`; game-input reset also requires the
boolean argument `allowDevices`. Restoring inactive keyboard/gamepad input
needs **both** true and the operator's `devices` opt-in.

For file-backed presets, additionally set `VMM_WPF_KEY_SLOTS` to a dedicated
existing local directory under your control. `GameInput.SaveNew` creates
`input-N.vmm_gi` in an unused slot (1–15). `GameInput.Load` requires slot
and allowDevices, and accepts a native-format document, never a caller path.


### Optional mounted commands

`VMM_WPF_EDIT=ui,dialogs` adds a **conditional** interface to the running
configuration window. It does not create missing windows or synthesize
clicks/keys. Some actions open a dialog, move a window or change settings.
This group is separate from the headless editors above. Using it in the
control process grants capabilities to **any local client** that can talk
to the listener, not just the MCP client. Only use with trusted software.

1. Read `wpf.Ui.Tabs` and, if necessary, invoke `wpf.Ui.SelectTab` with
   `{"window":"MainWindow","index":0}` (use an enabled index from the list).
2. Read `wpf.Ui.Targets`. This is the subset of the catalog actually
   available now. It includes no control text or file paths. Use the
   returned id (prefixed with `wpf.` for MCP), per-instance target token,
   and exact effects array. Example for a visible Home panel:

   ```json
   {"id":"wpf.Ui.Home.OpenSettingWindow","arguments":{"target":"<token from Ui.Targets>","effects":[]}}
   ```

3. This returns an unverified ticket. Compare it with `wpf.Ui.LastRun`.
   `scheduled` means queued; `command-returned` only says ICommand.Execute
   returned. A dialog may still be awaiting input, or an async operation
   may fail. `unavailable` means dispatch failed. Check the actual result
   via the relevant settings or the native UI. A new request supersedes
   the last ticket. Refresh targets after changing views; the command,
   enabled state and instance are rechecked on the WPF dispatcher.

The `ui,dialogs` combination alone does **not** grant all 65 routes.
Add only the required groups, listed per action in the offline
`python Agent/audit.py --json` → `mountedUiRoutes`:

* `links`: open the application's own external links, never a caller URL.
* `files`: native file pickers, folders and file operations. `profiles`
  additionally allows access to the normal save/load dialogs. A full
  profile can indirectly start devices, listeners and Buddy content, so
  selecting a slot or importing requires `devices,network,buddy` too.
  These commands are **not** restricted to the safe appearance subset
  of the headless preset mode. Native confirmation flows remain in place.
* `devices`: actions that can affect input or tracking.
* `network`: network settings and requests. `updates`: update decisions
  and checks. Checking for updates also requires `network`.
* `buddy`: manage Buddy settings/logs and, with `files`, reload local
  content or open a log file. Reloading may run installed content; only
  opt in if you trust those Buddies.

The isolated host tests two real command owners without a WPF visual
tree, not every interactive flow. A listed selector does not guarantee
the corresponding view is mounted or available in this edition.

### Three local-only confirmation requests

**Leave these off in unattended launches.** Each needs its own additional
`VMM_WPF_EDIT` opt-in, plus `ui,dialogs` and the other groups in its row.
Even if the catalog lists one of these commands, `Ui.Targets` will not
offer it without the loaded, enabled WPF button in its original visible
window. There is no MCP action or parameter that accepts a prompt. The
target and effects arguments only identify which prompt to request.

| MCP request | Exact additional effects array | Local decision and effect |
| --- | --- | --- |
| `wpf.Ui.BuddyItem.CopyLogMessage` | `["buddy","clipboard-logs"]` | Asks before copying a fatal error or the developer log to the system clipboard. Other apps can read it. Never returns log text. |
| `wpf.Ui.SettingIo.ToggleSkipLocalVrmLicenseCheck` | `["license-preferences"]` | Opens the native prompt about showing or skipping license checks on local VRM loads. Does not accept a license or load an avatar. The existing preference is read-only over MCP. |
| `wpf.Ui.Home.ResetToDefault` | `["files","profiles","devices","erase-restart"]` | Opens the native reset prompt. **Affirming deletes autosave and preferences, closes WPF and restarts the player.** Defaults may start devices. |

Clipboard requests show a new local prompt because the original button has
none. The default selection is Cancel. The same button and log state must
still match after approval. `Ui.LastRun` may show `awaiting-local-decision`
or `declined-or-stale`. The other two existing commands already ask for
confirmation; `requested-local-decision` means they were invoked, **not**
that the user agreed. All three are unverified. The isolated tests check
independent flags and refusal without live controls; they never send input
to dialogs, access the clipboard, modify preferences or restart VMM.

### Additional category resets

`VMM_WPF_EDIT=resets,dialogs` adds
`wpf.ExternalTracker.ResetFaceSwitchSetting` with `{"confirm":true}`.
It also resets the tracking-lost expression. Add `devices` and pass
`{"confirm":true,"allowDevices":true}` for
`wpf.Motion.ResetFaceBasicSetting`,
`wpf.Motion.ResetWebCameraHighPowerModeSettings` or
`wpf.Gamepad.ResetGamepadSetting`. Defaults can **start camera,
microphone or gamepad input**. The high-power reset also restores
external Perfect Sync. `wpf.ExternalTracker.ResetExternalTrackerSettings`
additionally requires the `network` group and `"allowNetwork":true`;
it clears calibration and target settings but preserves face switches.

These five operations use the native models, not mounted view controls.
The flags never replace the local user's decision. Read
`wpf.Agent.LastApproval` for the ticket's result: a stale category,
a canceled dialog or a readback mismatch cannot report success.
Verification compares all affected model fields, not the device state.
