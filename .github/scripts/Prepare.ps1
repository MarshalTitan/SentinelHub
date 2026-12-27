$ErrorActionPreference = 'Stop'
$dest = "$env:AppData\XIVLauncher\addon\Hooks\dev"
New-Item -ItemType Directory -Path $dest -Force | Out-Null
$zip = Join-Path $env:RUNNER_TEMP 'dalamud-latest.zip'
Invoke-WebRequest -MaximumRetryCount 4 -RetryIntervalSec 6 -Uri 'https://raw.githubusercontent.com/goatcorp/dalamud-distrib/def51a4c46309bc091803ca4b83df5154387699c/latest.zip' -OutFile $zip
if ((Get-FileHash $zip -Algorithm SHA256).Hash -ne 'e91ca4fc52599221dd754f54c9c965b17ca8329479047b7da75f44082cdcea96') { throw 'Dalamud reference archive mismatch' }
Expand-Archive -LiteralPath $zip -DestinationPath $dest -Force
New-Item -ItemType Directory -Path '.packages' -Force | Out-Null
$hashes = @{
 'MarshalTitan.SentinelCore.0.11.0.1.nupkg' = 'cc0d93631484967e95d681c29dd6b1d573f39f2e290a5ab6b647ad6aa935005a'
 'MarshalTitan.SentinelCore.UI.0.11.0.1.nupkg' = '497029ddbfb40466f400dae10feb8dd9f7eee17546b629d66c6b2f089f72b706'
}
foreach ($name in $hashes.Keys) {
 $path = Join-Path '.packages' $name
 Invoke-WebRequest -MaximumRetryCount 4 -RetryIntervalSec 6 -Uri "https://github.com/MarshalTitan/SentinelCore/releases/download/v0.11.0.1/$name" -OutFile $path
 if ((Get-FileHash $path -Algorithm SHA256).Hash.ToLowerInvariant() -ne $hashes[$name]) { throw 'Core package hash mismatch' }
}
$font = Join-Path $env:RUNNER_TEMP 'FontAwesomeFreeSolid.otf'
Invoke-WebRequest -MaximumRetryCount 4 -RetryIntervalSec 6 -Uri 'https://raw.githubusercontent.com/goatcorp/DalamudAssets/a26502fb3320b852c3f35c40770f945a8c9f3c50/UIRes/FontAwesomeFreeSolid.otf' -OutFile $font
if ((Get-FileHash $font -Algorithm SHA256).Hash.ToLowerInvariant() -ne '72c42629cf97c33c19dd910185ea6aa95f34f27fb95f84ed15fe74359f910aaa') { throw 'Icon fixture hash mismatch' }
"DALAMUD_ICON_FONT=$font" | Out-File $env:GITHUB_ENV -Append -Encoding utf8
