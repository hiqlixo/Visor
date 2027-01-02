using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Visor.Recording;

namespace Visor.Editor;

/// <summary>
/// Monta o GIF editado mostrando o andamento, com Cancelar. Cada quadro é desenhado na thread da janela (o WPF exige) e
/// codificado em segundo plano; entre um e outro a janela responde. Antes, um GIF grande travava o editor até o fim.
/// </summary>
internal sealed class GifProgressDialog : DarkDialog
{
    private readonly EditorDocument _document;
    private readonly ProgressBar _bar;
    private readonly TextBlock _text;
    private bool _canceled, _finished;
    private byte[]? _gif;
    private Exception? _error;

    private GifProgressDialog(EditorDocument document, string title)
        : base(title)
    {
        _document = document;
        _bar = new ProgressBar { Width = 320, Height = 6, Maximum = document.FrameCount, Foreground = Accent, Background = Plain, BorderThickness = new Thickness(0) };
        _text = new TextBlock { Foreground = Dim, Margin = new Thickness(0, 0, 0, 10) };
        var cancel = MakeButton("Cancelar", Cancel, accent: false);
        cancel.IsCancel = true;
        cancel.HorizontalAlignment = HorizontalAlignment.Right;
        cancel.Margin = new Thickness(0, 16, 0, 0);
        Content = new StackPanel { Margin = new Thickness(22, 18, 22, 18), Children = { _text, _bar, cancel } };
        ShowFrame(0);
        // Pelo Dispatcher, para o "await" voltar para a thread da janela.
        Loaded += (_, _) => Dispatcher.InvokeAsync(Run, DispatcherPriority.Background);
    }

    /// <summary>Chamado a cada quadro pronto; os testes usam para cancelar no meio.</summary>
    internal static Action<GifProgressDialog, int>? FrameDone { get; set; }

    /// <summary>O GIF pronto, ou null se a pessoa cancelou. Um erro ao montar sai como exceção.</summary>
    public static byte[]? Encode(Window owner, EditorDocument document, string title)
    {
        var dialog = new GifProgressDialog(document, title) { Owner = owner };
        dialog.ShowDialog();
        if (dialog._error is { } error)
            throw new InvalidOperationException(error.Message, error);
        return dialog._gif;
    }

    internal void Cancel() => _canceled = true;

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (_finished)
            return;
        // Esc, Cancelar ou o X: o quadro em andamento termina, e a janela fecha sozinha.
        _canceled = true;
        e.Cancel = true;
    }

    private void ShowFrame(int done)
    {
        _bar.Value = done;
        _text.Text = $"Quadro {Math.Min(done + 1, _document.FrameCount)} de {_document.FrameCount}";
    }

    private async Task Run()
    {
        try
        {
            var (width, height) = _document.OutputSize;
            var alpha = EditorRenderer.HasAlpha(_document);
            using var output = new MemoryStream();
            var writer = new GifWriter(output, width, height, transparency: alpha);
            var bgra = new byte[width * height * 4];
            var time = TimeSpan.Zero;
            for (var i = 0; i < _document.FrameCount && !_canceled; i++)
            {
                EditorWindow.CopyFrame(_document, i, bgra, width, alpha);
                var at = time;
                await Task.Run(() => writer.Add(bgra, at));
                time += _document.Animation?.Delays[i] ?? TimeSpan.Zero;
                ShowFrame(i + 1);
                FrameDone?.Invoke(this, i);
                await Dispatcher.Yield(DispatcherPriority.Background); // a barra desenha, e o clique em Cancelar chega
            }
            if (!_canceled)
            {
                writer.Finish(time);
                _gif = output.ToArray();
            }
        }
        catch (Exception ex)
        {
            _error = ex;
        }
        _finished = true;
        Close();
    }
}
