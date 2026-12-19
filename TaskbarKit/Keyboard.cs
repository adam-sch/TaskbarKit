using System.Runtime.InteropServices;

namespace TaskbarKit;

internal static class Keyboard
{
    public const ushort VK_LWIN = 0x5B;
    public const ushort VK_RWIN = 0x5C;
    public const ushort VK_LCONTROL = 0xA2;
    public const ushort VK_V = 0x56;

    private const int VK_SHIFT = 0x10;
    private const int VK_CONTROL = 0x11;
    private const int VK_MENU = 0x12;

    /// <summary>Modifier keys held right now (either side), as RegisterHotKey MOD_ flags.</summary>
    public static uint HeldModifiers()
    {
        uint held = 0;
        if (Native.GetAsyncKeyState(VK_CONTROL) < 0)
            held |= Native.MOD_CONTROL;
        if (Native.GetAsyncKeyState(VK_SHIFT) < 0)
            held |= Native.MOD_SHIFT;
        if (Native.GetAsyncKeyState(VK_MENU) < 0)
            held |= Native.MOD_ALT;
        if (Native.GetAsyncKeyState(VK_LWIN) < 0 || Native.GetAsyncKeyState(VK_RWIN) < 0)
            held |= Native.MOD_WIN;
        return held;
    }

    /// <summary>Presses the keys in order and releases them in reverse, as one uninterrupted sequence.</summary>
    public static bool SendChord(params ushort[] keys)
    {
        var inputs = new Native.INPUT[keys.Length * 2];
        for (int i = 0; i < keys.Length; i++)
        {
            inputs[i] = KeyEvent(keys[i], up: false);
            inputs[inputs.Length - 1 - i] = KeyEvent(keys[i], up: true);
        }

        return Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>()) == inputs.Length;
    }

    private static Native.INPUT KeyEvent(ushort key, bool up)
    {
        uint flags = up ? Native.KEYEVENTF_KEYUP : 0;
        if (key is VK_LWIN or VK_RWIN)
            flags |= Native.KEYEVENTF_EXTENDEDKEY;

        return new Native.INPUT
        {
            type = Native.INPUT_KEYBOARD,
            ki = new Native.KEYBDINPUT { wVk = key, dwFlags = flags },
        };
    }
}

internal static class Hotkey
{
    /// <summary>
    /// Parses text such as "Ctrl+Alt+F11" or "RCtrl+F13" into RegisterHotKey
    /// modifiers and a virtual key. <paramref name="sideKeys"/> lists the
    /// left- or right-specific keys that must be held when the hotkey fires.
    /// </summary>
    public static bool TryParse(string text, out uint modifiers, out uint key, out uint[] sideKeys)
    {
        modifiers = 0;
        key = 0;
        sideKeys = [];
        var sides = new List<uint>();

        foreach (string part in text.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            string name = part.Replace(" ", "").ToLowerInvariant();
            switch (name)
            {
                case "ctrl":
                case "control":
                    modifiers |= Native.MOD_CONTROL;
                    break;
                case "alt":
                    modifiers |= Native.MOD_ALT;
                    break;
                case "shift":
                    modifiers |= Native.MOD_SHIFT;
                    break;
                case "win":
                case "windows":
                    modifiers |= Native.MOD_WIN;
                    break;
                case "rctrl":
                case "rightctrl":
                    modifiers |= Native.MOD_CONTROL;
                    sides.Add(Native.VK_RCONTROL);
                    break;
                case "lctrl":
                case "leftctrl":
                    modifiers |= Native.MOD_CONTROL;
                    sides.Add(Native.VK_LCONTROL);
                    break;
                case "ralt":
                case "rightalt":
                    modifiers |= Native.MOD_ALT;
                    sides.Add(Native.VK_RMENU);
                    break;
                case "lalt":
                case "leftalt":
                    modifiers |= Native.MOD_ALT;
                    sides.Add(Native.VK_LMENU);
                    break;
                case "rshift":
                case "rightshift":
                    modifiers |= Native.MOD_SHIFT;
                    sides.Add(Native.VK_RSHIFT);
                    break;
                case "lshift":
                case "leftshift":
                    modifiers |= Native.MOD_SHIFT;
                    sides.Add(Native.VK_LSHIFT);
                    break;
                case "fn":
                    // Fn is handled inside the keyboard and never reaches Windows.
                    break;
                default:
                    if (key != 0)
                        return false;
                    key = KeyFromName(name);
                    if (key == 0)
                        return false;
                    break;
            }
        }

        sideKeys = sides.ToArray();
        return key != 0;
    }

    /// <summary>
    /// Parses a rule for which modifiers must be held with a mouse click:
    /// "Ctrl|Shift" means either one, "Ctrl+Shift" means both. Each entry of
    /// the result is one acceptable combination of MOD_ flags.
    /// </summary>
    public static uint[] ParseModifierRule(string? text)
    {
        var alternatives = new List<uint>();
        foreach (string alternative in (text ?? "").Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            uint mask = 0;
            bool valid = true;
            foreach (string part in alternative.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                switch (part.ToLowerInvariant())
                {
                    case "ctrl":
                    case "control":
                        mask |= Native.MOD_CONTROL;
                        break;
                    case "shift":
                        mask |= Native.MOD_SHIFT;
                        break;
                    case "alt":
                        mask |= Native.MOD_ALT;
                        break;
                    case "win":
                    case "windows":
                        mask |= Native.MOD_WIN;
                        break;
                    default:
                        valid = false;
                        break;
                }
            }

            if (valid && mask != 0)
                alternatives.Add(mask);
        }

        return alternatives.ToArray();
    }

    /// <summary>
    /// The virtual key for a key that is held down rather than pressed, such
    /// as "LCtrl" or "CapsLock". Modifiers keep their side: "LCtrl" is the
    /// left key only, "Ctrl" is either. Returns 0 for "none" or an unknown name.
    /// </summary>
    /// <summary>
    /// One key or two, "Ctrl+Alt", that count while all of them are held: the
    /// first in the low byte and the second in the next. 0 for "none", for an
    /// unknown name, or for more than two.
    /// </summary>
    public static int HoldKeysFromName(string? text)
    {
        string[] parts = (text ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length is 0 or > 2)
            return 0;

        uint first = HoldKeyFromName(parts[0]);
        uint second = parts.Length == 2 ? HoldKeyFromName(parts[1]) : 0;
        if (first == 0 || first > 0xff || second > 0xff || (parts.Length == 2 && second == 0))
            return 0;

        return (int)(first | (second << 8));
    }

    public static uint HoldKeyFromName(string? text)
    {
        string name = (text ?? "").Replace(" ", "").ToLowerInvariant();
        switch (name)
        {
            case "":
            case "none":
                return 0;
            case "ctrl":
            case "control":
                return 0x11;
            case "shift":
                return 0x10;
            case "alt":
                return 0x12;
            case "lctrl":
            case "leftctrl":
                return Native.VK_LCONTROL;
            case "rctrl":
            case "rightctrl":
                return Native.VK_RCONTROL;
            case "lshift":
            case "leftshift":
                return Native.VK_LSHIFT;
            case "rshift":
            case "rightshift":
                return Native.VK_RSHIFT;
            case "lalt":
            case "leftalt":
                return Native.VK_LMENU;
            case "ralt":
            case "rightalt":
                return Native.VK_RMENU;
            case "lwin":
            case "leftwin":
                return Keyboard.VK_LWIN;
            case "rwin":
            case "rightwin":
                return Keyboard.VK_RWIN;
            default:
                return KeyFromName(name);
        }
    }

    private static uint KeyFromName(string name)
    {
        switch (name)
        {
            case "backspace":
            case "bksp":
                return 0x08;
            case "tab":
                return 0x09;
            case "enter":
            case "return":
                return 0x0D;
            case "esc":
            case "escape":
                return 0x1B;
            case "space":
            case "spacebar":
                return 0x20;
            case "pgup":
            case "pageup":
                return 0x21;
            case "pgdn":
            case "pagedown":
                return 0x22;
            case "ins":
            case "insert":
                return 0x2D;
            case "del":
            case "delete":
                return 0x2E;
        }

        if (name.Length == 1 && char.IsAsciiLetterOrDigit(name[0]))
            return char.ToUpperInvariant(name[0]);

        // Names from the Windows Forms key list, such as F13, Home or Pause.
        if (!char.IsDigit(name[0]) && Enum.TryParse(name, ignoreCase: true, out Keys parsed))
            return (uint)(parsed & Keys.KeyCode);

        return 0;
    }
}
