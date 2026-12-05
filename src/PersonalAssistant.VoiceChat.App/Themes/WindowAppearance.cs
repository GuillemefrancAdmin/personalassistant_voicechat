using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using PersonalAssistant.VoiceChat.Core.Presentation;

namespace PersonalAssistant.VoiceChat.App.Themes;

/// <summary>The frame of an app window on Windows 11: a title bar in the theme's colours and the Mica backdrop behind the
/// content. When Mica is not available (Windows 10, or « Effets de transparence » off) the window keeps its solid themed
/// background. Attach it to every window; it follows theme changes.</summary>
internal static class WindowAppearance
{
    private const int UseImmersiveDarkMode = 20;
    private const int SystemBackdropType = 38;
    private const int BackdropMica = 2;
    private const int BackdropNone = 1;

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(IntPtr hwnd, ref Margins margins);

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins
    {
        public int Left, Right, Top, Bottom;
    }

    /// <summary>Keeps <paramref name="window"/>'s frame in step with the theme from the moment its handle exists.</summary>
    public static void Attach(Window window)
    {
        void Reapply(string _) => Apply(window);
        window.SourceInitialized += (_, _) =>
        {
            Apply(window);
            ThemeService.AppliedChanged += Reapply;
        };
        window.Closed += (_, _) => ThemeService.AppliedChanged -= Reapply;
    }

    /// <summary>True when the windows currently use the Mica backdrop.</summary>
    public static bool MicaInUse => BackdropPolicy.UseMica(Environment.OSVersion.Version.Build, WindowsTheme.TransparencyEnabled());

    private static void Apply(Window window)
    {
        var hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        var dark = ThemeService.Applied != ThemeChoices.Light ? 1 : 0;
        DwmSetWindowAttribute(hwnd, UseImmersiveDarkMode, ref dark, sizeof(int));

        var mica = MicaInUse;
        var backdrop = mica ? BackdropMica : BackdropNone;
        DwmSetWindowAttribute(hwnd, SystemBackdropType, ref backdrop, sizeof(int));
        var margins = mica ? new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 } : new Margins();
        DwmExtendFrameIntoClientArea(hwnd, ref margins);
        if (HwndSource.FromHwnd(hwnd)?.CompositionTarget is { } target)
            target.BackgroundColor = mica ? Colors.Transparent : SystemColors.WindowColor;

        // Mica shows through only where the window paints nothing: panels keep their own (translucent) token backgrounds.
        if (mica) window.Background = Brushes.Transparent;
        else window.SetResourceReference(Window.BackgroundProperty, "WindowBg");
    }
}
