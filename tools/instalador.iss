; Instalador do Visor para outras pessoas. Leva o .NET junto (não precisa instalar nada antes) e instala
; só para o usuário, sem administrador, em %LOCALAPPDATA%\Programs\Visor (até a 1.9.4, Programs\Captura): é nessa pasta que o app se
; reconhece como instalado (início com o Windows, "Abrir com", "Enviar para").
; Gerar: powershell -ExecutionPolicy Bypass -File tools\gerar-instalador.ps1

#ifndef AppVersion
  #error Gere pelo tools\gerar-instalador.ps1, que publica o app e passa a versão e a pasta.
#endif
#ifndef SourceDir
  #error Gere pelo tools\gerar-instalador.ps1, que publica o app e passa a versão e a pasta.
#endif

[Setup]
AppId={{ECEB7D61-CB53-4BCD-B330-8BE4426B576D}
AppName=Visor
AppVersion={#AppVersion}
AppVerName=Visor {#AppVersion}
AppPublisher=hiqlixo
AppPublisherURL=https://github.com/hiqlixo/visor
AppCopyright=© 2026 hiqlixo. Licença MIT.
VersionInfoVersion={#AppVersion}
VersionInfoCompany=hiqlixo
VersionInfoCopyright=© 2026 hiqlixo. Licença MIT.
VersionInfoProductName=Visor
VersionInfoDescription=Instalador do Visor
DefaultDirName={localappdata}\Programs\Visor
; Até a 1.9.4 a pasta era Programs\Captura: não reaproveita a pasta da instalação anterior (a migração está no [Code]).
UsePreviousAppDir=no
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809 ou mais novo (o OCR do Windows).
MinVersion=10.0.17763
OutputBaseFilename=Visor-{#AppVersion}-instalador
SetupIconFile=..\src\Visor\Assets\Visor.ico
UninstallDisplayIcon={app}\Visor.exe
UninstallDisplayName=Visor
WizardStyle=modern
Compression=lzma2/max
SolidCompression=yes
; O próprio instalador fecha o Visor aberto pelo comando "quit" (sem matar); o Restart Manager não entra.
CloseApplications=no
RestartApplications=no

[Languages]
Name: "ptbr"; MessagesFile: "compiler:Languages\BrazilianPortuguese.isl"

[Tasks]
Name: "menuiniciar"; Description: "Criar um atalho no Menu Iniciar"
Name: "areadetrabalho"; Description: "Criar um atalho na área de trabalho"; Flags: unchecked
; Desde a 1.9.4 quem cria estes dois é o instalador, com a escolha à vista; o app não se põe mais sozinho
; na pasta Inicializar nem no "Enviar para" (padrão que a heurística dos antivírus vigia).
Name: "iniciar"; Description: "Iniciar o Visor com o Windows"
Name: "enviarpara"; Description: "Pôr o Visor no ""Enviar para"" do Explorer (converter ou juntar em PDF)"

[InstallDelete]
; As DLLs de uma versão anterior (de outro .NET) não ficam misturadas com as novas. A pasta "dados" fica.
Type: files; Name: "{app}\*.dll"
; Atalhos das versões anteriores (o nome antigo, Captura, e os que abriam Programs\Captura\Captura.exe):
; as tarefas acima criam de novo os escolhidos.
Type: files; Name: "{userprograms}\Captura.lnk"
Type: files; Name: "{userstartup}\Captura.lnk"
Type: files; Name: "{userstartup}\Visor.lnk"
Type: files; Name: "{sendto}\Captura (converter ou PDF).lnk"
Type: files; Name: "{sendto}\Visor (converter ou PDF).lnk"

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Visor"; Filename: "{app}\Visor.exe"; Comment: "Visor: captura de tela"; Tasks: menuiniciar
Name: "{userdesktop}\Visor"; Filename: "{app}\Visor.exe"; Comment: "Visor: captura de tela"; Tasks: areadetrabalho
Name: "{userstartup}\Visor"; Filename: "{app}\Visor.exe"; Comment: "Visor: captura de tela"; Tasks: iniciar
Name: "{sendto}\Visor (converter ou PDF)"; Filename: "{app}\Visor.exe"; Parameters: "batch"; Comment: "Converter imagens ou juntar em PDF no Visor"; Tasks: enviarpara

[Run]
Filename: "{app}\Visor.exe"; Description: "Abrir o Visor agora"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Configurações, estado e o registro do que o app fez. As capturas ficam (estão na pasta Imagens).
Type: filesandordirs; Name: "{app}\dados"

[Code]
var
  PastaDoVisor: String;

function VisorAberto(): Boolean;
begin
  Result := CheckForMutexes('Local\Visor-' + GetUserNameString());
end;

{ A versão até a 1.9.4, que se chamava Captura por dentro (Programs\Captura\Captura.exe, mutex Captura-<usuário>). }
function PastaAntiga(): String;
begin
  Result := ExpandConstant('{localappdata}\Programs\Captura');
end;

function AntigaAberta(): Boolean;
begin
  Result := CheckForMutexes('Local\Captura-' + GetUserNameString());
end;

{ O "uninstall" da própria versão antiga tira o "Abrir com", o "Enviar para" e o início com o Windows que
  apontam para ela e fecha a aberta (sem matar: com uma edição não salva, ela pergunta antes). }
function DesfazerAntiga(): Boolean;
var
  Codigo, Esperou: Integer;
begin
  Result := True;
  if not FileExists(PastaAntiga() + '\Captura.exe') then
    Exit;
  Exec(PastaAntiga() + '\Captura.exe', 'uninstall', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  Esperou := 0;
  while AntigaAberta() and (Esperou < 30000) do
  begin
    Sleep(250);
    Esperou := Esperou + 250;
  end;
  Result := not AntigaAberta();
end;

{ Fecha o Visor aberto pelo comando "quit" e espera até 30 s (com uma edição não salva, ele pergunta antes). }
function FecharVisor(): Boolean;
var
  Codigo, Esperou: Integer;
begin
  Result := True;
  if not VisorAberto() then
    Exit;
  Exec(ExpandConstant('{app}\Visor.exe'), 'quit', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
  Esperou := 0;
  while VisorAberto() and (Esperou < 30000) do
  begin
    Sleep(250);
    Esperou := Esperou + 250;
  end;
  Result := not VisorAberto();
end;

function PrepareToInstall(var NeedsRestart: Boolean): String;
begin
  Result := '';
  PastaDoVisor := ExpandConstant('{app}');
  { Só ao atualizar: o Visor desta pasta precisa fechar para os arquivos dele ficarem livres. }
  if FileExists(ExpandConstant('{app}\Visor.exe')) and not FecharVisor() then
    Result := 'O Visor continua aberto (talvez perguntando se salva uma edição). Feche o Visor e tente de novo.'
  else if not DesfazerAntiga() then
    Result := 'A versão anterior do Visor continua aberta (talvez perguntando se salva uma edição). Feche o Visor e tente de novo.';
end;

{ Antes de copiar: as configurações e as edições guardadas da versão antiga vêm para a pasta nova, e a antiga sai. }
procedure CurStepChanged(CurStep: TSetupStep);
begin
  if (CurStep = ssInstall) and DirExists(PastaAntiga()) then
  begin
    if DirExists(PastaAntiga() + '\dados') and not DirExists(ExpandConstant('{app}\dados')) then
    begin
      ForceDirectories(ExpandConstant('{app}'));
      RenameFile(PastaAntiga() + '\dados', ExpandConstant('{app}\dados'));
    end;
    DelTree(PastaAntiga(), True, True, True);
  end;
end;

{ A 2.12.0 se atualizava sozinha (a 2.13.0 tirou isso) e roda este instalador em silêncio, com /REABRIR=1; o [Run] fica de
  fora. Não tirar enquanto houver quem use a 2.12.0: é assim que ela sai para uma versão sem internet. Abrir aqui, e
  não no [Run], devolve o Visor também quando a instalação para no meio depois de fechar o que estava aberto. }
procedure DeinitializeSetup();
var
  Codigo: Integer;
begin
  if (ExpandConstant('{param:REABRIR|0}') = '1') and (PastaDoVisor <> '')
    and FileExists(PastaDoVisor + '\Visor.exe') and not VisorAberto() then
    Exec(PastaDoVisor + '\Visor.exe', '', PastaDoVisor, SW_SHOWNORMAL, ewNoWait, Codigo);
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Codigo: Integer;
begin
  { Antes de apagar os arquivos, o Visor tira desta cópia o "Abrir com", o "Enviar para" e o início com o
    Windows, e fecha se estiver aberto (o comando espera ele sair). }
  if CurUninstallStep = usUninstall then
    Exec(ExpandConstant('{app}\Visor.exe'), 'uninstall', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
end;
