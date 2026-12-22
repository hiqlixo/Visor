using System.ComponentModel;
using System.Windows;
using System.Windows.Threading;
using Visor.Infrastructure;

namespace Visor;

/// <summary>
/// A atualização do app (<see cref="UpdateCheck"/> pergunta, <see cref="Updater"/> baixa e instala). Só a cópia instalada
/// se atualiza; a de desenvolvimento abre a página de Releases.
/// </summary>
public partial class App
{
    /// <summary>Sem mouse nem teclado por este tempo, a pessoa não sente o Visor fechar e reabrir.</summary>
    private static readonly TimeSpan AwayTime = TimeSpan.FromMinutes(3);

    private UpdateCheck? _updates;
    private Updater? _updater;
    private DispatcherTimer? _updateTimer;
    private DateTime _nextUpdateTry;  // UTC: a próxima vez de usar a internet (uma hora depois de cada tentativa)
    private DateTime _nextAutoInstall; // UTC: um dia depois de uma instalação que não foi adiante
    private bool _updateTicking;
    private bool _updating;           // a pessoa pediu para atualizar, ou o instalador está rodando
    private string? _downloaded;      // a versão que já foi baixada nesta execução

    /// <summary>A versão nova que se instala sozinha; null se a opção está desligada, se não há ou se já falhou uma vez.</summary>
    private UpdatePackage? AutoPackage =>
        _settings is { NotifyUpdates: true, AutoUpdate: true } && _updates!.Package is { } package && package.Version != _state.UpdateFailed
            ? package
            : null;

    /// <summary>
    /// O que já se sabe (state.json) aparece no menu ao abrir. Um relógio de minuto em minuto, a começar um minuto depois
    /// de abrir, vê se é hora de perguntar ao GitHub (uma vez por dia), de baixar ou de instalar.
    /// </summary>
    private void StartUpdateChecks()
    {
        _updates = new UpdateCheck(_state, _state.Save);
        _updater = new Updater(Path.Combine(AppPaths.DataDir, "atualizacao"));
        _updates.Changed += ShowUpdate;
        _updater.Progress += percent => _updates.Activity = $"Baixando a versão {_updates.Available}… {percent}%";
        if (Autostart.IsInstalledCopy)
            ReportLastUpdate();
        ShowUpdate();
        if (!Autostart.IsInstalledCopy)
            return;
        _updateTimer = new DispatcherTimer { Interval = TimeSpan.FromMinutes(1) };
        _updateTimer.Tick += async (_, _) => await UpdateTickAsync();
        _updateTimer.Start();
    }

    /// <summary>Logo depois de uma atualização: diz que deu certo, ou que o Visor reabriu na mesma versão.</summary>
    private void ReportLastUpdate()
    {
        if (_state.UpdateAttempt.Length == 0)
            return;
        var version = _state.UpdateAttempt;
        _state.UpdateAttempt = "";
        if (UpdateCheck.Parse(version) is { } attempted && UpdateCheck.Parse(_updates!.Current) >= attempted)
        {
            Log.Info($"Atualizado para a {_updates!.Current}");
            _tray!.ShowInfo($"{AppInfo.Name} atualizado", $"Agora você usa a versão {_updates.Current}.");
        }
        else
        {
            // Não insiste sozinho na mesma versão: fecharia e reabriria o Visor todo dia, à toa.
            _state.UpdateFailed = version;
            Log.Warn($"A atualização para a {version} não foi até o fim (ver atualizacao\\instalador.log)");
            _tray!.NotifyUpdateProblem(version);
        }
        _state.Save();
    }

    private async Task UpdateTickAsync()
    {
        if (_updateTicking || _updating)
            return;
        _updateTicking = true;
        try
        {
            _updater!.Clean(_updates!.Package);
            if (!_settings.NotifyUpdates)
                return;
            if (DateTime.UtcNow >= _nextUpdateTry)
            {
                var due = _updates.IsDue(DateTime.UtcNow);
                if (due)
                {
                    _nextUpdateTry = DateTime.UtcNow.AddHours(1);
                    await _updates.CheckAsync();
                }
                if (AutoPackage is { } wanted && !_updater.IsReady(wanted))
                {
                    _nextUpdateTry = DateTime.UtcNow.AddHours(1);
                    if (_downloaded == wanted.Version)
                    {
                        // Baixado há pouco e já sumiu: um antivírus tirou. Baixar de novo de hora em hora não adianta.
                        Log.Warn($"O instalador da {wanted.Version} sumiu depois de baixado");
                        MarkUpdateFailed(wanted);
                    }
                    else
                    {
                        await DownloadUpdateAsync(wanted);
                    }
                }
            }
            if (_updating)
                return; // a pessoa pediu no meio do download
            if (AutoPackage is not { } package)
                NotifyUpdate();
            else if (_updater.IsReady(package) && DateTime.UtcNow >= _nextAutoInstall && NobodyIsUsing())
                await InstallUpdateAsync(package);
        }
        finally
        {
            _updateTicking = false;
        }
    }

    /// <summary>
    /// Fechar e reabrir agora não atrapalha: nenhuma janela do Visor (nem miniatura, nem imagem fixada, que não voltariam),
    /// nada desenhado na tela, nenhuma captura ou gravação e a pessoa longe do PC.
    /// </summary>
    private bool NobodyIsUsing() =>
        Windows.OfType<Window>().All(w => w is Ink.InkWindow)
        && _ink is not { Active: true } && _ink?.Strokes.Count is null or 0
        && !_controller!.Busy
        && Recording.ScreenRecording.Current is null
        && !System.Windows.Interop.ComponentDispatcher.IsThreadModal
        && !Capture.DisplayState.IsFullScreenGame()
        && Native.NativeMethods.IdleTime() >= AwayTime;

    /// <summary>"Atualizar para a…" do menu, o clique no aviso, o botão das configurações ou <c>Visor.exe update</c>.</summary>
    private async Task UpdateNowAsync()
    {
        if (_updates!.Package is not { } package || !Autostart.IsInstalledCopy)
        {
            OpenPath(UpdateCheck.DownloadPage); // sem o que conferir, ou a cópia de desenvolvimento
            return;
        }
        if (_updating)
            return; // já está nisso; o andamento aparece nas configurações
        _updating = true;
        try
        {
            if (!_updater!.IsReady(package))
            {
                _tray!.ShowInfo($"Baixando a versão {package.Version}", $"Quando terminar, o {AppInfo.Name} fecha, atualiza e abre de novo.");
                if (!await DownloadUpdateAsync(package))
                {
                    _tray.NotifyUpdateProblem(package.Version);
                    return;
                }
            }
            // As perguntas de salvar vêm antes, sem o prazo de 30 s do instalador.
            if (!CloseWindowsForExit())
            {
                _tray!.ShowInfo("Atualização adiada", $"A versão {package.Version} já está baixada. Quando puder fechar as janelas do {AppInfo.Name}, peça de novo.");
                return;
            }
            if (!await InstallUpdateAsync(package))
                _tray!.NotifyUpdateProblem(package.Version);
        }
        finally
        {
            _updating = false;
        }
    }

    private async Task<bool> DownloadUpdateAsync(UpdatePackage package)
    {
        try
        {
            if (!await _updater!.DownloadAsync(package))
                return false;
            _downloaded = package.Version;
            return true;
        }
        finally
        {
            _updates!.Activity = null;
        }
    }

    /// <summary>
    /// Roda o instalador. Dando certo, ele fecha este processo, e o Visor novo conta o resultado ao abrir
    /// (<see cref="ReportLastUpdate"/>). Se o instalador saiu e este processo continua vivo, não instalou: false.
    /// </summary>
    private async Task<bool> InstallUpdateAsync(UpdatePackage package)
    {
        var updating = _updating;
        _updating = true;
        _updates!.Activity = $"Instalando a versão {package.Version}…";
        try
        {
            var tasks = Updater.CurrentTasks(Environment.ProcessPath!);
            Log.Info($"Instalando a versão {package.Version} (atalhos: {(tasks.Length > 0 ? tasks : "nenhum")})");
            _state.UpdateAttempt = package.Version;
            _state.Save();
            using var installer = await Task.Run(() => _updater!.Start(package, tasks));
            await installer.WaitForExitAsync();
            Log.Warn($"O instalador saiu sem atualizar (código {installer.ExitCode}; ver atualizacao\\instalador.log)");
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidDataException or InvalidOperationException)
        {
            Log.Error($"Não consegui rodar o instalador da {package.Version}", ex);
            if (ex is Win32Exception)
                MarkUpdateFailed(package); // o Controle Inteligente de Aplicativos ou o antivírus: amanhã é igual
        }
        finally
        {
            _updating = updating;
            _updates.Activity = null;
        }
        _nextAutoInstall = DateTime.UtcNow.AddDays(1);
        _state.UpdateAttempt = "";
        _state.Save();
        return false;
    }

    /// <summary>Esta versão não se instala mais sozinha: volta ao aviso, e a pessoa decide.</summary>
    private void MarkUpdateFailed(UpdatePackage package)
    {
        _state.UpdateFailed = package.Version;
        _state.Save();
    }

    /// <summary>O item do menu da bandeja e o da lateral das recentes, enquanto houver versão nova.</summary>
    private void ShowUpdate()
    {
        var version = _settings.NotifyUpdates ? _updates!.Available : null;
        _tray!.SetUpdate(version);
        Output.RecentWindow.UpdateVersion = version;
    }

    /// <summary>O balão, uma vez por versão. No meio de um jogo ou de uma gravação (sairia nela), espera.</summary>
    private void NotifyUpdate()
    {
        if (!_updates!.ShouldNotify || Recording.ScreenRecording.Current is not null || Capture.DisplayState.IsFullScreenGame())
            return;
        _tray!.NotifyUpdate(_updates.Available!, _updates.Current);
        _updates.MarkNotified();
    }
}
