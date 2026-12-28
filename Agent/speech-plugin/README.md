# Connected speech (optional)

Launch a player built from this fork with `--avatar-speech` to enable a causal five-vowel envelope for the existing OVR audio path. The switch takes precedence over `--soft-visemes`. Without either switch the original method is used. No speech recognition, language model, new audio device access or network calls. External face inputs and VRM emotion shapes remain independent.

For the Windows 5.4.0 player, use a **separate local copy** with BepInEx 5 x64. From the repository root:

```powershell
dotnet build Agent/speech-plugin -c Release "-p:PlayerDir=$PlayerDir"
Copy-Item Agent/speech-plugin/bin/Release/netstandard2.1/VMagicMirror.ConnectedSpeech.dll "$PlayerDir/BepInEx/plugins/"
& "$PlayerDir/VMagicMirror.exe" --avatar-speech
```

The adapter changes only the recording lip-sync source after the original update. It does not patch players with the native implementation. Run without the switch to disable. No runtime dependency on the agent transport.

`dotnet run --project Agent/vowels -c Release` checks continuous speech at 30/60/120 Hz, bilabial closure, recovery, silence, invalid values and state reset. This tests response to OVR probabilities, not phoneme recognition accuracy.
