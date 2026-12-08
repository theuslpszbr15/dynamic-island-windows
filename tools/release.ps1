# Publishes a release from the maintainer's PC (the only place the release keys live):
# builds and tests everything, writes SHA256SUMS.txt, signs it (SHA256SUMS.sig, the key the island trusts),
# checks the signature against the public key inside Services/Updater.cs, uploads, then downloads the published
# files back and checks GitHub's digests and the signature again.
#
#   pwsh tools\release.ps1 -Notes notas.md            # builds, publishes and verifies
#   pwsh tools\release.ps1 -Notes notas.md -DryRun    # everything except git push and the release
#
# The notes must carry "versionCode: N" (the island and the Android app read it).
param(
    [Parameter(Mandatory)][string]$Notes,
    [string]$Title,
    [string]$GhUser = 'theuslpszbr15',
    [switch]$DryRun
)
$ErrorActionPreference = 'Stop'
$root = Resolve-Path "$PSScriptRoot\.."
Set-Location $root
$repo = 'theuslpszbr15/dynamic-island-windows'

function Step($text) { Write-Host "`n== $text" -ForegroundColor Cyan }
function Fail($text) { throw "release: $text" }

$version = [regex]::Match((Get-Content DynamicIsland.csproj -Raw), '<Version>([0-9.]+)</Version>').Groups[1].Value
$gradle = Get-Content android\app\build.gradle.kts -Raw
$code = [regex]::Match($gradle, 'versionCode\s*=\s*(\d+)').Groups[1].Value
$apkName = [regex]::Match($gradle, 'versionName\s*=\s*"([^"]+)"').Groups[1].Value
if (-not $version -or -not $code) { Fail 'versão não encontrada no csproj ou no build.gradle.kts' }
$tag = "v$version"
if (-not (Test-Path $Notes)) { Fail "notas não encontradas: $Notes" }
$body = Get-Content $Notes -Raw
if ($body -notmatch "versionCode:\s*$code\b") { Fail "as notas precisam ter 'versionCode: $code'" }
if (-not $Title) { $Title = ($body -split "`n" | Where-Object { $_ -match '^#+\s' } | Select-Object -First 1) -replace '^#+\s*', '' }
if (-not $Title) { $Title = $tag }
Write-Host "PC $version · Android $apkName ($code) · $tag" -ForegroundColor Green

Step 'conferências'
if (git status --porcelain) { Fail 'há mudanças não commitadas' }
if (git tag -l $tag) { Fail "a tag $tag já existe" }
if (-not (Test-Path android\keystore.properties)) { Fail 'android\keystore.properties não existe: o APK sairia com a chave de debug' }
if (-not (Test-Path "$env:APPDATA\DynamicIsland-dev\release-key.bin")) { Fail 'chave de release do PC não encontrada' }

Step 'testes do PC (Release)'
Remove-Item obj\*_wpftmp*, *_wpftmp.csproj -Recurse -ErrorAction SilentlyContinue
dotnet test tests\DynamicIsland.Tests\DynamicIsland.Tests.csproj -c Release --nologo -v q
if ($LASTEXITCODE) { Fail 'testes do PC falharam' }

Step 'Android: testes e APK assinado'
if (-not $env:JAVA_HOME) { $env:JAVA_HOME = (Get-ChildItem 'C:\Program Files\Eclipse Adoptium' -Directory | Sort-Object Name -Descending | Select-Object -First 1).FullName }
Push-Location android
try {
    .\gradlew.bat testReleaseUnitTest assembleRelease -q
    if ($LASTEXITCODE) { Fail 'build ou testes do Android falharam' }
} finally { Pop-Location }

Step 'executáveis'
$out = Join-Path $env:TEMP "di-release-$version"
Remove-Item $out -Recurse -Force -ErrorAction SilentlyContinue
foreach ($kind in 'full', 'leve') {
    Remove-Item obj\*_wpftmp*, *_wpftmp.csproj -Recurse -ErrorAction SilentlyContinue
    $flags = if ($kind -eq 'full') { @('--self-contained', '-p:IncludeNativeLibrariesForSelfExtract=true', '-p:EnableCompressionInSingleFile=true') } else { @('--no-self-contained') }
    dotnet publish DynamicIsland.csproj -c Release -r win-x64 @flags -p:PublishSingleFile=true -p:DebugType=none -o "$out\$kind" --nologo -v q
    if ($LASTEXITCODE) { Fail "publish $kind falhou" }
}
New-Item -ItemType Directory publish -Force | Out-Null
Copy-Item "$out\full\DynamicIsland.exe" publish\DynamicIsland.exe -Force
Copy-Item "$out\leve\DynamicIsland.exe" publish\DynamicIsland-Leve.exe -Force
Copy-Item android\app\build\outputs\apk\release\app-release.apk publish\DynamicIsland-Android.apk -Force
$files = 'DynamicIsland.exe', 'DynamicIsland-Leve.exe', 'DynamicIsland-Android.apk'
foreach ($f in $files) {
    $item = Get-Item "publish\$f"
    if ($item.Length -lt 1MB) { Fail "$f vazio" }
    Write-Host ("{0,-28} {1,7:N1} MB" -f $f, ($item.Length / 1MB))
}
$built = (Get-Item publish\DynamicIsland.exe).VersionInfo.ProductVersion
if (-not $built.StartsWith("$version+") -and $built -ne $version) { Fail "o exe diz $built, esperado $version" }

Step 'SHA256SUMS.txt e assinatura'
$hashes = @{}
foreach ($f in $files) { $hashes[$f] = (Get-FileHash "publish\$f" -Algorithm SHA256).Hash.ToLowerInvariant() }
($files | ForEach-Object { "$($hashes[$_]) *$_" }) -join "`n" | Set-Content publish\SHA256SUMS.txt -NoNewline -Encoding ascii
pwsh -NoProfile -File tools\sign-release.ps1
if ($LASTEXITCODE) { Fail 'assinatura falhou' }

# the public key the island trusts, read from the source, so a wrong key on disk is caught before publishing
$publicKey = [regex]::Match((Get-Content Services\Updater.cs -Raw), 'ReleaseKey\s*=\s*"([^"]+)"').Groups[1].Value
function Test-Signature([byte[]]$sums, [string]$sig) {
    $ec = [Security.Cryptography.ECDsa]::Create()
    try {
        $read = 0
        $ec.ImportSubjectPublicKeyInfo([Convert]::FromBase64String($publicKey), [ref]$read)
        return $ec.VerifyData($sums, [Convert]::FromBase64String($sig.Trim()), [Security.Cryptography.HashAlgorithmName]::SHA256)
    } finally { $ec.Dispose() }
}
if (-not (Test-Signature ([IO.File]::ReadAllBytes("$root\publish\SHA256SUMS.txt")) (Get-Content publish\SHA256SUMS.sig -Raw))) {
    Fail 'a assinatura não bate com a chave pública do Updater.cs'
}
Write-Host 'assinatura confere com a chave do Updater.cs' -ForegroundColor Green

if ($DryRun) { Write-Host "`nDryRun: nada foi publicado. Arquivos em publish\" -ForegroundColor Yellow; return }

Step 'publicando'
$previous = (gh auth status --active 2>&1 | Select-String 'account (\S+)').Matches.Groups[1].Value
gh auth switch --user $GhUser | Out-Null
try {
    git push origin main
    if ($LASTEXITCODE) { Fail 'git push falhou' }
    $assets = @($files | ForEach-Object { "publish\$_" }) + 'publish\SHA256SUMS.txt', 'publish\SHA256SUMS.sig'
    gh release create $tag @assets --repo $repo --title $Title --notes-file $Notes
    if ($LASTEXITCODE) { Fail 'gh release create falhou' }

    Step 'conferindo o que foi publicado'
    $release = gh api "repos/$repo/releases/tags/$tag" | ConvertFrom-Json
    foreach ($f in $files) {
        $digest = ($release.assets | Where-Object name -eq $f).digest
        if ($digest -ne "sha256:$($hashes[$f])") { Fail "$f no GitHub tem $digest, esperado sha256:$($hashes[$f])" }
    }
    $base = "https://github.com/$repo/releases/download/$tag"
    $sums = (Invoke-WebRequest "$base/SHA256SUMS.txt" -UseBasicParsing).Content
    if ($sums -is [string]) { $sums = [Text.Encoding]::ASCII.GetBytes($sums) }
    $sig = (Invoke-WebRequest "$base/SHA256SUMS.sig" -UseBasicParsing).Content
    if ($sig -is [byte[]]) { $sig = [Text.Encoding]::ASCII.GetString($sig) }
    if (-not (Test-Signature $sums $sig)) { Fail 'a assinatura publicada não confere' }
    Write-Host "Release $tag publicada e conferida: digests do GitHub e assinatura batem." -ForegroundColor Green
} finally {
    if ($previous -and $previous -ne $GhUser) { gh auth switch --user $previous | Out-Null }
}
