using System.Windows;

namespace PersonalAssistant.VoiceChat.App;

/// <summary>« Mise en route »: the guided first start, in a window of its own over the main one. Closing it ends the setup
/// (remembered as done); the steps live in the main view model.</summary>
public partial class SetupWindow : Window
{
    public SetupWindow()
    {
        InitializeComponent();
        Themes.WindowAppearance.Attach(this);
    }
}
