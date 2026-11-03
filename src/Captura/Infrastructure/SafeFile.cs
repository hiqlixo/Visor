using System.Text;

namespace Captura.Infrastructure;

/// <summary>
/// Gravação que não arrisca o arquivo que já existe: escreve tudo num temporário na mesma pasta e só
/// então troca pelo original. Se faltar disco, a energia cair ou o app fechar no meio, a foto (ou o
/// settings.json) continua inteira, na versão anterior.
/// </summary>
internal static class SafeFile
{
    public static void WriteAllBytes(string path, byte[] bytes)
    {
        var full = Path.GetFullPath(path);
        var temp = Path.Combine(Path.GetDirectoryName(full)!, $"~{Path.GetFileName(full)}.{Environment.ProcessId}.tmp");
        try
        {
            using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16, FileOptions.WriteThrough))
                stream.Write(bytes);
            if (File.Exists(full))
            {
                try
                {
                    // Replace mantém a data de criação e os atributos do original.
                    File.Replace(temp, full, destinationBackupFileName: null);
                    return;
                }
                catch (Exception ex) when (ex is IOException or PlatformNotSupportedException)
                {
                    // Alguns sistemas de arquivos (pendrive FAT, rede) não têm Replace: troca simples.
                }
            }
            File.Move(temp, full, overwrite: true);
        }
        finally
        {
            try
            {
                if (File.Exists(temp))
                    File.Delete(temp);
            }
            catch (IOException)
            {
            }
        }
    }

    public static void WriteAllText(string path, string text) => WriteAllBytes(path, Encoding.UTF8.GetBytes(text));
}
