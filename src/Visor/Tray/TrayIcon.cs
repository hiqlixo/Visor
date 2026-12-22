using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using Visor.Output;
using Visor.Settings;

namespace Visor.Tray;

/// <summary>Ícone e menu na bandeja. Usa o NotifyIcon do WinForms, que já vem com o .NET.</summary>
internal sealed class TrayIcon : IDisposable
{
    private readonly NotifyIcon _icon;
    private readonly ContextMenuStrip _menu;
    private readonly Dictionary<string, ToolStripMenuItem> _items;
    private string? _balloonFile;    // mostrado no Explorer se a notificação for clicada
    private string? _balloonCommand; // ou o comando que o clique nela roda

    public TrayIcon(AppSettings settings)
    {
        (_menu, _items) = BuildMenu(command => CommandRequested?.Invoke(command));
        UpdateShortcuts(settings);

        _icon = new NotifyIcon
        {
            Icon = LoadIcon(),
            Text = $"{Infrastructure.AppInfo.Name}\nClique: capturas recentes · botão direito: menu",
            ContextMenuStrip = _menu,
            Visible = true,
        };
        // Clique esquerdo abre as capturas recentes, como no ShareX; o direito, o menu (o NotifyIcon já faz isso).
        _icon.MouseUp += (_, e) =>
        {
            if (e.Button == MouseButtons.Left)
                CommandRequested?.Invoke("recent");
        };
        _icon.BalloonTipClicked += (_, _) =>
        {
            if (_balloonFile is not null)
                CaptureOutput.RevealInExplorer(_balloonFile);
            else if (_balloonCommand is not null)
                CommandRequested?.Invoke(_balloonCommand);
        };
    }

    public event Action<string>? CommandRequested;

    public void UpdateShortcuts(AppSettings settings) => UpdateShortcuts(_items, settings);

    public void ShowInfo(string title, string text, string? file = null) => Show(title, text, ToolTipIcon.Info, file);

    public void ShowError(string title, string text) => Show(title, text, ToolTipIcon.Warning, null);

    /// <summary>O aviso de versão nova; clicar nele atualiza.</summary>
    public void NotifyUpdate(string version, string current) =>
        Show($"{Infrastructure.AppInfo.Name} {version} disponível", $"Você usa a {current}. Clique aqui para atualizar: o {Infrastructure.AppInfo.Name} fecha e abre de novo sozinho.",
            ToolTipIcon.Info, null, MenuCommands.Update.Command);

    /// <summary>A atualização não foi adiante; clicar abre a página para a pessoa baixar o instalador.</summary>
    public void NotifyUpdateProblem(string version) =>
        Show($"Não deu para atualizar para a {version}", "Nada mudou nesta versão. Clique aqui para baixar o instalador e rodar à mão.",
            ToolTipIcon.Warning, null, "downloads");

    /// <summary>O item "Atualizar para a…" do menu; null esconde.</summary>
    public void SetUpdate(string? version) => SetUpdate(_items, version);

    private void Show(string title, string text, ToolTipIcon kind, string? file, string? command = null)
    {
        _balloonFile = file;
        _balloonCommand = command;
        _icon.ShowBalloonTip(5000, title, text, kind);
    }

    /// <summary>
    /// O menu, escuro e com ícones (Segoe Fluent Icons), como os do Windows 11. Separado do ícone
    /// para os testes poderem desenhá-lo sem pôr nada na bandeja.
    /// </summary>
    internal static (ContextMenuStrip Menu, Dictionary<string, ToolStripMenuItem> Items) BuildMenu(Action<string> run)
    {
        var menu = new ContextMenuStrip
        {
            Renderer = new DarkRenderer(),
            Font = new Font("Segoe UI", 9.5f),
            ShowImageMargin = true,
            Padding = new Padding(4),
        };
        var scale = menu.DeviceDpi / 96f;
        menu.ImageScalingSize = new Size((int)(16 * scale), (int)(16 * scale));
        menu.HandleCreated += (_, _) => Ui.Theme.RoundCorners(menu.Handle);
        var items = new Dictionary<string, ToolStripMenuItem>();

        void Item(ToolStripItemCollection target, MenuCommand command)
        {
            var item = new ToolStripMenuItem(command.Label, Glyph(command.Glyph, menu.ImageScalingSize.Width)) { Padding = new Padding(0, 5, 0, 5) };
            item.Click += async (_, _) =>
            {
                // Espera o menu sumir da tela antes de congelar a imagem.
                if (command.Capture)
                    await Task.Delay(250);
                run(command.Command);
            };
            target.Add(item);
            items[command.Command] = item;
        }

        var all = menu.Items;
        foreach (var command in MenuCommands.Captures)
            Item(all, command);
        var delayed = new ToolStripMenuItem("Com atraso", Glyph(MenuCommands.DelayedGlyph, menu.ImageScalingSize.Width)) { Padding = new Padding(0, 5, 0, 5) };
        delayed.DropDown.Renderer = menu.Renderer;
        delayed.DropDown.Padding = new Padding(4);
        delayed.DropDown.HandleCreated += (_, _) => Ui.Theme.RoundCorners(delayed.DropDown.Handle);
        all.Add(delayed);
        foreach (var command in MenuCommands.Delayed)
            Item(delayed.DropDownItems, command);
        all.Add(new ToolStripSeparator());
        foreach (var command in MenuCommands.Tools)
            Item(all, command);
        all.Add(new ToolStripSeparator());
        foreach (var command in MenuCommands.Images)
            Item(all, command);
        Item(all, MenuCommands.Recent);
        Item(all, MenuCommands.Folder);
        all.Add(new ToolStripSeparator());
        Item(all, MenuCommands.Update);
        SetUpdate(items, null);
        Item(all, MenuCommands.Settings);
        Item(all, MenuCommands.Quit);
        return (menu, items);
    }

    internal static void SetUpdate(Dictionary<string, ToolStripMenuItem> items, string? version)
    {
        var item = items[MenuCommands.Update.Command];
        item.Available = version is not null;
        if (version is not null)
            item.Text = MenuCommands.UpdateLabel(version);
    }

    internal static void UpdateShortcuts(Dictionary<string, ToolStripMenuItem> items, AppSettings settings)
    {
        foreach (var (command, item) in items)
            item.ShortcutKeyDisplayString = MenuCommands.Shortcut(settings, command);
        foreach (var command in MenuCommands.Delayed)
            items[command.Command].Text = MenuCommands.DelayedLabel(command, settings.DelaySeconds);
    }

    /// <summary>Um ícone da fonte Segoe Fluent Icons desenhado em branco.</summary>
    private static Bitmap Glyph(char glyph, int size)
    {
        var bitmap = new Bitmap(size, size);
        using var g = Graphics.FromImage(bitmap);
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        using var font = new Font("Segoe Fluent Icons", size * 0.75f, GraphicsUnit.Pixel);
        using var brush = new SolidBrush(Color.FromArgb(235, 255, 255, 255));
        using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(glyph.ToString(), font, brush, new RectangleF(0, 0, size, size), format);
        return bitmap;
    }

    private static Icon LoadIcon()
    {
        using var stream = typeof(TrayIcon).Assembly.GetManifestResourceStream("Visor.ico")
            ?? throw new InvalidOperationException("Ícone embutido não encontrado");
        return new Icon(stream, SystemInformation.SmallIconSize);
    }

    public void Dispose()
    {
        _icon.Visible = false; // senão o ícone fica "fantasma" na bandeja até passar o mouse
        _icon.Icon?.Dispose();
        _icon.Dispose();
        _menu.Dispose();
    }

    /// <summary>Menu escuro com a linha sob o mouse arredondada, como no Windows 11.</summary>
    private sealed class DarkRenderer() : ToolStripProfessionalRenderer(new DarkColors())
    {
        private static readonly Color Background = Color.FromArgb(0x2B, 0x2B, 0x2B);
        private static readonly Color Hover = Color.FromArgb(0x3D, 0x3D, 0x3D);
        private static readonly Color Line = Color.FromArgb(0x40, 0x40, 0x40);
        private static readonly Color Dim = Color.FromArgb(0x9A, 0x9A, 0x9A);

        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e)
        {
            using var brush = new SolidBrush(Background);
            e.Graphics.FillRectangle(brush, e.AffectedBounds);
        }

        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawRectangle(pen, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }

        protected override void OnRenderImageMargin(ToolStripRenderEventArgs e)
        {
        }

        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled)
                return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = Rounded(new Rectangle(2, 0, e.Item.Width - 5, e.Item.Height - 1), 5);
            using var brush = new SolidBrush(Hover);
            e.Graphics.FillPath(brush, path);
        }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            // O mesmo método desenha o nome e o atalho; o atalho fica mais apagado.
            var shortcut = e.Item is ToolStripMenuItem item && e.Text == item.ShortcutKeyDisplayString;
            var color = !e.Item.Enabled ? Color.Gray : shortcut ? Dim : Color.White;
            // Com a folga em cima e embaixo de cada linha, o WinForms põe o texto no alto (2 a 4 px
            // acima do ícone): centra na altura da linha inteira, como o ícone. O 1 px a menos compensa
            // o espaço do descendente (g, ç), que deixaria as maiúsculas um pouco abaixo do meio do ícone.
            var bounds = new Rectangle(e.TextRectangle.X, -1, e.TextRectangle.Width, e.Item.Height);
            var flags = (e.TextFormat & ~TextFormatFlags.Bottom) | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine;
            TextRenderer.DrawText(e.Graphics, e.Text, e.TextFont, bounds, color, flags);
        }

        protected override void OnRenderItemImage(ToolStripItemImageRenderEventArgs e)
        {
            if (e.Image is null)
                return;
            var image = e.ImageRectangle;
            e.Graphics.DrawImage(e.Image, new Rectangle(image.X, (e.Item.Height - image.Height) / 2, image.Width, image.Height));
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            using var pen = new Pen(Line);
            var y = e.Item.Height / 2;
            e.Graphics.DrawLine(pen, 8, y, e.Item.Width - 8, y);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Color.White;
            base.OnRenderArrow(e);
        }

        private static GraphicsPath Rounded(Rectangle r, int radius)
        {
            var path = new GraphicsPath();
            var d = radius * 2;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        private static readonly Color Background = Color.FromArgb(0x2B, 0x2B, 0x2B);

        public override Color ToolStripDropDownBackground => Background;

        public override Color ImageMarginGradientBegin => Background;

        public override Color ImageMarginGradientMiddle => Background;

        public override Color ImageMarginGradientEnd => Background;

        public override Color MenuBorder => Color.FromArgb(0x40, 0x40, 0x40);

        public override Color MenuItemBorder => Color.Transparent;

        public override Color MenuItemSelected => Color.FromArgb(0x3D, 0x3D, 0x3D);
    }
}
