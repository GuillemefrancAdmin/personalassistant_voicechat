using System.Windows.Media;
using PersonalAssistant.VoiceChat.Core.Face;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>One colour of « Affichage de la voix » as the window shows it: a round swatch (« Auto » is a blend of the
/// styles' own colours).</summary>
public sealed record DisplayColorChoice(string Id, string Label, Brush Swatch)
{
    public static IReadOnlyList<DisplayColorChoice> All { get; } = [.. VoiceDisplayColors.All.Select(o => new DisplayColorChoice(o.Id, o.Label, SwatchOf(o.Id)))];

    private static Brush SwatchOf(string id)
    {
        Brush brush;
        if (id == VoiceDisplayColors.Auto)
        {
            brush = new LinearGradientBrush(
                [new GradientStop(Color.FromRgb(255, 59, 48), 0), new GradientStop(Color.FromRgb(112, 110, 255), 0.5), new GradientStop(Color.FromRgb(251, 146, 60), 1)],
                new System.Windows.Point(0, 0), new System.Windows.Point(1, 1));
        }
        else
        {
            var c = VoiceDisplayColors.Palette(VoiceDisplays.Eye, id).Primary;
            brush = new SolidColorBrush(Color.FromRgb(c.R, c.G, c.B));
        }
        brush.Freeze();
        return brush;
    }
}
