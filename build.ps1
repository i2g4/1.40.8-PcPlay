param(
  [string]$Game = $env:BEATSABER_DIR,
  [string]$Out = (Join-Path $PSScriptRoot "bin\PcPlay.dll")
)
$ErrorActionPreference = "Stop"
if (-not $Game -or -not (Test-Path (Join-Path $Game "Beat Saber_Data\Managed"))) {
  throw "Point -Game (or the BEATSABER_DIR environment variable) at a modded Beat Saber 1.40.8 folder, e.g. .\build.ps1 -Game 'D:\BSManager\BSInstances\1.40.8'"
}
$csc = Join-Path $env:WINDIR "Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$managed = Join-Path $Game "Beat Saber_Data\Managed"
New-Item -ItemType Directory -Force (Split-Path $Out -Parent) | Out-Null

$managedRefs = @(
  "mscorlib", "System", "System.Core", "System.Xml", "System.Xml.Linq", "netstandard",
  "UnityEngine", "UnityEngine.CoreModule", "UnityEngine.InputLegacyModule", "UnityEngine.VRModule",
  "UnityEngine.XRModule", "UnityEngine.JSONSerializeModule", "UnityEngine.PhysicsModule", "Unity.InputSystem",
  "UnityEngine.IMGUIModule", "UnityEngine.TextRenderingModule", "UnityEngine.UIModule", "UnityEngine.UI", "Unity.TextMeshPro",
  "Main", "HMLib", "HMUI", "SegmentedControl", "Interactable", "VRUI", "VRUI.Interfaces", "BeatSaber.ViewSystem", "DataModels", "GameplayCore", "BeatmapCore", "SaberTrail",
  "BGLib.UnityExtension", "BGLib.AppFlow", "Zenject", "Zenject-usage", "IPA.Loader"
) | ForEach-Object { Join-Path $managed "$_.dll" }
$refs = $managedRefs + @(
  (Join-Path $Game "Libs\0Harmony.dll"),
  (Join-Path $Game "Plugins\SiraUtil.dll"),
  (Join-Path $Game "Plugins\BSML.dll"))

$cscArgs = @("/nologo", "/target:library", "/optimize+", "/nostdlib+", "/noconfig", "/warn:4", "/out:$Out",
  "/resource:$(Join-Path $PSScriptRoot 'manifest.json'),PcPlay.manifest.json",
  "/resource:$(Join-Path $PSScriptRoot 'settings.bsml'),PcPlay.settings.bsml",
  "/resource:$(Join-Path $PSScriptRoot 'gameplay.bsml'),PcPlay.gameplay.bsml")
$cscArgs += $refs | ForEach-Object { "/reference:$_" }
$cscArgs += (Get-ChildItem $PSScriptRoot -Filter *.cs | ForEach-Object { $_.FullName })

& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "Build failed (csc exit $LASTEXITCODE)" }
Write-Output "Built $Out"
