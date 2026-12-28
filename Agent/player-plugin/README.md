# Optional adapter for the Windows 5.4.0 player

Use this instead of rebuilding Unity when you have the compatible Windows
x64 Mono distribution. It reuses the fork's [AvatarAgent](../../VMagicMirror/Assets/Baku/VMagicMirror/Scripts/AvatarAgent)
sources and the existing scene's IPC dispatcher, Zenject, animation players
and IK targets. It does **not** replace Final IK, install the tracking changes,
or add WPF settings support to the original configuration panel.

## Build and run

1. Use a separate local copy of your own VMagicMirror 5.4.0 installation
   with [BepInEx 5.4.23.5 x64](https://github.com/BepInEx/BepInEx/releases/tag/v5.4.23.5)
   installed in that copy, and a .NET SDK. Keep the original installation intact.
   The adapter checks the managed module ID
   `fe624d10-4f20-4741-a1ca-1f8e420e2f86`; another build, even if also called
   5.4.0, is not assumed compatible. Do not use with a source-built player that
   already includes the agent.
2. From the repository root in PowerShell, while the copy is closed:

   ```powershell
   $player = 'C:\path\to\your\VMagicMirror-copy'
   dotnet build Agent/player-plugin -c Release "-p:PlayerDir=$player"
   if ($LASTEXITCODE) { throw 'Adapter build failed' }
   New-Item -ItemType Directory -Force "$player/BepInEx/plugins" | Out-Null
   Copy-Item -LiteralPath 'Agent/player-plugin/bin/Release/netstandard2.1/VMagicMirror.AvatarAgent.dll' -Destination "$player/BepInEx/plugins"
   ```

   Do not copy the test harness or any managed dependencies. The player and
   loader supply all referenced DLLs. This repository does not bundle them.
3. Start the copy with `--avatar-agent-inspect` for read-only inspection.
   Without an opt-in argument this plugin installs no hooks or listener.
   Use `--avatar-agent` for normal control. See [MCP setup](../README.md)
   for the client, ports, and the separate privileged full mode. Loopback
   does not authenticate local callers. Do not use on an untrusted machine.
   The plugin does not isolate VMM settings: a separate copy can still
   load the same normal profile and start devices configured in that profile.
4. Verify `avatar_status` and `vmm_catalog` with `{"backend":"unity"}`.
   A loaded character is required for pose, expressions and motions.
   To disable, close that copy and restart without any avatar-agent flags.
   For the separate WPF backend, use the [fork's configuration panel](../../WPF/AgentHost/README.md).

## Scope of the integration check

We tested a private local copy with unchanged Unity player binaries and
stock IK. A separate test-only harness redirected the profile and disabled
physical input, capture, external trackers and WPF startup in the lab's managed
code, then loaded the bundled CC0 fixture in Unity batch mode. The plugin
itself was built against the original, unmodified player assemblies.

* Rust stdio → local listener → real scene: all 19 tool routes exercised.
  Normal mode exposed 64 read, 62 write and 3 invoke capabilities among
  214 IDs; inspect exposed 64 read and zero mutations. Counts overlap.
* An independent scene probe observed virtual camera FOV 40 → 53 → 41 → 51 → 40
  and the device visibility model switching off and on. The left IK target
  reached the requested position and was released. Skeleton samples during
  the built-in Wave showed the right hand rising from 0.677 to 1.018.
* These are state and transform checks, not image comparisons. We did not
  exercise the privileged full profile on real devices or verify every
  expression, finger, tracker, or on-screen control. The headless WPF tests
  use a separate test host. See [the coverage audit](../README.md#scope-and-known-gaps).
