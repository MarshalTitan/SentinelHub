$ErrorActionPreference = 'Stop'
New-Item -ItemType Directory -Path '.fixtures' -Force | Out-Null
Invoke-WebRequest 'https://raw.githubusercontent.com/MarshalTitan/SentinelHUD/bcc21e44c83fac60c14b1318eddc0a58d7ab4bf9/src/SentinelHUD.Core/QuestConvenienceHandoff.cs' -OutFile '.fixtures/QuestConvenienceHandoff.cs'
$baseline = '758068f68a76d72660fb6e2740f22d592130fdd7'
$acceptedFiles = @('QuestConvenienceService','CutsceneSkipConfirmationPolicy','QuestRewardSelectionPolicy')
$expectedRoot = Join-Path $env:RUNNER_TEMP "hub-quest-baseline-$([Guid]::NewGuid().ToString('N'))"
$expectedQuest = Join-Path $expectedRoot 'Utilities/Quest'
$patchSource = (Get-Content '.github/fixtures/quest-manual-confirmation.patch' -Raw).Replace("`r`n","`n")
$reviewedPatch = Join-Path $expectedRoot 'quest-manual-confirmation.patch'
New-Item -ItemType Directory -Path $expectedQuest -Force | Out-Null
[IO.File]::WriteAllText($reviewedPatch, $patchSource)
foreach ($name in $acceptedFiles) {
 $sourcePath = if ($name -eq 'QuestConvenienceService') { 'src/SentinelHUD/Services' } else { 'src/SentinelHUD.Core' }
 $target = Join-Path $expectedQuest "$name.cs"
 Invoke-WebRequest "https://raw.githubusercontent.com/MarshalTitan/SentinelHUD/$baseline/$sourcePath/$name.cs" -OutFile $target
 $expected = (Get-Content $target -Raw).Replace("`r`n","`n")
 if ($name -eq 'QuestConvenienceService') {
  $expected = $expected.Replace("using SentinelHUD.Core;`n",'').Replace('namespace SentinelHUD.Services;','namespace SentinelHub.Utilities.Quest;').Replace('ConvenienceConfiguration','QuestConvenienceOptions')
 } else { $expected = $expected.Replace('namespace SentinelHUD.Core;','namespace SentinelHub.Utilities.Quest;') }
 [IO.File]::WriteAllText($target, $expected)
}

# Keep the pinned native baseline and apply only the reviewed confirmation preference changes.
Push-Location -LiteralPath $expectedRoot
try {
 git -c core.autocrlf=false apply --whitespace=nowarn $reviewedPatch
 if ($LASTEXITCODE -ne 0) { throw 'The reviewed Quest confirmation changes did not apply to the pinned baseline' }
} finally {
 Pop-Location
}

foreach ($name in $acceptedFiles) {
 $expected = Get-Content (Join-Path $expectedQuest "$name.cs") -Raw
 $actual = (Get-Content "Utilities/Quest/$name.cs" -Raw).Replace("`r`n","`n")
 if ($actual.Trim() -cne $expected.Trim()) { throw "Accepted native/policy source changed unexpectedly: $name" }
}
Write-Host 'PASS pinned Quest source, namespace/config adapter, and reviewed manual confirmation changes.'
