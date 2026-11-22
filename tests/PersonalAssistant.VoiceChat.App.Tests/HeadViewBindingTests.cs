using System.ComponentModel;
using System.Reflection;
using System.Windows.Data;
using PersonalAssistant.VoiceChat.App.Controls;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>A turn made in the view (mouse or keys) reaches the view model, so get_state reports it.</summary>
public sealed class HeadViewBindingTests
{
    private sealed class Source : INotifyPropertyChanged
    {
        private double _yaw, _pitch;
        public double HeadYaw { get => _yaw; set { _yaw = value; PropertyChanged?.Invoke(this, new(nameof(HeadYaw))); } }
        public double HeadPitch { get => _pitch; set { _pitch = value; PropertyChanged?.Invoke(this, new(nameof(HeadPitch))); } }
        public event PropertyChangedEventHandler? PropertyChanged;
    }

    private static void OnSta(Action action)
    {
        Exception? error = null;
        var t = new Thread(() => { try { action(); } catch (Exception e) { error = e; } });
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
        t.Join();
        if (error is not null) throw new AggregateException(error);
    }

    [Fact]
    public void A_turn_in_the_view_reaches_the_source_and_pitch_is_clamped() => OnSta(() =>
    {
        var source = new Source();
        var view = new Head3DView { DataContext = source };
        view.SetBinding(Head3DView.TurnYawProperty, new Binding(nameof(Source.HeadYaw)));
        view.SetBinding(Head3DView.TurnPitchProperty, new Binding(nameof(Source.HeadPitch)));
        var setTurn = typeof(Head3DView).GetMethod("SetTurn", BindingFlags.NonPublic | BindingFlags.Instance)!;

        setTurn.Invoke(view, [30.0, 60.0]);
        Assert.Equal(30, source.HeadYaw);
        Assert.Equal(35, view.TurnPitch);
        Assert.Equal(35, source.HeadPitch);

        source.HeadYaw = -90; // an agent's turn_head
        Assert.Equal(-90, view.TurnYaw);
    });
}
