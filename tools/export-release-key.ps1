# Exports the release signing key as a password-protected PKCS#8 file for an offline backup.
# The key on disk is DPAPI-bound to this Windows user and PC: without this backup, losing the PC means losing the
# ability to sign updates. Keep the file and the password apart (e.g. a USB stick in a drawer + a password manager).
#
#   pwsh tools\export-release-key.ps1 -Out E:\dynamic-island-release-key.p8
#
# Restoring on a new PC: ECDsa.ImportFromEncryptedPem(file, password), then save ExportPkcs8PrivateKey() with DPAPI
# (CurrentUser, entropy "DynamicIsland.Release") to %APPDATA%\DynamicIsland-dev\release-key.bin.
param([Parameter(Mandatory)][string]$Out)
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Security
$keyFile = "$env:APPDATA\DynamicIsland-dev\release-key.bin"
if (-not (Test-Path $keyFile)) { throw "Sem a chave de release em $keyFile" }
$password = Read-Host 'Senha do backup (forte, guarde fora do PC)' -AsSecureString
$again = Read-Host 'Repita a senha' -AsSecureString
$plain = ConvertFrom-SecureString $password -AsPlainText
if ($plain -ne (ConvertFrom-SecureString $again -AsPlainText)) { throw 'As senhas não batem.' }
if ($plain.Length -lt 12) { throw 'Use pelo menos 12 caracteres.' }
$pkcs8 = [Security.Cryptography.ProtectedData]::Unprotect([IO.File]::ReadAllBytes($keyFile), [Text.Encoding]::UTF8.GetBytes('DynamicIsland.Release'), 'CurrentUser')
$ec = [Security.Cryptography.ECDsa]::Create()
try {
    $read = 0
    $ec.ImportPkcs8PrivateKey($pkcs8, [ref]$read)
    $params = [Security.Cryptography.PbeParameters]::new([Security.Cryptography.PbeEncryptionAlgorithm]::Aes256Cbc, [Security.Cryptography.HashAlgorithmName]::SHA256, 600000)
    $pem = $ec.ExportEncryptedPkcs8PrivateKeyPem($plain, $params)
    [IO.File]::WriteAllText($Out, $pem)
    "backup salvo em $Out (cifrado com a senha; a chave pública continua em release-key.pub)"
} finally { $ec.Dispose(); [Array]::Clear($pkcs8, 0, $pkcs8.Length); $plain = $null }
