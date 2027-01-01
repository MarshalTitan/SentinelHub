$ErrorActionPreference = 'Stop'
$dest = "$env:AppData\XIVLauncher\addon\Hooks\dev"
New-Item -ItemType Directory -Path $dest -Force | Out-Null
$zip = Join-Path $env:RUNNER_TEMP 'dalamud-latest.zip'
Invoke-WebRequest -MaximumRetryCount 4 -RetryIntervalSec 6 -Uri 'https://raw.githubusercontent.com/goatcorp/dalamud-distrib/def51a4c46309bc091803ca4b83df5154387699c/latest.zip' -OutFile $zip
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne 'e91ca4fc52599221dd754f54c9c965b17ca8329479047b7da75f44082cdcea96') { throw 'Dalamud reference archive mismatch' }
Expand-Archive -LiteralPath $zip -DestinationPath $dest -Force
New-Item -ItemType Directory -Path '.packages' -Force | Out-Null
$hashes = @{
 'MarshalTitan.SentinelCore.0.13.0.5.nupkg' = '5a8ca9f3b140c4fabdd6d21f58b9d1219eac783db111a28dca621b07c819f202'
 'MarshalTitan.SentinelCore.UI.0.13.0.5.nupkg' = 'd825273280dc75333c6449898d4d253ed0037faf30ab4fcdb8d73491046d89ef'
}
foreach ($name in $hashes.Keys) {
 $path = Join-Path '.packages' $name
 Invoke-WebRequest -MaximumRetryCount 4 -RetryIntervalSec 6 -Uri "https://github.com/MarshalTitan/SentinelCore/releases/download/v0.13.0.5/$name" -OutFile $path
 if ((Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hashes[$name]) { throw 'Core package hash mismatch' }
}
$font = Join-Path $env:RUNNER_TEMP 'FontAwesomeFreeSolid.otf'
Invoke-WebRequest -MaximumRetryCount 4 -RetryIntervalSec 6 -Uri 'https://raw.githubusercontent.com/goatcorp/DalamudAssets/a26502fb3320b852c3f35c40770f945a8c9f3c50/UIRes/FontAwesomeFreeSolid.otf' -OutFile $font
if ((Get-FileHash $font -Algorithm SHA256).Hash.ToLowerInvariant() -ne '72c42629cf97c33c19dd910185ea6aa95f34f27fb95f84ed15fe74359f910aaa') { throw 'Icon fixture hash mismatch' }
"DALAMUD_ICON_FONT=$font" | Out-File $env:GITHUB_ENV -Append -Encoding utf8
