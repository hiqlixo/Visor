using System.Reflection;
using System.Text.RegularExpressions;
using System.Windows.Media;

namespace Visor.Ui;

/// <summary>
/// As cores das janelas do app, num lugar só: cinzas puxados para o azul do ícone, do mais fundo (a área em volta da
/// imagem) ao mais alto (botão sob o mouse), e um acento, o índigo entre o azul e o violeta do ícone. O acento fica
/// para o que está ligado e para a ação principal. As cores de desenho (<c>EditorPalette</c>) não são daqui.
/// No XAML lido em tempo de execução (<see cref="Theme.Parse"/>), <c>@Nome@</c> vira a cor.
/// </summary>
internal static partial class Palette
{
    /// <summary>Em volta da imagem no editor e dentro das miniaturas.</summary>
    public static readonly Color Well = Rgb(0x111217);

    /// <summary>Campos de digitar e o trilho das opções lado a lado.</summary>
    public static readonly Color Sunken = Rgb(0x14151B);

    /// <summary>Laterais de navegação.</summary>
    public static readonly Color Sidebar = Rgb(0x16171D);

    /// <summary>Fundo das janelas.</summary>
    public static readonly Color Window = Rgb(0x1B1C23);

    /// <summary>Barras de ferramentas (e a barra de título em cima delas).</summary>
    public static readonly Color Bar = Rgb(0x1F2028);

    /// <summary>Cartões sobre o fundo das janelas.</summary>
    public static readonly Color Card = Rgb(0x23252E);

    /// <summary>Menus, dicas e painéis flutuantes.</summary>
    public static readonly Color Popup = Rgb(0x262832);

    /// <summary>Botões comuns.</summary>
    public static readonly Color Control = Rgb(0x31333F);

    /// <summary>Botões comuns sob o mouse; a opção escolhida entre as lado a lado.</summary>
    public static readonly Color ControlHover = Rgb(0x3D404E);

    /// <summary>Linhas que separam.</summary>
    public static readonly Color Line = Rgb(0x2D2F3A);

    /// <summary>Contorno do que se clica ou flutua.</summary>
    public static readonly Color LineStrong = Rgb(0x424555);

    public static readonly Color Accent = Rgb(0x5465F0);

    public static readonly Color AccentHover = Rgb(0x6273F5);

    /// <summary>Ferramenta escolhida e item marcado: o acento sobre a barra, sem competir com a ação principal.</summary>
    public static readonly Color AccentSoft = Color.FromArgb(0x73, 0x54, 0x65, 0xF0);

    /// <summary>O acento em texto e ícone pequeno (o cheio some no fundo escuro).</summary>
    public static readonly Color AccentText = Rgb(0xAAB4FF);

    /// <summary>Apagar, substituir, parar a gravação.</summary>
    public static readonly Color Danger = Rgb(0xD5383E);

    public static readonly Color Warning = Rgb(0xFBBF24);

    /// <summary>Texto de apoio.</summary>
    public static readonly Color TextDim = Rgb(0xB3B6C5);

    /// <summary>Notas e o que está vazio.</summary>
    public static readonly Color TextFaint = Rgb(0x9093A6);

    /// <summary>Véu do que está sob o mouse nas barras e listas.</summary>
    public static readonly Color Hover = Color.FromArgb(0x1C, 0xC8, 0xCE, 0xFF);

    /// <summary>Troca cada <c>@Nome@</c> pela cor de mesmo nome (#AARRGGBB).</summary>
    public static string Fill(string xaml) => Name().Replace(xaml, match =>
        typeof(Palette).GetField(match.Groups[1].Value, BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is Color color
            ? color.ToString(System.Globalization.CultureInfo.InvariantCulture)
            : throw new ArgumentException($"Cor desconhecida no tema: {match.Value}"));

    private static Color Rgb(int value) => Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);

    [GeneratedRegex("@([A-Za-z]+)@")]
    private static partial Regex Name();
}
