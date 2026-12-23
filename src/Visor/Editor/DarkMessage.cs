using System.Windows;
using System.Windows.Controls;

namespace Visor.Editor;

/// <summary>
/// Pergunta ou aviso no mesmo visual escuro do editor (a MessageBox do Windows é clara e fica
/// destoando). Os botões têm o texto da ação ("Substituir", "Salvar uma cópia"), não "Sim" e "Não".
/// </summary>
internal sealed class DarkMessage : DarkDialog
{
    private MessageBoxResult _result;

    private DarkMessage(string title, string text, string? detail, (string Label, MessageBoxResult Result)[] buttons, MessageBoxResult cancel, bool destructive)
        : base(Infrastructure.AppInfo.Name)
    {
        _result = cancel;
        var panel = new StackPanel { Margin = new Thickness(24, 18, 24, 22), MaxWidth = 460 };
        panel.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        panel.Children.Add(new TextBlock { Text = text, Foreground = Dim, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) });
        if (detail is not null)
            panel.Children.Add(new TextBlock { Text = detail, Foreground = Dim, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) });
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) };
        for (var i = 0; i < buttons.Length; i++)
        {
            var (label, result) = buttons[i];
            var button = MakeButton(label, () =>
            {
                _result = result;
                DialogResult = true;
            }, accent: i == 0);
            button.Margin = new Thickness(8, 0, 0, 0);
            if (destructive && i == 0)
                MarkDestructive(button);
            // Ação que apaga ou substitui: Enter fica no Cancelar, para um Enter distraído não apagar nada.
            button.IsDefault = destructive ? result == cancel : i == 0;
            button.IsCancel = result == cancel;
            row.Children.Add(button);
        }
        panel.Children.Add(row);
        Content = panel;
    }

    /// <summary>Mostra a pergunta; o primeiro botão é o principal (Enter). Esc ou fechar devolvem <paramref name="cancel"/>.</summary>
    public static MessageBoxResult Ask(Window? owner, string title, string text, string? detail, MessageBoxResult cancel, params (string Label, MessageBoxResult Result)[] buttons) =>
        Ask(owner, title, text, detail, cancel, destructive: false, buttons);

    /// <param name="owner">null = sem janela do app aberta (um aviso de atalho global): no meio da tela e por cima das outras.</param>
    /// <param name="destructive">A ação apaga ou substitui algo: o Enter vai para o botão de cancelar.</param>
    public static MessageBoxResult Ask(Window? owner, string title, string text, string? detail, MessageBoxResult cancel, bool destructive, params (string Label, MessageBoxResult Result)[] buttons)
    {
        var dialog = new DarkMessage(title, text, detail, buttons, cancel, destructive) { Owner = owner };
        if (owner is null)
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Topmost = true;
        }
        dialog.ShowDialog();
        return dialog._result;
    }

    /// <summary>Aviso com um botão só (erro ao salvar, por exemplo).</summary>
    public static void Tell(Window owner, string title, string text) =>
        Ask(owner, title, text, null, MessageBoxResult.OK, ("OK", MessageBoxResult.OK));

    /// <summary>Só para os testes desenharem a janela fora da tela.</summary>
    internal static DarkMessage CreateForPreview(string title, string text, string? detail, bool destructive, params (string Label, MessageBoxResult Result)[] buttons) =>
        new(title, text, detail, buttons, MessageBoxResult.Cancel, destructive);
}
