# Publica a versão de uso em %LOCALAPPDATA%\Programs\Captura e cria o atalho no Menu Iniciar.
# Os dados (configurações, estado, log) ficam em %LOCALAPPDATA%\Programs\Captura\dados; o publish não os apaga.
# Uso: powershell -ExecutionPolicy Bypass -File tools\publicar.ps1
# Compila numa pasta à parte primeiro (se falhar, a versão instalada fica como estava). Depois pede
# para o app aberto fechar, sem matar: com uma edição não salva, ele pergunta se quer salvar, e o
# script espera. Se não fechar em 30 s, desiste sem mexer em nada. No fim, copia e reabre.
# Self-contained (leva o .NET junto), igual ao instalador (tools\gerar-instalador.ps1): as duas formas
# de instalar deixam a mesma pasta, e trocar uma pela outra não mistura arquivos.

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Captura'
$exe = Join-Path $dest 'Captura.exe'
$staging = Join-Path $env:TEMP 'Captura-publicar'

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
dotnet publish (Join-Path $root 'src\Captura\Captura.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou ($LASTEXITCODE); a versão instalada não foi tocada" }

# Qualquer Captura.exe repassa o "quit" para a instância aberta (seja a de uso ou a de desenvolvimento).
$running = Get-Process -Name Captura -ErrorAction SilentlyContinue
if ($running) {
    Write-Host 'Fechando o Visor aberto...'
    $sender = if (Test-Path $exe) { $exe } else { $running[0].Path }
    & $sender quit
    try { Wait-Process -Id $running.Id -Timeout 30 -ErrorAction Stop }
    catch {
        throw 'O Visor não fechou em 30 s (deve estar perguntando se salva uma edição). Responda lá e rode de novo; nada foi alterado.'
    }
}

# Por cima da instalação, sem apagar a pasta "dados".
robocopy $staging $dest /E /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "A cópia para $dest falhou (robocopy $LASTEXITCODE)" }
Remove-Item $staging -Recurse -Force

# O app aparece como "Visor" (até 02/11/2026 era "Captura"; o .exe e as pastas continuam Captura).
$programs = [Environment]::GetFolderPath('Programs')
$old = Join-Path $programs 'Captura.lnk'
if (Test-Path $old) { Remove-Item $old }
$startMenu = Join-Path $programs 'Visor.lnk'
$shell = New-Object -ComObject WScript.Shell
$link = $shell.CreateShortcut($startMenu)
$link.TargetPath = $exe
$link.WorkingDirectory = $dest
$link.Description = 'Visor: captura de tela'
$link.Save()

# "Enviar para > Visor (converter ou PDF)". Desde a 1.9.4 o app não cria mais esse atalho sozinho (um programa
# que se põe nos menus do Explorer ao abrir é um dos padrões que os antivírus vigiam); quem cria é este script
# e o instalador. O início com o Windows se liga nas configurações do Visor (ou no instalador).
$sendTo = [Environment]::GetFolderPath('SendTo')
$oldSendTo = Join-Path $sendTo 'Captura (converter ou PDF).lnk'
if (Test-Path $oldSendTo) { Remove-Item $oldSendTo }
$link = $shell.CreateShortcut((Join-Path $sendTo 'Visor (converter ou PDF).lnk'))
$link.TargetPath = $exe
$link.Arguments = 'batch'
$link.WorkingDirectory = $dest
$link.Description = 'Converter imagens ou juntar em PDF no Visor'
$link.Save()

# Abre pelo Explorer: quem inicia o app é o shell do Windows, não este PowerShell. Rodando de
# dentro do Claude (app MSIX), um Start-Process deixaria o Captura preso no pacote do Claude,
# com o registro virtualizado e sujeito a fechar junto quando o Claude atualiza.
Start-Process explorer.exe -ArgumentList "`"$exe`""
Write-Host "Publicado em $dest e aberto. Atalho: $startMenu"
