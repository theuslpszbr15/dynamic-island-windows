# One tester robot in its own window: runs one persona (tests/DynamicIsland.Tests/PersonaTests.cs, or Bia on the phone
# app) and prints, live and in colour, what the person wrote, what Jarvis answered and what it tried to do on the PC.
# Nothing really happens on the PC (DryRun). Started by robos.ps1; can be run alone too:
#   .\tests\robos\robo.ps1 -Robo ana -Saida $env:TEMP\di-robos\teste
param(
    [Parameter(Mandatory)][ValidateSet('ana', 'carlos', 'lucia', 'rafa', 'marcos', 'bia')][string]$Robo,
    [Parameter(Mandatory)][string]$Saida,
    [int]$Numero = 1
)
$ErrorActionPreference = 'Stop'
[Console]::OutputEncoding = [Text.Encoding]::UTF8
$raiz = Split-Path (Split-Path $PSScriptRoot)

$robos = @{
    ana    = @{ Nome = 'Ana';    Papel = 'estudante';        Cor = 'Magenta';  Teste = 'AnaEstudante' }
    carlos = @{ Nome = 'Carlos'; Papel = 'desenvolvedor';    Cor = 'Cyan';     Teste = 'CarlosDev' }
    lucia  = @{ Nome = 'Lucia';  Papel = 'aposentada';       Cor = 'Yellow';   Teste = 'LuciaIniciante' }
    rafa   = @{ Nome = 'Rafa';   Papel = 'gamer';            Cor = 'Green';    Teste = 'RafaGamer' }
    marcos = @{ Nome = 'Marcos'; Papel = 'editor de video';  Cor = 'DarkCyan'; Teste = 'MarcosEditor' }
    bia    = @{ Nome = 'Bia';    Papel = 'app do celular';   Cor = 'Blue';     Teste = 'PersonaBia' }
}
$r = $robos[$Robo]
$Host.UI.RawUI.WindowTitle = "Robo $Numero - $($r.Nome) ($($r.Papel))"
New-Item -ItemType Directory -Force $Saida | Out-Null
# any error still marks the robot as finished, so robos.ps1 / loop.ps1 never wait forever
trap {
    $erro = "$_`n$($_.InvocationInfo.PositionMessage)"
    Set-Content (Join-Path $Saida "$Robo.erro.txt") $erro -Encoding UTF8
    @{ robo = $Robo; codigo = -1; nota = $null; erro = "$_" } | ConvertTo-Json | Set-Content (Join-Path $Saida "$Robo.fim.json") -Encoding UTF8
    Write-Host "  O ROBO PAROU COM ERRO: $erro" -ForegroundColor Red
    break
}

function Linha([string]$hora, [string]$simbolo, [string]$texto, [string]$cor) {
    Write-Host "$hora " -NoNewline -ForegroundColor DarkGray
    Write-Host "$simbolo " -NoNewline -ForegroundColor $cor
    if ($texto.Length -gt 600) { $texto = $texto.Substring(0, 600) + '...' }
    Write-Host $texto -ForegroundColor $(if ($cor -eq 'DarkGray') { 'Gray' } else { 'White' })
}

Write-Host ''
Write-Host "  ROBO $Numero  " -NoNewline -BackgroundColor $r.Cor -ForegroundColor Black
Write-Host "  $($r.Nome) - $($r.Papel)" -ForegroundColor $r.Cor
Write-Host "  testando a Dynamic Island sem mexer no seu PC (nada abre, nenhuma tecla, nenhuma captura de tela)" -ForegroundColor DarkGray
Write-Host "  saida: $Saida" -ForegroundColor DarkGray
Write-Host ''

$env:PERSONA_RUN = '1'
$env:PERSONA_LOGS = $Saida
if ($Robo -eq 'bia') {
    $live = Join-Path $raiz 'android\app\build\personas\bia.live.log'
    if (Test-Path $live) { Remove-Item $live }
    $env:JAVA_HOME = 'C:\Program Files\Eclipse Adoptium\jdk-21.0.5.11-hotspot'
    $processo = Start-Process (Join-Path $raiz 'android\gradlew.bat') -WorkingDirectory (Join-Path $raiz 'android') -PassThru -NoNewWindow `
        -ArgumentList 'testReleaseUnitTest', '--tests', '*PersonaBia*', '--rerun', '-q' `
        -RedirectStandardOutput (Join-Path $Saida 'bia-gradle.log') -RedirectStandardError (Join-Path $Saida 'bia-gradle-erros.log')
} else {
    $live = Join-Path $Saida "$Robo.live.log"
    if (Test-Path $live) { Remove-Item $live }
    $dotnet = (Get-Command dotnet -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1).Source
    if (-not $dotnet) { $dotnet = Join-Path $env:ProgramFiles 'dotnet\dotnet.exe' }
    $processo = Start-Process $dotnet -WorkingDirectory $raiz -PassThru -NoNewWindow `
        -ArgumentList 'test', 'tests\DynamicIsland.Tests\DynamicIsland.Tests.csproj', '--no-build', '-nologo', '--filter', "FullyQualifiedName~PersonaTests.$($r.Teste)" `
        -RedirectStandardOutput (Join-Path $Saida "$Robo-dotnet.log") -RedirectStandardError (Join-Path $Saida "$Robo-dotnet-erros.log")
}
$null = $processo.Handle # without it ExitCode stays empty after the process ends
Linha (Get-Date -Format 'HH:mm:ss') '..' 'preparando (compilando / abrindo o teste)' 'DarkGray'

$lidas = 0
$avaliacao = $null
while ($true) {
    $saiu = $processo.HasExited
    if (Test-Path $live) {
        $linhas = @(try { Get-Content $live -Encoding UTF8 } catch { @() })
        for (; $lidas -lt $linhas.Count; $lidas++) {
            $partes = $linhas[$lidas] -split '\|', 3
            if ($partes.Count -lt 3) { continue }
            $hora, $tipo, $texto = $partes
            switch ($tipo) {
                'inicio'     { Linha $hora '>>' "comecou: $texto" $r.Cor }
                'voce'       { Write-Host ''; Linha $hora "$($r.Nome) >" $texto $r.Cor }
                'jarvis'     { Linha $hora 'Jarvis >' $texto 'White' }
                'ferramenta' { Linha $hora '   [ferramenta]' $texto 'DarkYellow' }
                'pc'         { Linha $hora '   [no PC]' $texto 'DarkGray' }
                'ok'         { Linha $hora '   [ok]' $texto 'Green' }
                'erro'       { Linha $hora '   [ERRO]' $texto 'Red' }
                'avaliacao'  { $avaliacao = $texto }
                'fim'        { Write-Host ''; Linha $hora '<<' "terminou: $texto" 'Green' }
            }
        }
    }
    if ($saiu) { break }
    Start-Sleep -Milliseconds 700
}

Write-Host ''
Write-Host '  AVALIACAO  ' -NoNewline -BackgroundColor $r.Cor -ForegroundColor Black
$nota = $null
try {
    $json = $avaliacao
    if ($json -match '(?s)\{.*\}') { $json = $Matches[0] }
    $v = $json | ConvertFrom-Json
    $nota = $v.nota
    Write-Host "  nota $($v.nota)/10 - $($v.resumo)" -ForegroundColor $(if ($v.nota -ge 7) { 'Green' } elseif ($v.nota -ge 5) { 'Yellow' } else { 'Red' })
    foreach ($b in $v.bom) { Write-Host "    + $b" -ForegroundColor Green }
    foreach ($b in $v.ruim) { Write-Host "    - $b" -ForegroundColor Red }
    foreach ($b in $v.bugs) { Write-Host "    ! $b" -ForegroundColor Magenta }
} catch {
    Write-Host "  $avaliacao" -ForegroundColor White
}

if ($Robo -eq 'bia') {
    Copy-Item (Join-Path $raiz 'android\app\build\personas\*') $Saida -Force -ErrorAction SilentlyContinue
}
Write-Host ''
if ($processo.ExitCode -ne 0) { Write-Host "  o teste saiu com erro ($($processo.ExitCode)); veja os .log em $Saida" -ForegroundColor Red }
@{ robo = $Robo; codigo = $processo.ExitCode; nota = $nota } | ConvertTo-Json | Set-Content (Join-Path $Saida "$Robo.fim.json") -Encoding UTF8
Write-Host "  pronto. Relatorio: $Saida" -ForegroundColor DarkGray
