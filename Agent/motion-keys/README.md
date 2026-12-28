# Two banks of Word to Motion shortcuts

Start with `--avatar-keys`, then select **Word to Motion → numeric keys**. The first ten entries use 0–9 as in upstream; Shift + 0–9 addresses entries 10–19 (zero-based). Both number-row and NumPad digit events work; some keyboard layouts send navigation codes for Shift + NumPad, so use the number row for page two. Unassigned slots do nothing. The other input modes are unchanged. The original key source is used without this switch.

The bindings follow the order in the native panel. For expressions you want to combine with speech, enable **Prefer lip sync**, use finite durations and put an empty expression with a short duration at 0 to clear early. A VRM expression containing a baked-in jaw opening will still move the mouth while silent. Use smile shapes that keep lip contact instead of combining Happy with vowel weights on the model side.

For a source build the switch works directly. For the stock Windows 5.4.0 managed build use the same separate local player and BepInEx 5 x64 setup as [the player adapter](../player-plugin/README.md). From the repository root:

```powershell
dotnet build Agent/motion-keys -c Release "-p:PlayerDir=$player"
if ($LASTEXITCODE) { throw 'Adapter build failed' }
Copy-Item Agent/motion-keys/bin/Release/netstandard2.1/VMagicMirror.MotionKeys.dll "$player/BepInEx/plugins/"
& "$player/VMagicMirror.exe" --avatar-keys --avatar-speech
```

The speech switch uses the separate [speech adapter](../speech-plugin/README.md). Neither option enables the MCP server. No global shortcuts are registered and no key history is saved. The adapter subscribes to the existing VMM event stream, using the original activation flag and presenter lifetime. The normal preview guard and throttle still apply.
