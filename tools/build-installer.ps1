# Compila la DLL de Rust, publica la app (autocontenida, x64) y genera el instalador con Inno Setup 6.
# Requisitos: Rust (cargo), .NET SDK 10 e Inno Setup 6. Uso:  powershell -File tools\build-installer.ps1
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Set-Location $root

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") | Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "No se encontró Inno Setup 6 (https://jrsoftware.org/isdl.php)." }

$version = ([xml](Get-Content src\NovaExplorer.App\NovaExplorer.App.csproj)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
Write-Host "Versión $version"

Remove-Item dist -Recurse -Force -ErrorAction SilentlyContinue
# La publicación dispara 'cargo build --release' (ver NovaExplorer.Core.csproj) y copia nova_adblock.dll a la salida.
dotnet publish src\NovaExplorer.App -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o dist\app --nologo
if ($LASTEXITCODE) { throw "Falló dotnet publish" }
if (-not (Test-Path dist\app\nova_adblock.dll)) { throw "Falta nova_adblock.dll en la publicación" }

& $iscc "/DAppVersion=$version" installer\NovaExplorer.iss
if ($LASTEXITCODE) { throw "Falló Inno Setup" }
Write-Host "Instalador: $root\installer\Output\NovaExplorer-Setup-$version.exe"
