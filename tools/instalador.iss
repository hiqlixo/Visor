; Instalador do Visor para outras pessoas. Leva o .NET junto (não precisa instalar nada antes) e instala
; só para o usuário, sem administrador, em %LOCALAPPDATA%\Programs\Captura: é nessa pasta que o app se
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
DefaultDirName={localappdata}\Programs\Captura
DisableDirPage=yes
DisableProgramGroupPage=yes
PrivilegesRequired=lowest
ArchitecturesAllowed=x64compatible
ArchitecturesInstallIn64BitMode=x64compatible
; Windows 10 1809 ou mais novo (o OCR do Windows).
MinVersion=10.0.17763
OutputBaseFilename=Visor-{#AppVersion}-instalador
SetupIconFile=..\src\Captura\Assets\Captura.ico
UninstallDisplayIcon={app}\Captura.exe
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

[Files]
Source: "{#SourceDir}\*"; DestDir: "{app}"; Flags: ignoreversion recursesubdirs createallsubdirs

[Icons]
Name: "{userprograms}\Visor"; Filename: "{app}\Captura.exe"; Comment: "Visor: captura de tela"; Tasks: menuiniciar
Name: "{userdesktop}\Visor"; Filename: "{app}\Captura.exe"; Comment: "Visor: captura de tela"; Tasks: areadetrabalho
Name: "{userstartup}\Visor"; Filename: "{app}\Captura.exe"; Comment: "Visor: captura de tela"; Tasks: iniciar
Name: "{sendto}\Visor (converter ou PDF)"; Filename: "{app}\Captura.exe"; Parameters: "batch"; Comment: "Converter imagens ou juntar em PDF no Visor"; Tasks: enviarpara

[Run]
Filename: "{app}\Captura.exe"; Description: "Abrir o Visor agora"; Flags: nowait postinstall skipifsilent

[UninstallDelete]
; Configurações, estado e o registro do que o app fez. As capturas ficam (estão na pasta Imagens).
Type: filesandordirs; Name: "{app}\dados"

[Code]
function VisorAberto(): Boolean;
begin
  Result := CheckForMutexes('Local\Captura-' + GetUserNameString());
end;

{ Fecha o Visor aberto pelo comando "quit" e espera até 30 s (com uma edição não salva, ele pergunta antes). }
function FecharVisor(): Boolean;
var
  Codigo, Esperou: Integer;
begin
  Result := True;
  if not VisorAberto() then
    Exit;
  Exec(ExpandConstant('{app}\Captura.exe'), 'quit', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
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
  { Só ao atualizar: o Visor desta pasta precisa fechar para os arquivos dele ficarem livres. }
  if FileExists(ExpandConstant('{app}\Captura.exe')) and not FecharVisor() then
    Result := 'O Visor continua aberto (talvez perguntando se salva uma edição). Feche o Visor e tente de novo.';
end;

procedure CurUninstallStepChanged(CurUninstallStep: TUninstallStep);
var
  Codigo: Integer;
begin
  { Antes de apagar os arquivos, o Visor tira desta cópia o "Abrir com", o "Enviar para" e o início com o
    Windows, e fecha se estiver aberto (o comando espera ele sair). }
  if CurUninstallStep = usUninstall then
    Exec(ExpandConstant('{app}\Captura.exe'), 'uninstall', '', SW_HIDE, ewWaitUntilTerminated, Codigo);
end;
