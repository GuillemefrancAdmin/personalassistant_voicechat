using System.Windows.Media;
using PersonalAssistant.VoiceChat.Core.Face;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>One colour of « Affichage de la voix » as the window shows it: a round swatch (« Auto » is a blend of the
/// styles' own colours).</summary>
public sealed record DisplayColorChoice(string Id, string Label, Brush Swatch)
{
    /// <summary>What a screen reader says for the choice.</summary>
    public override string ToString() => Label;

    public static IReadOnlyList<DisplayColorChoice> All { get; } = [.. VoiceDisplayColors.All.Select(o => new DisplayColorChoice(o.Id, o.Label, SwatchOf(o.Id)))];

    private static Brush SwatchOf(string id)
    {
        Brush brush;
        if (id == VoiceDisplayColors.Auto)
        {
            // The styles' own Auto colours: the amber eye, the blue-violet orb, the ring's magenta end.
            Color Of(Rgb c) => Color.FromRgb(c.R, c.G, c.B);
            brush = new LinearGradientBrush(
                [new GradientStop(Of(VoiceDisplayColors.Palette(VoiceDisplays.Eye, id).Primary), 0),
                 new GradientStop(Of(VoiceDisplayColors.Palette(VoiceDisplays.Orb, id).Primary), 0.5),
                 new GradientStop(Of(VoiceDisplayColors.Palette(VoiceDisplays.Ring, id).Accent), 1)],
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
