using System.Windows;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>« Réglages »: the options, a page per group (Écoute, Réponse, Web, Apparence, Mises à jour), in a window of
/// their own over the main one. It shares the main view model: closing it loses nothing, and the page is kept.</summary>
public partial class SettingsWindow : Window
{
    public SettingsWindow()
    {
        InitializeComponent();
        Themes.WindowAppearance.Attach(this);
    }
}
