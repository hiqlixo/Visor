using Captura.Infrastructure;
using static Captura.Native.NativeMethods;

namespace Captura.Capture;

/// <summary>Estado da tela que muda o jeito de capturar: jogo em tela cheia exclusiva e HDR.</summary>
internal static class DisplayState
{
    /// <summary>
    /// Um jogo (ou app Direct3D) em tela cheia exclusiva está na frente. Abrir a seleção por
    /// cima tiraria o jogo da tela cheia; nesse caso a captura vai direto, sem janelas.
    /// </summary>
    public static bool IsFullScreenGame() =>
        SHQueryUserNotificationState(out var state) == 0 && state == NotificationStateD3DFullScreen;

    /// <summary>
    /// Algum monitor está com HDR ligado. A captura por GDI sai em SDR e, com HDR, as cores
    /// podem ficar lavadas (a captura HDR de verdade ainda não foi feita).
    /// </summary>
    public static bool IsHdrEnabled()
    {
        try
        {
            if (GetDisplayConfigBufferSizes(QdcOnlyActivePaths, out var pathCount, out var modeCount) != 0)
                return false;
            var paths = new byte[pathCount * DisplayConfigPathInfoSize];
            var modes = new byte[modeCount * DisplayConfigModeInfoSize];
            if (QueryDisplayConfig(QdcOnlyActivePaths, ref pathCount, paths, ref modeCount, modes, IntPtr.Zero) != 0)
                return false;
            for (var i = 0; i < pathCount; i++)
            {
                // DISPLAYCONFIG_PATH_INFO: o alvo (adapterId de 8 bytes + id) começa no byte 20.
                var target = i * DisplayConfigPathInfoSize + 20;
                var packet = new byte[32];
                BitConverter.GetBytes(DisplayConfigGetAdvancedColorInfo).CopyTo(packet, 0);
                BitConverter.GetBytes(packet.Length).CopyTo(packet, 4);
                Array.Copy(paths, target, packet, 8, 12);
                // advancedColorEnabled (0x2) vale para HDR e também para o "Gerenciar cores automaticamente" (ACM)
                // de telas SDR, que liga junto o wideColorEnforced (0x4): só é HDR sem esse segundo.
                if (DisplayConfigGetDeviceInfo(packet) == 0 && (BitConverter.ToUInt32(packet, 20) & 0x6) == 0x2)
                    return true;
            }
        }
        catch (Exception ex)
        {
            Log.Error("Não consegui ler o estado de HDR", ex);
        }
        return false;
    }
}
