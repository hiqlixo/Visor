# Publica a versão de uso em %LOCALAPPDATA%\Programs\Visor e cria o atalho no Menu Iniciar.
# Os dados (configurações, estado, log) ficam em %LOCALAPPDATA%\Programs\Visor\dados; o publish não os apaga.
# Uso: powershell -ExecutionPolicy Bypass -File tools\publicar.ps1
# Compila numa pasta à parte primeiro (se falhar, a versão instalada fica como estava). Depois pede
# para o app aberto fechar, sem matar: com uma edição não salva, ele pergunta se quer salvar, e o
# script espera. Se não fechar em 30 s, desiste sem mexer em nada. No fim, copia e reabre.
# Self-contained (leva o .NET junto), igual ao instalador (tools\gerar-instalador.ps1): as duas formas
# de instalar deixam a mesma pasta, e trocar uma pela outra não mistura arquivos.

$ErrorActionPreference = 'Stop'
$root = Resolve-Path (Join-Path $PSScriptRoot '..')
$dest = Join-Path $env:LOCALAPPDATA 'Programs\Visor'
$exe = Join-Path $dest 'Visor.exe'
$staging = Join-Path $env:TEMP 'Visor-publicar'

if (Test-Path $staging) { Remove-Item $staging -Recurse -Force }
dotnet publish (Join-Path $root 'src\Visor\Visor.csproj') -c Release -r win-x64 --self-contained true `
    -p:PublishReadyToRun=true -o $staging
if ($LASTEXITCODE -ne 0) { throw "dotnet publish falhou ($LASTEXITCODE); a versão instalada não foi tocada" }

# Qualquer Visor.exe repassa o "quit" para a instância aberta (seja a de uso ou a de desenvolvimento).
$running = Get-Process -Name Visor -ErrorAction SilentlyContinue
if ($running) {
    Write-Host 'Fechando o Visor aberto...'
    $sender = if (Test-Path $exe) { $exe } else { $running[0].Path }
    & $sender quit
    try { Wait-Process -Id $running.Id -Timeout 30 -ErrorAction Stop }
    catch {
        throw 'O Visor não fechou em 30 s (deve estar perguntando se salva uma edição). Responda lá e rode de novo; nada foi alterado.'
    }
}

# Até a 1.9.4 o app se instalava em Programs\Captura\Captura.exe. O "uninstall" da própria versão antiga tira
# o "Abrir com", o "Enviar para" e o início com o Windows dela e fecha a aberta; as configurações vêm para cá.
$oldDir = Join-Path $env:LOCALAPPDATA 'Programs\Captura'
$oldExe = Join-Path $oldDir 'Captura.exe'
if (Test-Path $oldExe) {
    Write-Host 'Desfazendo a versão antiga (Programs\Captura)...'
    & $oldExe uninstall | Out-Null
    $old = Get-Process -Name Captura -ErrorAction SilentlyContinue
    if ($old) {
        try { Wait-Process -Id $old.Id -Timeout 30 -ErrorAction Stop }
        catch { throw 'A versão antiga do Visor não fechou em 30 s (deve estar perguntando se salva uma edição). Responda lá e rode de novo.' }
    }
}
if ((Test-Path (Join-Path $oldDir 'dados')) -and -not (Test-Path (Join-Path $dest 'dados'))) {
    New-Item -ItemType Directory -Force $dest | Out-Null
    Move-Item (Join-Path $oldDir 'dados') (Join-Path $dest 'dados')
}
if (Test-Path $oldDir) { Remove-Item $oldDir -Recurse -Force }

# Por cima da instalação, sem apagar a pasta "dados".
robocopy $staging $dest /E /NFL /NDL /NJH /NJS /NP | Out-Null
if ($LASTEXITCODE -ge 8) { throw "A cópia para $dest falhou (robocopy $LASTEXITCODE)" }
Remove-Item $staging -Recurse -Force

# Atalhos com o nome antigo ("Captura") ou que ainda abrem a cópia antiga saem; os de baixo os substituem.
$shell = New-Object -ComObject WScript.Shell
$startup = [Environment]::GetFolderPath('Startup')
foreach ($lnk in @((Join-Path $startup 'Captura.lnk'), (Join-Path $startup 'Visor.lnk'))) {
    if ((Test-Path $lnk) -and ($shell.CreateShortcut($lnk).TargetPath -ieq $oldExe)) { Remove-Item $lnk }
}
$programs = [Environment]::GetFolderPath('Programs')
$old = Join-Path $programs 'Captura.lnk'
if (Test-Path $old) { Remove-Item $old }
$startMenu = Join-Path $programs 'Visor.lnk'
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
# dentro do Claude (app MSIX), um Start-Process deixaria o Visor preso no pacote do Claude,
# com o registro virtualizado e sujeito a fechar junto quando o Claude atualiza.
Start-Process explorer.exe -ArgumentList "`"$exe`""
Write-Host "Publicado em $dest e aberto. Atalho: $startMenu"
