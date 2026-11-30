# The tester robots of the Dynamic Island: one window per person, like real users trying the app at the same time.
#   .\tests\robos\robos.ps1                      (all of them, two at a time, then a summary)
#   .\tests\robos\robos.ps1 -Robos ana,bia       (only some)
#   .\tests\robos\robos.ps1 -Lote 5              (all at once: the free Groq plan runs out fast)
# PC robots talk to the real Jarvis brain (Groq key needed) with nothing happening on the PC; Bia taps the phone app's
# screens. Reports go to %TEMP%\di-robos\<date>\ (resumo.md at the end; the folder is also in %TEMP%\di-robos\ultimo.txt).
param(
    [string[]]$Robos = @('ana', 'carlos', 'lucia', 'rafa', 'marcos', 'bia'),
    [int]$Lote = 2,
    [int]$Intervalo = 25,
    [switch]$SemEsperar
)
$ErrorActionPreference = 'Stop'
$Robos = @($Robos -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ })
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$raiz = Split-Path (Split-Path $PSScriptRoot)
$saida = Join-Path $env:TEMP ("di-robos\" + (Get-Date -Format 'yyyy-MM-dd_HHmmss'))
New-Item -ItemType Directory -Force $saida | Out-Null
Set-Content (Join-Path $env:TEMP 'di-robos\ultimo.txt') $saida

if ($Robos | Where-Object { $_ -ne 'bia' }) {
    Write-Host 'compilando os testes...' -ForegroundColor DarkGray
    Get-ChildItem (Join-Path $raiz 'obj') -Filter '*_wpftmp*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    & dotnet build (Join-Path $raiz 'tests\DynamicIsland.Tests\DynamicIsland.Tests.csproj') -v q -nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw 'a compilacao falhou: rode dotnet build tests\DynamicIsland.Tests para ver o erro' }
}

$shell = if (Get-Command pwsh -ErrorAction SilentlyContinue) { 'pwsh' } else { 'powershell' }
$numero = 0
function Abrir([string]$robo) {
    $script:numero++
    Write-Host "abrindo o robo $script:numero ($robo)" -ForegroundColor Cyan
    Start-Process $shell -ArgumentList '-NoExit', '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', "`"$PSScriptRoot\robo.ps1`"", `
        '-Robo', $robo, '-Numero', $script:numero, '-Saida', "`"$saida`""
}
function Esperar([string[]]$quais) {
    while (@($quais | Where-Object { -not (Test-Path (Join-Path $saida "$_.fim.json")) }).Count -gt 0) { Start-Sleep -Seconds 5 }
}
# Bia doesn't use the Groq model: she goes with the first batch
if ($Robos -contains 'bia') { Abrir 'bia' }
$pc = @($Robos | Where-Object { $_ -ne 'bia' })
for ($i = 0; $i -lt $pc.Count; $i += $Lote) {
    $grupo = @($pc[$i..([Math]::Min($i + $Lote, $pc.Count) - 1)])
    foreach ($robo in $grupo) {
        Abrir $robo
        # the free Groq plan has a per-minute cap shared by every robot: don't start them all at once
        if ($robo -ne $grupo[-1]) { Start-Sleep -Seconds $Intervalo }
    }
    if ($SemEsperar) { continue }
    if ($i + $Lote -lt $pc.Count) {
        Write-Host "esperando o lote ($($grupo -join ', ')) terminar antes do proximo..." -ForegroundColor DarkGray
        Esperar $grupo
    }
}
Write-Host "relatorios em $saida" -ForegroundColor DarkGray
if ($SemEsperar) { return }

Write-Host 'esperando os robos terminarem...' -ForegroundColor DarkGray
Esperar $Robos

$md = [Text.StringBuilder]::new("# Robos da Dynamic Island - $(Get-Date -Format 'dd/MM/yyyy HH:mm')`n`n| Robo | Nota | Resumo |`n|---|---|---|`n")
$detalhes = [Text.StringBuilder]::new()
foreach ($robo in $Robos) {
    $fim = Get-Content (Join-Path $saida "$robo.fim.json") -Raw | ConvertFrom-Json
    if ($robo -eq 'bia') {
        $texto = @('bia.md', 'bia-rapido.md', 'bia-touchpad.md') | ForEach-Object { Join-Path $saida $_ } | Where-Object { Test-Path $_ } |
            ForEach-Object { Get-Content $_ -Raw -Encoding UTF8 }
        $texto = $texto -join "`n"
        $linhas = [regex]::Matches($texto, '\*\*Resultado:\*\* (.+)') | ForEach-Object { $_.Groups[1].Value }
        $resultado = if ($linhas) { $linhas -join ' / ' } else { "teste saiu com codigo $($fim.codigo)" }
        [void]$md.Append("| bia | - | $resultado |`n")
        [void]$detalhes.Append("`n## bia`n`n$texto`n")
        continue
    }
    $arquivo = Join-Path $saida "$robo.json"
    if (-not (Test-Path $arquivo)) { [void]$md.Append("| $robo | - | sem relatorio (codigo $($fim.codigo)) |`n"); continue }
    $json = (Get-Content $arquivo -Raw -Encoding UTF8 | ConvertFrom-Json).avaliacao
    try {
        if ($json -match '(?s)\{.*\}') { $json = $Matches[0] }
        $v = $json | ConvertFrom-Json
        [void]$md.Append("| $robo | $($v.nota) | $($v.resumo) |`n")
        [void]$detalhes.Append("`n## $robo`n`n")
        foreach ($b in $v.bom) { [void]$detalhes.Append("- bom: $b`n") }
        foreach ($b in $v.ruim) { [void]$detalhes.Append("- ruim: $b`n") }
        foreach ($b in $v.bugs) { [void]$detalhes.Append("- bug: $b`n") }
    } catch { [void]$md.Append("| $robo | ? | $json |`n") }
}
$resumo = Join-Path $saida 'resumo.md'
Set-Content $resumo ($md.ToString() + $detalhes.ToString()) -Encoding UTF8
Write-Host ''
Write-Host $md.ToString()
Write-Host "resumo: $resumo" -ForegroundColor Green
