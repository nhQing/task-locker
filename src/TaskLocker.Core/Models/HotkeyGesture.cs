using System.Globalization;
using System.Text;

namespace TaskLocker.Core.Models;

/// <summary>Phím bổ trợ. Giá trị trùng với hằng MOD_* của RegisterHotKey.</summary>
[Flags]
public enum HotkeyModifiers
{
    None = 0,
    Alt = 0x1,
    Control = 0x2,
    Shift = 0x4,
    Win = 0x8,
}

/// <summary>
/// Tổ hợp phím tắt toàn cục, ví dụ "Ctrl+Alt+X". <see cref="VirtualKey"/> là mã VK_* của Windows.
/// Hỗ trợ: A–Z, 0–9, F1–F24. Bắt buộc có ít nhất một phím bổ trợ để tránh nuốt phím gõ thường.
/// </summary>
public readonly record struct HotkeyGesture(HotkeyModifiers Modifiers, int VirtualKey)
{
    private const int VkF1 = 0x70;

    public static bool TryParse(string? text, out HotkeyGesture gesture)
    {
        gesture = default;
        if (string.IsNullOrWhiteSpace(text))
        {
            return false;
        }

        var modifiers = HotkeyModifiers.None;
        int? key = null;

        foreach (var rawPart in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            var part = rawPart.ToUpperInvariant();
            switch (part)
            {
                case "CTRL" or "CONTROL":
                    modifiers |= HotkeyModifiers.Control;
                    continue;
                case "ALT":
                    modifiers |= HotkeyModifiers.Alt;
                    continue;
                case "SHIFT":
                    modifiers |= HotkeyModifiers.Shift;
                    continue;
                case "WIN" or "WINDOWS":
                    modifiers |= HotkeyModifiers.Win;
                    continue;
            }

            if (key is not null || ParseKey(part) is not { } vk)
            {
                return false; // Hai phím chính, hoặc phím không hỗ trợ.
            }

            key = vk;
        }

        if (key is null || modifiers == HotkeyModifiers.None)
        {
            return false;
        }

        gesture = new HotkeyGesture(modifiers, key.Value);
        return true;
    }

    public override string ToString()
    {
        var sb = new StringBuilder();
        if (Modifiers.HasFlag(HotkeyModifiers.Control)) sb.Append("Ctrl+");
        if (Modifiers.HasFlag(HotkeyModifiers.Alt)) sb.Append("Alt+");
        if (Modifiers.HasFlag(HotkeyModifiers.Shift)) sb.Append("Shift+");
        if (Modifiers.HasFlag(HotkeyModifiers.Win)) sb.Append("Win+");
        sb.Append(KeyName(VirtualKey));
        return sb.ToString();
    }

    private static int? ParseKey(string part)
    {
        if (part.Length == 1 && part[0] is (>= 'A' and <= 'Z') or (>= '0' and <= '9'))
        {
            return part[0]; // VK của chữ/số trùng mã ASCII viết hoa.
        }

        if (part.Length >= 2 && part[0] == 'F'
            && int.TryParse(part.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var n)
            && n is >= 1 and <= 24)
        {
            return VkF1 + n - 1;
        }

        return null;
    }

    private static string KeyName(int vk) => vk switch
    {
        >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)vk).ToString(),
        >= VkF1 and <= VkF1 + 23 => "F" + (vk - VkF1 + 1).ToString(CultureInfo.InvariantCulture),
        _ => "0x" + vk.ToString("X2", CultureInfo.InvariantCulture),
    };
}
