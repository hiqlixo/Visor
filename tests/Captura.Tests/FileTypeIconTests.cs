using System.Windows.Media.Imaging;
using Captura.Infrastructure;

namespace Captura.Tests;

/// <summary>Os ícones dos tipos de imagem: um por tipo, na pasta Tipos ao lado do .exe, com os tamanhos que o Explorer usa.</summary>
public class FileTypeIconTests
{
    [Fact]
    public void EveryTypeHasItsOwnIconNextToTheExe()
    {
        // Os ícones por tipo não mudaram as extensões que o Visor abre.
        Assert.Equal(
            [".avif", ".bmp", ".gif", ".heic", ".heif", ".ico", ".jfif", ".jpeg", ".jpg", ".jxl", ".png", ".tif", ".tiff", ".webp"],
            FileAssociations.Extensions.Order());
        Assert.Equal(FileAssociations.Types.Length, FileAssociations.Types.Select(t => t.ProgId).Distinct().Count());

        Sta.Run(() =>
        {
            var exe = Path.Combine(AppContext.BaseDirectory, "Captura.exe");
            foreach (var type in FileAssociations.Types)
            {
                var icon = FileAssociations.IconFile(exe, type);
                Assert.True(File.Exists(icon), $"falta {icon}");
                using var stream = File.OpenRead(icon);
                var decoder = new IconBitmapDecoder(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
                Assert.Equal([16, 20, 24, 32, 40, 48, 64, 256], decoder.Frames.Select(f => f.PixelWidth).Order());
            }
        });
    }
}
