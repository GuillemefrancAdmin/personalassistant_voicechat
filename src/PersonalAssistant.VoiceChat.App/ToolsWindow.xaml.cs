using System.Windows;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>« Outils »: Serveur, Vérifications and Journal, with the update check and the restart, in a window of their
/// own over the main one. It shares the main view model, so closing it loses nothing: pending edits, check results and
/// update progress live there.</summary>
public partial class ToolsWindow : Window
{
    public ToolsWindow()
    {
        InitializeComponent();
        Themes.WindowAppearance.Attach(this);
    }
}
