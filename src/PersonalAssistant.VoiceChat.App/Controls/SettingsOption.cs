using System.Windows;
using System.Windows.Controls;

namespace PersonalAssistant.VoiceChat.App.Controls;

/// <summary>An option of Réglages: its control (a check box, or a label and a list) with a one- or two-line
/// <see cref="Description"/> under it, in a quieter style. While the option is disabled, <see cref="DisabledReason"/>
/// says why, under the label. The longer explanation stays in the tooltip, shown on a disabled option too.
/// Its look is the <c>SettingsOption</c> style of Styles.xaml.</summary>
public sealed class SettingsOption : ContentControl
{
    public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
        nameof(Description), typeof(string), typeof(SettingsOption), new PropertyMetadata(""));

    public static readonly DependencyProperty DisabledReasonProperty = DependencyProperty.Register(
        nameof(DisabledReason), typeof(string), typeof(SettingsOption), new PropertyMetadata(""));

    /// <summary>How far the description is indented: under the label of a check box (past the box), or flush.</summary>
    public static readonly DependencyProperty DescriptionMarginProperty = DependencyProperty.Register(
        nameof(DescriptionMargin), typeof(Thickness), typeof(SettingsOption), new PropertyMetadata(new Thickness(28, 0, 0, 4)));

    static SettingsOption()
    {
        ToolTipService.ShowOnDisabledProperty.OverrideMetadata(typeof(SettingsOption), new FrameworkPropertyMetadata(true));
        FocusableProperty.OverrideMetadata(typeof(SettingsOption), new FrameworkPropertyMetadata(false));
        IsTabStopProperty.OverrideMetadata(typeof(SettingsOption), new FrameworkPropertyMetadata(false));
    }

    public string Description
    {
        get => (string)GetValue(DescriptionProperty);
        set => SetValue(DescriptionProperty, value);
    }

    public string DisabledReason
    {
        get => (string)GetValue(DisabledReasonProperty);
        set => SetValue(DisabledReasonProperty, value);
    }

    public Thickness DescriptionMargin
    {
        get => (Thickness)GetValue(DescriptionMarginProperty);
        set => SetValue(DescriptionMarginProperty, value);
    }
}
