# One round of the verification loop: build, unit tests (PC and phone), then the tester robots, and a verdict.
#   .\tests\robos\loop.ps1                  (everything)
#   .\tests\robos\loop.ps1 -SemRobos        (only build and tests: quick, no Groq)
#   .\tests\robos\loop.ps1 -Robos marcos,bia -NotaMinima 7
# Writes %TEMP%\di-robos\loop.json: ok, what failed, each robot's grade and bugs. Exit code 0 only when all is green,
# so whoever fixes things (a person or an agent) runs it again until it is.
param(
    [string[]]$Robos = @('ana', 'carlos', 'lucia', 'rafa', 'marcos', 'bia'),
    [int]$NotaMinima = 7,
    [int]$Lote = 2,
    [switch]$SemRobos,
    [switch]$SemAndroid
)
$ErrorActionPreference = 'Stop'
# "pwsh -File loop.ps1 -Robos ana,bia" arrives as one string
$Robos = @($Robos -split ',' | ForEach-Object { $_.Trim().ToLowerInvariant() } | Where-Object { $_ })
$desconhecidos = $Robos | Where-Object { $_ -notin 'ana', 'carlos', 'lucia', 'rafa', 'marcos', 'bia' }
if ($desconhecidos) { throw "robo desconhecido: $($desconhecidos -join ', ') (use ana, carlos, lucia, rafa, marcos, bia)" }
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$raiz = Split-Path (Split-Path $PSScriptRoot)
$problemas = [System.Collections.Generic.List[string]]::new()
$notas = [ordered]@{}
$relogio = [Diagnostics.Stopwatch]::StartNew()

function Etapa([string]$nome) { Write-Host ''; Write-Host "== $nome" -ForegroundColor Cyan }

Etapa 'compilar e testar o PC'
Get-ChildItem (Join-Path $raiz 'obj') -Filter '*_wpftmp*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
$projeto = Join-Path $raiz 'tests\DynamicIsland.Tests\DynamicIsland.Tests.csproj'
# WPF's temporary project sometimes loses its generated files when the editor builds at the same time: a second try fixes it
for ($tentativa = 1; $tentativa -le 3; $tentativa++) {
    $compilacao = & dotnet build $projeto -nologo -v q 2>&1 | Out-String
    if ($LASTEXITCODE -eq 0) { break }
    Write-Host "compilacao falhou (tentativa $tentativa), tentando de novo..." -ForegroundColor DarkYellow
    Get-ChildItem $raiz -Filter '*_wpftmp*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    Get-ChildItem (Join-Path $raiz 'obj') -Filter '*_wpftmp*' -ErrorAction SilentlyContinue | Remove-Item -Recurse -Force
    Start-Sleep 5
}
if ($LASTEXITCODE -ne 0) {
    $erros = $compilacao -split "`n" | Where-Object { $_ -match ' error ' } | Select-Object -First 3 | ForEach-Object { $_.Trim() }
    $problemas.Add("PC: a compilacao falhou: " + ($erros -join ' | '))
}
$saida = $compilacao + (& dotnet test $projeto --no-build -nologo 2>&1 | Out-String)
$resumoPc = ($saida -split "`n" | Where-Object { $_ -match 'Aprovado!|Com falha!|Passed!|Failed!' } | Select-Object -Last 1)
Write-Host $resumoPc
if ($LASTEXITCODE -ne 0) {
    $falhas = $saida -split "`n" | Where-Object { $_ -match '^\s+(Com falha|Failed) ' } | ForEach-Object { $_.Trim() }
    $erros = $saida -split "`n" | Where-Object { $_ -match ' error ' } | Select-Object -First 5 | ForEach-Object { $_.Trim() }
    $problemas.Add("PC: testes ou compilacao falharam: " + (($falhas + $erros) -join ' | '))
}

if (-not $SemAndroid) {
    Etapa 'compilar e testar o app do celular'
    $env:JAVA_HOME = 'C:\Program Files\Eclipse Adoptium\jdk-21.0.5.11-hotspot'
    Remove-Item Env:PERSONA_RUN -ErrorAction SilentlyContinue
    Push-Location (Join-Path $raiz 'android')
    try { $gradle = & .\gradlew.bat assembleRelease testReleaseUnitTest -q 2>&1 | Out-String }
    finally { Pop-Location }
    if ($LASTEXITCODE -ne 0) {
        $falhas = Get-ChildItem (Join-Path $raiz 'android\app\build\test-results\testReleaseUnitTest') -Filter *.xml -ErrorAction SilentlyContinue |
            ForEach-Object { [xml](Get-Content $_.FullName -Raw) } |
            ForEach-Object { $_.testsuite.testcase | Where-Object { $_.failure } | ForEach-Object { "$($_.classname.Split('.')[-1]).$($_.name)" } }
        $problemas.Add("Celular: " + $(if ($falhas) { 'testes falharam: ' + ($falhas -join ', ') } else { 'compilacao falhou: ' + ($gradle.Trim() -split "`n" | Select-Object -First 3) -join ' ' }))
        Write-Host 'falhou' -ForegroundColor Red
    } else { Write-Host 'ok' -ForegroundColor Green }
}

if (-not $SemRobos -and $problemas.Count -eq 0) {
    Etapa "robos ($($Robos -join ', '), $Lote por vez)"
    & (Join-Path $PSScriptRoot 'robos.ps1') -Robos $Robos -Lote $Lote
    $pasta = Get-Content (Join-Path $env:TEMP 'di-robos\ultimo.txt')
    foreach ($robo in $Robos) {
        if ($robo -eq 'bia') {
            $md = @('bia.md', 'bia-rapido.md', 'bia-touchpad.md') | ForEach-Object { Join-Path $pasta $_ } | Where-Object { Test-Path $_ } |
                ForEach-Object { Get-Content $_ -Raw -Encoding UTF8 }
            $md = $md -join "`n"
            $notas['bia'] = ([regex]::Matches($md, '\*\*Resultado:\*\* (.+)') | ForEach-Object { $_.Groups[1].Value }) -join ' / '
            if (-not $md -or $md -match '- \u2717') { $problemas.Add('bia: algum passo no celular falhou (veja bia*.md)') }
            continue
        }
        $arquivo = Join-Path $pasta "$robo.json"
        if (-not (Test-Path $arquivo)) { $problemas.Add("${robo}: sem relatorio (o robo caiu ou foi fechado)"); continue }
        $texto = (Get-Content $arquivo -Raw -Encoding UTF8 | ConvertFrom-Json).avaliacao
        try {
            if ($texto -match '(?s)\{.*\}') { $texto = $Matches[0] }
            $v = $texto | ConvertFrom-Json
            $notas[$robo] = $v.nota
            if ($v.nota -lt $NotaMinima) { $problemas.Add("${robo}: nota $($v.nota) - $($v.resumo)") }
            foreach ($bug in $v.bugs) { $problemas.Add("${robo} (bug): $bug") }
        } catch { $problemas.Add("${robo}: sem avaliacao (Groq no limite?)") }
    }
}

$ok = $problemas.Count -eq 0
$resultado = [ordered]@{
    ok = $ok; quando = (Get-Date -Format 's'); minutos = [Math]::Round($relogio.Elapsed.TotalMinutes, 1)
    pc = "$resumoPc".Trim(); notas = $notas; problemas = $problemas
}
$json = Join-Path $env:TEMP 'di-robos\loop.json'
New-Item -ItemType Directory -Force (Split-Path $json) | Out-Null
$resultado | ConvertTo-Json -Depth 4 | Set-Content $json -Encoding UTF8

Etapa 'resultado'
if ($ok) { Write-Host 'TUDO VERDE' -ForegroundColor Green }
else {
    Write-Host "$($problemas.Count) problema(s):" -ForegroundColor Yellow
    $problemas | ForEach-Object { Write-Host "  - $_" -ForegroundColor Yellow }
}
foreach ($k in $notas.Keys) { Write-Host "  $k : $($notas[$k])" }
Write-Host "detalhes: $json" -ForegroundColor DarkGray
exit $(if ($ok) { 0 } else { 1 })
