# Builds the mod and produces the Thunderstore upload zip in .\dist
#
# Usage (PowerShell, in this folder):
#   .\build.ps1
#   .\build.ps1 -GameDir "D:\SteamLibrary\steamapps\common\White Knuckle" -BepInExDir "C:\Users\you\AppData\Roaming\r2modmanPlus-local\WhiteKnuckle\profiles\Default\BepInEx"

param(
    [string]$GameDir = "C:\Program Files (x86)\Steam\steamapps\common\White Knuckle",
    [string]$BepInExDir = ""
)

$ErrorActionPreference = "Stop"
Set-Location $PSScriptRoot
$Name = "AccessibleAutoAwakening"

if ($BepInExDir -eq "") {
    $BepInExDir = Join-Path $GameDir "BepInEx"
    if (-not (Test-Path (Join-Path $BepInExDir "core\BepInEx.dll"))) {
        $BepInExDir = Join-Path $env:APPDATA "Thunderstore Mod Manager\DataFolder\WhiteKnuckle\profiles\Default\BepInEx"
    }
}

foreach ($f in @(
    (Join-Path $GameDir "White Knuckle_Data\Managed\Assembly-CSharp.dll"),
    (Join-Path $GameDir "White Knuckle_Data\Managed\ALINE.dll"),
    (Join-Path $BepInExDir "core\BepInEx.dll"),
    (Join-Path $BepInExDir "core\0Harmony.dll"))) {
    if (-not (Test-Path $f)) { throw "Not found: $f  (check -GameDir / -BepInExDir)" }
}

dotnet build "$Name.csproj" -c Release "-p:GameDir=$GameDir" "-p:BepInExDir=$BepInExDir"
if ($LASTEXITCODE -ne 0) { throw "Build failed" }

$manifest = Get-Content thunderstore\manifest.json -Raw | ConvertFrom-Json
$stage = Join-Path $PSScriptRoot "dist\stage"
Remove-Item -Recurse -Force $stage -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $stage | Out-Null

Copy-Item thunderstore\* $stage
Copy-Item "bin\Release\netstandard2.1\$Name.dll" $stage
if (-not (Test-Path (Join-Path $stage "icon.png"))) {
    Write-Warning "thunderstore\icon.png is missing (Thunderstore needs a 256x256 PNG)."
}

$zip = Join-Path $PSScriptRoot ("dist\" + $manifest.name + "-" + $manifest.version_number + ".zip")
Remove-Item $zip -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $stage "*") -DestinationPath $zip

Write-Host ""
Write-Host "Thunderstore package: $zip" -ForegroundColor Green
Write-Host "For a quick local test, copy $Name.dll into <profile>\BepInEx\plugins\"
