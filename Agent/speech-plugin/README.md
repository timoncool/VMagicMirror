# Connected speech (optional)

Launch a player built from this fork with `--avatar-speech` to enable a causal five-vowel envelope for the existing OVR audio path. The switch takes precedence over `--soft-visemes`. Without either switch the original method is used. No speech recognition, language model, new audio device access or network calls. External face inputs and VRM emotion shapes remain independent.

For the Windows 5.4.0 player, use a **separate local copy** with BepInEx 5 x64. From the repository root:

```powershell
dotnet build Agent/speech-plugin -c Release "-p:PlayerDir=$PlayerDir"
Copy-Item Agent/speech-plugin/bin/Release/netstandard2.1/VMagicMirror.ConnectedSpeech.dll "$PlayerDir/BepInEx/plugins/"
& "$PlayerDir/VMagicMirror.exe" --avatar-speech
```

The Windows 5.4.0 adapter uses the original VMM voice motion. With voice motion on and face tracking off, the adapter keeps the original switch cooldown at least 0.8 seconds while speech is fully active (capped by the configured switch cooldown). This avoids switching to rest mid-phrase for short gaps. The timer is never renewed in silence. It does not modify lip sync timing, set a new pose, rotate any bones or trigger an animation at the end of a phrase. Use `--stock-voice-idle` with `--avatar-speech` for the original switch timing too. A native player with the built-in envelope is not patched.

The earlier experimental audio-to-pose mixer remains available as source for comparisons and is excluded from the adapter DLL. No new audio capture, inference or agent transport dependency.

`dotnet run --project Agent/vowels -c Release` checks connected speech and transition timing at 30/60/120 Hz, short gaps, long pauses, startup, silence and the offline experiment. These are regression tests, not phoneme recognition or naturalness scores.
