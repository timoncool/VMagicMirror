param(
    [Parameter(Mandatory)][string] $ManagedDir,
    [Parameter(Mandatory)][string] $Replay
)
$ErrorActionPreference = 'Stop'
$ManagedDir = (Resolve-Path -LiteralPath $ManagedDir).Path
$Replay = (Resolve-Path -LiteralPath $Replay).Path
$work = New-Item -ItemType Directory -Path (Join-Path $env:TEMP ("vmm-head-" + (New-Guid)))
$source = Join-Path $PSScriptRoot '../../VMagicMirror/Assets'
$tasks = Join-Path $source 'Baku/VMagicMirror/Scripts/MediaPipeTracker/Tasks'
$sdk = dotnet --list-sdks | Where-Object { $_ -match '^8\.' } | Select-Object -Last 1
if ($sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'Install .NET SDK 8 for the offline harness.' }
$compiler = Join-Path $Matches[2] "$($Matches[1])/Roslyn/bincore/csc.dll"
$libs = Get-ChildItem -LiteralPath $ManagedDir -Filter '*.dll' | ForEach-Object { "-r:$($_.FullName)" }
# Source versions intentionally override the corresponding types in Assembly-CSharp.
dotnet $compiler -nologo -noconfig -nostdlib -target:exe -optimize+ -nowarn:0436 -out:"$work/Replay.dll" $libs `
    "$tasks/HandTaskV2.cs" "$tasks/HandAndFaceLandmarkTaskV2.cs" "$tasks/HolisticLandmarkerResultExtensions.cs" `
    "$tasks/HolisticHeadRecovery.cs" "$source/MediaPipeAddon/HolisticFacePoseEstimator/HolisticFacePoseEstimator.cs" `
    "$PSScriptRoot/HeadReplay.cs"
if ($LASTEXITCODE) { throw 'C# compilation failed.' }
'{"runtimeOptions":{"tfm":"net8.0","framework":{"name":"Microsoft.NETCore.App","version":"8.0.0"}}}' |
    Set-Content -Encoding utf8NoBOM -LiteralPath "$work/Replay.runtimeconfig.json"
dotnet "$work/Replay.dll" $ManagedDir $Replay
if ($LASTEXITCODE) { throw 'C# replay failed.' }
