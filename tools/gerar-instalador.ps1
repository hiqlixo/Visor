# Gera o instalador do Visor para mandar a outras pessoas: dist\Visor-<versão>-instalador.exe.
# Leva o .NET junto (quem instala não precisa de nada antes) e instala só para o usuário, sem
# administrador, na mesma pasta do tools\publicar.ps1.
# Uso: powershell -ExecutionPolicy Bypass -File tools\gerar-instalador.ps1
# Precisa do Inno Setup 6: winget install --id JRSoftware.InnoSetup -e --scope user

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$project = Join-Path $root 'src\Captura\Captura.csproj'
$version = (Select-Xml -Path $project -XPath '//Version').Node.InnerText
$staging = Join-Path $env:TEMP 'Captura-instalador'
$dist = Join-Path $root 'dist'

$iscc = @("$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe", "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw 'Inno Setup 6 não encontrado. Instale com: winget install --id JRSoftware.InnoSetup -e --scope user' }

# A mesma publicação do publicar.ps1, numa pasta à parte.
if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishReadyToRun=true -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou ($LASTEXITCODE)" }

New-Item -ItemType Directory -Force $dist | Out-Null
& $iscc /Q "/DAppVersion=$version" "/DSourceDir=$staging" "/O$dist" (Join-Path $PSScriptRoot 'instalador.iss')
if ($LASTEXITCODE -ne 0) { throw "O Inno Setup falhou ($LASTEXITCODE)" }
Remove-Item $staging -Recurse -Force

$setup = Join-Path $dist "Visor-$version-instalador.exe"
Write-Host ("Instalador pronto: {0} ({1:0.0} MB)" -f $setup, ((Get-Item $setup).Length / 1MB))
