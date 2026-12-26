using System.Runtime.InteropServices;
using Avalonia.Controls;

namespace MemeClipper.App.Fake;

/// <summary>Envoie à la fenêtre le message d'un changement d'écran, pour voir le rendu à 150 ou 200 % sans toucher à Windows.</summary>
internal static unsafe partial class DpiSimulator
{
    private const uint DpiChanged = 0x02E0;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect { public int Left, Top, Right, Bottom; }

    [LibraryImport("user32", EntryPoint = "SendMessageW")]
    private static partial nint SendMessage(nint window, uint message, nint wParam, Rect* lParam);

    public static void Apply(Window window, int dpi)
    {
        if (window.TryGetPlatformHandle() is not { } handle) return;
        var scale = dpi / 96d;
        var rect = new Rect { Left = 120, Top = 20, Right = 120 + (int)(window.Width * scale), Bottom = 20 + (int)(window.Height * scale) };
        SendMessage(handle.Handle, DpiChanged, dpi | (dpi << 16), &rect);
    }
}
