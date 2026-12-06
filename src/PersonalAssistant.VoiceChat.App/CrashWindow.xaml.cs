using System.Windows;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>« Un problème est survenu »: shown when an unexpected error on the window's thread was survived, with the report
/// under « Détails » and Continuer, Redémarrer, Ouvrir le journal, Copier le rapport.</summary>
public partial class CrashWindow : Window
{
    public CrashWindow()
    {
        InitializeComponent();
        Themes.WindowAppearance.Attach(this);
    }
}
