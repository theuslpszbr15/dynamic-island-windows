# Signs publish\SHA256SUMS.txt with the release key (kept only on the maintainer's PC, encrypted with Windows DPAPI)
# and writes publish\SHA256SUMS.sig. The island only installs updates whose hashes come from a file signed by this key.
param([string]$Sums = "$PSScriptRoot\..\publish\SHA256SUMS.txt")
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$keyFile = "$env:APPDATA\DynamicIsland-dev\release-key.bin"
if (-not (Test-Path $keyFile)) { throw "Sem a chave de release em $keyFile" }
$pkcs8 = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyFile), [Text.Encoding]::UTF8.GetBytes('DynamicIsland.Release'), 'CurrentUser')
$ec = [Security.Cryptography.ECDsa]::Create()
try {
    $read = 0
    $ec.ImportPkcs8PrivateKey($pkcs8, [ref]$read)
    $data = [IO.File]::ReadAllBytes((Resolve-Path $Sums))
    $signature = $ec.SignData($data, [Security.Cryptography.HashAlgorithmName]::SHA256)
    $out = [IO.Path]::ChangeExtension((Resolve-Path $Sums).Path, '.sig')
    [IO.File]::WriteAllText($out, [Convert]::ToBase64String($signature))
    "assinado: $out"
} finally { $ec.Dispose(); [Array]::Clear($pkcs8, 0, $pkcs8.Length) }
