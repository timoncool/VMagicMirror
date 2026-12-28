# Connected speech (optional)

Launch a player built from this fork with `--avatar-speech` to enable a causal five-vowel envelope for the existing OVR audio path. The switch takes precedence over `--soft-visemes`. Without either switch the original method is used. No speech recognition, language model, new audio device access or network calls. External face inputs and VRM emotion shapes remain independent.

For the Windows 5.4.0 player, use a **separate local copy** with BepInEx 5 x64. From the repository root:

```powershell
dotnet build Agent/speech-plugin -c Release "-p:PlayerDir=$PlayerDir"
Copy-Item Agent/speech-plugin/bin/Release/netstandard2.1/VMagicMirror.ConnectedSpeech.dll "$PlayerDir/BepInEx/plugins/"
& "$PlayerDir/VMagicMirror.exe" --avatar-speech
```

## Conversational idle

With `--avatar-speech`, voice motion enabled and face tracking off, both the fork and the Windows adapter use the same C# timing rule. Use `--stock-voice-idle` in addition to keep the original movement timing without changing lip sync. The adapter skips a player that already implements connected speech.

VMM still chooses the targets and controls the transition between speech and rest. The adapter never extends the switch timer. Once fully in speech, the first active vowel primes the detector. On a subsequent vowel onset, a target already due within half the minimum interval can arrive early, but never before the minimum interval has elapsed. The next timer gets the borrowed whole frames back. Neither silence nor switching speech state requests a movement. This is a timing heuristic, not stress or word recognition. Random targets still come from VMM; runs are not deterministic without a test seed.

The earlier experimental audio-to-pose mixer is excluded from the adapter DLL. The timing code does not write transforms or add audio capture, inference or network dependencies.

`dotnet run --project Agent/vowels -c Release` exercises onset and release, isolated noise, repeated starts and stops, invalid input, minimum spacing and frequency drift at 30/60/120 Hz. These are regression tests, not a naturalness score.
