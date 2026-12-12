$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '../../Utilities/Quest')
$forbidden = 'https?://|\b(System\.Net|System\.Web|HttpClient|HttpRequestMessage|HttpWebRequest|WebClient|WebSocket|TcpClient|UdpClient|Socket|TelemetryClient)\b'
$matchesFound = Get-ChildItem -LiteralPath $root -Recurse -File -Filter '*.cs' |
    Select-String -Pattern $forbidden
if ($matchesFound) {
    foreach ($match in $matchesFound) {
        Write-Host "$($match.Filename):$($match.LineNumber)"
    }
    throw 'Quest Convenience declares a network API or endpoint. Keep this feature local.'
}
Write-Host 'Quest Convenience source has no network API or endpoint declarations.'
