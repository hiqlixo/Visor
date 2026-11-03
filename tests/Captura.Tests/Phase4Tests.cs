using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Captura.Capture;
using Captura.Native;
using Captura.Scrolling;

namespace Captura.Tests;

[Collection(WindowTests.Name)]
public class Phase4Tests
{
    [Fact]
    public void InputStructHasTheSizeWindowsExpects()
    {
        // SendInput recusa a chamada se o tamanho não for o do INPUT nativo (40 bytes em 64 bits).
        Assert.Equal(40, Marshal.SizeOf<NativeMethods.Input>());
    }

    [Fact]
    public void ReadsDisplayStateWithoutErrors()
    {
        // O valor depende da máquina (HDR desligado e nenhum jogo em tela cheia, hoje); aqui só
        // importa que a leitura funcione.
        _ = DisplayState.IsHdrEnabled();
        _ = DisplayState.IsFullScreenGame();
    }

    [Fact]
    public void RendersTheScrollPanelOffScreen()
    {
        Sta.Run(() =>
        {
            var folder = Path.Combine(Path.GetTempPath(), "Captura-testes");
            Directory.CreateDirectory(folder);
            var panel = new ScrollPanel { Left = -20000, Top = -20000 };
            panel.Update(2340, "Continue rolando; Enter conclui");
            panel.Show();
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ApplicationIdle, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
            try
            {
                var target = new RenderTargetBitmap((int)panel.ActualWidth, (int)panel.ActualHeight, 96, 96, PixelFormats.Pbgra32);
                target.Render(panel);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(target));
                using var stream = File.Create(Path.Combine(folder, "painel-rolagem.png"));
                encoder.Save(stream);
            }
            finally
            {
                panel.Close();
            }
        });
    }
}
