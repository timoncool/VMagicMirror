# Connected speech (optional)

Launch a player built from this fork with `--avatar-speech` to enable a causal five-vowel envelope for the existing OVR audio path. The switch takes precedence over `--soft-visemes`. Without either switch the original method is used. No speech recognition, language model, new audio device access or network calls. External face inputs and VRM emotion shapes remain independent.

For the Windows 5.4.0 player, use a **separate local copy** with BepInEx 5 x64. From the repository root:

```powershell
dotnet build Agent/speech-plugin -c Release "-p:PlayerDir=$PlayerDir"
Copy-Item Agent/speech-plugin/bin/Release/netstandard2.1/VMagicMirror.ConnectedSpeech.dll "$PlayerDir/BepInEx/plugins/"
& "$PlayerDir/VMagicMirror.exe" --avatar-speech
```

The 5.4.0 **adapter** also adds conversational idle to microphone-only mode. Its body layer runs when VMM's voice-based motion is enabled and face tracking is off. Pass `--stock-voice-idle` alongside `--avatar-speech` to keep the vowel envelope but use the original motion. Without `--avatar-speech` the adapter is inactive. It does not patch players with the native envelope. No dependency on the agent transport.

The adapter reads the same gain-adjusted 48 kHz PCM buffers as OVR. It holds no audio history beyond scalar filter state and does not open devices, record or send samples. Short and long energy estimates, rhythmic density, band changes and the previous OVR frame control sparse accents, turns and slower posture changes. These are tuned heuristics, not language or emotion recognition. The offsets are applied once after VRM pose transfer on the original humanoid spine, optional shoulders, optional neck and head. No hand or finger keys are written. No model-specific bone indices or motion clips are used.

`dotnet run --project Agent/vowels -c Release` checks continuous speech at 30/60/120 Hz, bilabial closure, recovery, silence, invalid values, state reset, mono/stereo and chunk equivalence, the OVR activity gate and the eight motion channels. This tests response to OVR probabilities, not phoneme recognition accuracy.
