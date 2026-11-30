using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Avalonia.Controls;

namespace SprueGoblin.App.Services;

/// <summary>
/// Colours the native Windows title bar to match the app. Without it the title bar takes the user's
/// Windows accent colour (often blue), which clashes with the purple surfaces. Keeping the native title
/// bar keeps snap layouts and the system buttons. Windows 11 only; older versions ignore the attributes.
/// </summary>
public static partial class WindowCaption
{
    // DWMWINDOWATTRIBUTE values from dwmapi.h (Windows 11 build 22000 and later).
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    /// <summary>Applies the panel colour and the app's text colour to <paramref name="window"/>'s title bar.</summary>
    public static void ApplyBrandColors(Window window)
    {
        if (!OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000))
        {
            return;
        }

        nint handle = window.TryGetPlatformHandle()?.Handle ?? 0;
        if (handle == 0)
        {
            return;
        }

        // Same values as PanelColor and TextColor in Styles/Tokens.axaml.
        SetColor(handle, DwmwaCaptionColor, red: 0x17, green: 0x12, blue: 0x21);
        SetColor(handle, DwmwaBorderColor, red: 0x17, green: 0x12, blue: 0x21);
        SetColor(handle, DwmwaTextColor, red: 0xf3, green: 0xee, blue: 0xfa);
    }

    [SupportedOSPlatform("windows10.0.22000")]
    private static void SetColor(nint handle, int attribute, byte red, byte green, byte blue)
    {
        // COLORREF is 0x00BBGGRR.
        int colorRef = red | (green << 8) | (blue << 16);
        DwmSetWindowAttribute(handle, attribute, ref colorRef, sizeof(int));
    }

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
