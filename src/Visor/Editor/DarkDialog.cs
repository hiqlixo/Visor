using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Visor.Editor;

/// <summary>Base das janelinhas do editor (redimensionar, ajustes): fundo e barra de título escuros, botões arredondados.</summary>
internal abstract class DarkDialog : Window
{
    protected static readonly Brush Accent = Ui.Theme.Accent;
    protected static readonly Brush Plain = Ui.Theme.Control;

    protected DarkDialog(string title)
    {
        Title = title;
        SizeToContent = SizeToContent.WidthAndHeight;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        Background = Ui.Theme.Window;
        Foreground = Brushes.White;
        FontFamily = new FontFamily("Segoe UI");
        FontSize = 13;
        UseLayoutRounding = true;
        // Dicas, barras de rolagem, controles deslizantes e menus escuros.
        Ui.Theme.Use(this);
        SourceInitialized += (_, _) => Ui.Theme.DarkTitleBar(this, CaptionColor);
    }

    /// <summary>A cor da barra de título: a do fundo, para a janela parecer uma peça só.</summary>
    protected virtual Color CaptionColor => Ui.Palette.Window;

    protected static Brush Dim => Ui.Theme.Dim;

    protected static Button MakeButton(string text, Action click, bool accent)
    {
        var button = new Button { Content = text };
        Paint(button, accent ? Accent : Plain);
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>O nome à esquerda e a chave liga/desliga à direita.</summary>
    protected static System.Windows.Controls.Primitives.ToggleButton MakeToggle(string text, string tooltip, Action changed)
    {
        var toggle = new System.Windows.Controls.Primitives.ToggleButton { Content = text, ToolTip = tooltip, Style = Ui.Theme.LabeledSwitch };
        toggle.Checked += (_, _) => changed();
        toggle.Unchecked += (_, _) => changed();
        return toggle;
    }

    /// <summary>Opções lado a lado em que só uma fica escolhida (como abas). <paramref name="changed"/> recebe a posição escolhida.</summary>
    protected static Ui.ChoicePanel MakeChoice(string[] labels, int selected, Action<int> changed, string?[]? tooltips = null)
    {
        var panel = new Ui.ChoicePanel();
        for (var i = 0; i < labels.Length; i++)
        {
            var index = i;
            var option = new RadioButton { Content = labels[i], ToolTip = tooltips?[i], Style = Ui.Theme.Choice, IsChecked = i == selected };
            option.Checked += (_, _) => changed(index);
            panel.Children.Add(option);
        }
        return panel;
    }

    /// <summary>Botão de apagar ou substituir: vermelho, para não parecer a escolha segura.</summary>
    protected static void MarkDestructive(Button button) => button.Background = Ui.Theme.Danger;

    private static void Paint(Button button, Brush background)
    {
        button.Style = Ui.Theme.Button;
        button.Background = background;
    }
}
