using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.App.Properties;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>One setting of the « Serveur » view: its label, the value saved for the next start, and the value being
/// edited (<see cref="Value"/>), saved with « Enregistrer ».</summary>
public sealed partial class ServerSettingViewModel(ServerSetting setting, MainViewModel owner) : ObservableObject
{
    public string Key { get; } = setting.Info.Key;
    public string Label { get; } = setting.Info.Label;

    /// <summary>What a screen reader says for its row (an item's name is its text).</summary>
    public override string ToString() => Label;
    public string Group { get; } = setting.Info.Group;
    public SettingKind Kind { get; } = setting.Info.Kind;
    /// <summary>The tooltip: what it does, what value it takes, its default.</summary>
    public string Help { get; } = setting.Info.Help;
    /// <summary>The value saved for the next start (environment &lt; .env &lt; the user's overrides).</summary>
    public string Saved { get; } = setting.Value;
    /// <summary>The user changed it in this view before: « Rétablir » brings back .env's value or the default.</summary>
    public bool Overridden { get; } = setting.Overridden;
    /// <summary>Saved, but the running app still uses the old value until it restarts.</summary>
    public bool PendingRestart { get; } = setting.PendingRestart;

    public bool IsBool => Kind == SettingKind.Bool;
    public bool IsPrompt => Kind == SettingKind.Prompt;
    public bool IsSecret => Kind == SettingKind.Secret;
    /// <summary>A one-line box: text, numbers, and a key once shown.</summary>
    public bool IsLine => Kind is SettingKind.Text or SettingKind.Number || (IsSecret && Revealed);
    /// <summary>A key not shown: dots, and « Afficher ».</summary>
    public bool IsMasked => IsSecret && !Revealed;
    public string MaskedText => Value.Length == 0 ? Strings.ServerSetting_Vide : SettingsCatalog.Mask(Value);

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsModified), nameof(BoolValue), nameof(MaskedText))]
    public partial string Value { get; set; } = setting.Value;

    /// <summary>The checkbox of an on/off setting.</summary>
    public bool BoolValue
    {
        get => Value.Trim().ToLowerInvariant() is "1" or "true" or "yes" or "on";
        set => Value = value ? "true" : "false";
    }

    [ObservableProperty, NotifyPropertyChangedFor(nameof(IsLine), nameof(IsMasked))]
    public partial bool Revealed { get; set; }

    /// <summary>Edited and not saved yet.</summary>
    public bool IsModified => Value != Saved;

    partial void OnValueChanged(string value) => owner.ServerSettingEdited();

    /// <summary>« Afficher » / « Masquer » on a key.</summary>
    [RelayCommand]
    private void ToggleReveal() => Revealed = !Revealed;

    /// <summary>« Rétablir »: removes the user's override, back to .env's value or the default.</summary>
    [RelayCommand]
    private void Reset() => owner.ResetServerSetting(this);
}
