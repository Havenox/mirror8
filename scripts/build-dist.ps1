[CmdletBinding()]
param(
    [string]$Version = ""
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$propsPath = Join-Path $repoRoot "Directory.Build.props"
$projectPath = Join-Path $repoRoot "src\Mirror8.App\Mirror8.App.csproj"
$issPath = Join-Path $repoRoot "installer\mirror8_installer.iss"
$distDir = Join-Path $repoRoot "dist"

if ([string]::IsNullOrWhiteSpace($Version)) {
    [xml]$props = Get-Content -Path $propsPath -Raw
    $Version = ($props.Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1).Trim()
}

if ([string]::IsNullOrWhiteSpace($Version)) {
    throw "Não foi possível determinar a versão em Directory.Build.props."
}

Write-Host "=== Mirror 8 — Build de Distribuição v$Version ===" -ForegroundColor Green

# 1. Garante pasta /dist limpa na raiz
if (Test-Path $distDir) {
    Remove-Item -Path $distDir -Recurse -Force
}
New-Item -ItemType Directory -Path $distDir -Force | Out-Null

# 2. Publica versão portátil (win-x64, framework-dependent, sem .pdb)
$portableName = "Mirror8_Windows_PC_Portable_v$Version"
$portableDir = Join-Path $distDir $portableName
Write-Host "`n[1/4] Publicando versão portátil em $portableDir ..." -ForegroundColor Cyan

dotnet publish $projectPath `
    -c Release `
    -r win-x64 `
    --self-contained false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o $portableDir

if ($LASTEXITCODE -ne 0) {
    throw "Falha no dotnet publish (exit $LASTEXITCODE)."
}

# 3. Compacta versão portátil em .zip
$portableZip = Join-Path $distDir "$portableName.zip"
Write-Host "`n[2/4] Compactando $portableZip ..." -ForegroundColor Cyan
Compress-Archive -Path "$portableDir\*" -DestinationPath $portableZip -CompressionLevel Optimal -Force

# 4. Compila instalador Inno Setup 6
Write-Host "`n[3/4] Compilando instalador padrão Windows (Inno Setup 6) ..." -ForegroundColor Cyan
$isccCandidates = @(
    (Join-Path $env:LOCALAPPDATA "Programs\Inno Setup 6\ISCC.exe"),
    "C:\Program Files (x86)\Inno Setup 6\ISCC.exe",
    "C:\Program Files\Inno Setup 6\ISCC.exe"
)
$iscc = $isccCandidates | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) {
    $isccCmd = Get-Command "iscc" -ErrorAction SilentlyContinue
    if ($isccCmd) { $iscc = $isccCmd.Source }
}
if (-not $iscc) {
    throw "Inno Setup 6 (ISCC.exe) não encontrado no sistema."
}

& $iscc "/DMyAppVersion=$Version" $issPath
if ($LASTEXITCODE -ne 0) {
    throw "Falha ao compilar o instalador Inno Setup (exit $LASTEXITCODE)."
}

$installerName = "Mirror8_Windows_PC_Instalador_v$Version.exe"
$installerPath = Join-Path $distDir $installerName

# 5. Gera SHA256SUMS e LEIA-ME
Write-Host "`n[4/4] Gerando SHA256SUMS e LEIA-ME.txt ..." -ForegroundColor Cyan
$hashLines = foreach ($file in @($installerPath, $portableZip)) {
    $h = Get-FileHash -Path $file -Algorithm SHA256
    "$($h.Hash.ToLowerInvariant())  $(Split-Path -Leaf $file)"
}
Set-Content -Path (Join-Path $distDir "SHA256SUMS_v$Version.txt") -Value $hashLines -Encoding utf8

$readme = @"
Mirror 8 — Distribuição Windows x64 (v$Version)
===============================================

Arquivos desta pasta:
  - $installerName
      Instalador padrão do Windows (Inno Setup 6).
      Instala no perfil do usuário por padrão (sem exigir Administrador),
      cria atalho no Menu Iniciar e permite opcionalmente atalho na Área
      de Trabalho e iniciar junto com o Windows.

  - $portableName.zip  (e pasta $portableName\)
      Versão portátil: basta extrair e executar Mirror8.App.exe.
      Não requer instalação nem altera o registro do Windows.

  - SHA256SUMS_v$Version.txt
      Hashes SHA-256 para conferência de integridade dos pacotes.

Requisito do sistema:
  - Windows 11 (Build 22621+ recomendado)
  - .NET 10 Desktop Runtime (x64)

Repositório oficial:
  https://github.com/Havenox/mirror8
"@
Set-Content -Path (Join-Path $distDir "LEIA-ME.txt") -Value $readme -Encoding utf8

Write-Host "`n=== Distribuição gerada com sucesso em $distDir ===" -ForegroundColor Green
Get-ChildItem -Path $distDir | Select-Object Name, Length | Format-Table -AutoSize
