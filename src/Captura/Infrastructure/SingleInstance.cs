using System.IO.Pipes;
using Captura.Native;

namespace Captura.Infrastructure;

/// <summary>
/// Garante uma instância por sessão do Windows. As seguintes repassam o comando
/// (ex.: <c>Captura.exe fullscreen</c>) para a primeira por um named pipe que só
/// aceita processos do mesmo usuário.
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private static readonly string Id = $"Captura-{Environment.UserName}";
    private readonly Mutex _mutex;
    private readonly CancellationTokenSource _cts = new();

    public SingleInstance()
    {
        _mutex = new Mutex(initiallyOwned: true, $@"Local\{Id}", out var createdNew);
        IsFirst = createdNew;
    }

    public bool IsFirst { get; }

    /// <summary>Disparado numa thread de fundo; quem assina deve voltar para a interface.</summary>
    public event Action<string>? CommandReceived;

    public void StartListening() => _ = ListenAsync(_cts.Token);

    public bool SendToFirst(string command)
    {
        try
        {
            // Repassa o direito de vir para a frente: sem isso, a seleção aberta pela linha de comando não ganha o foco.
            NativeMethods.AllowSetForegroundWindow(-1);
            using var client = new NamedPipeClientStream(".", Id, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            client.Connect(2000);
            using var writer = new StreamWriter(client) { AutoFlush = true };
            writer.WriteLine(command);
            return true;
        }
        catch (Exception ex)
        {
            Log.Error($"Não consegui falar com a instância aberta (comando '{command}')", ex);
            return false;
        }
    }

    private async Task ListenAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            try
            {
                await using var server = new NamedPipeServerStream(Id, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                    PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await server.WaitForConnectionAsync(ct);
                using var reader = new StreamReader(server);
                var line = await reader.ReadLineAsync(ct);
                if (!string.IsNullOrWhiteSpace(line))
                    CommandReceived?.Invoke(line.Trim());
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                Log.Error("Falha no canal de comandos", ex);
                await Task.Delay(500, CancellationToken.None);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        if (IsFirst)
        {
            try
            {
                _mutex.ReleaseMutex();
            }
            catch (ApplicationException)
            {
                // Chamado fora da thread dona: o Windows libera o mutex quando o processo termina.
            }
        }
        _mutex.Dispose();
    }
}
