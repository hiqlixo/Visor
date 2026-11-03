using System.Windows.Input;

namespace Captura.Hotkeys;

/// <summary>Combinação de teclas no formato do settings.json, ex.: "Ctrl+Shift+1", "PrintScreen".</summary>
internal readonly record struct Hotkey(uint Modifiers, uint VirtualKey, string Text)
{
    public const uint ModAlt = 0x1;
    public const uint ModControl = 0x2;
    public const uint ModShift = 0x4;
    public const uint ModWin = 0x8;

    public static bool TryParse(string text, out Hotkey hotkey)
    {
        hotkey = default;
        uint modifiers = 0, vk = 0;
        foreach (var part in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (part.ToLowerInvariant())
            {
                case "ctrl" or "control":
                    modifiers |= ModControl;
                    break;
                case "alt":
                    modifiers |= ModAlt;
                    break;
                case "shift":
                    modifiers |= ModShift;
                    break;
                case "win" or "windows":
                    modifiers |= ModWin;
                    break;
                default:
                    if (vk != 0 || !TryParseKey(part, out vk))
                        return false;
                    break;
            }
        }
        if (vk == 0)
            return false;
        hotkey = new Hotkey(modifiers, vk, text);
        return true;
    }

    private static bool TryParseKey(string name, out uint vk)
    {
        vk = 0;
        if (name.ToLowerInvariant() is "printscreen" or "prtsc" or "prtscn" or "print")
        {
            vk = 0x2C; // VK_SNAPSHOT
            return true;
        }
        // Dígitos e letras: o código virtual é o próprio caractere ASCII ('1' = 0x31, 'A' = 0x41).
        if (name.Length == 1 && (char.IsAsciiDigit(name[0]) || char.IsAsciiLetter(name[0])))
        {
            vk = char.ToUpperInvariant(name[0]);
            return true;
        }
        if (name.All(char.IsAsciiDigit))
            return false; // Enum.TryParse aceitaria "12" como número cru
        if (Enum.TryParse<Key>(name, ignoreCase: true, out var key) && key != Key.None)
        {
            vk = (uint)KeyInterop.VirtualKeyFromKey(key);
            return vk != 0;
        }
        return false;
    }
}
