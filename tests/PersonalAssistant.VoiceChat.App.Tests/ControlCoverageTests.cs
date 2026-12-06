using System.Reflection;
using CommunityToolkit.Mvvm.Input;
using ModelContextProtocol.Server;
using PersonalAssistant.VoiceChat.App.Control;
using PersonalAssistant.VoiceChat.App.ViewModels;
using PersonalAssistant.VoiceChat.Control;
using PersonalAssistant.VoiceChat.Core.Configuration;

namespace PersonalAssistant.VoiceChat.App.Tests;

/// <summary>Every window action must be reachable by an agent through the local control point, or be listed as an
/// exemption with its reason (see AGENTS.md).</summary>
public sealed class ControlCoverageTests
{
    private const string Fix = "add a control tool or set_options option for it, or an exemption with its reason, in App/Control/ControlCoverage.cs";

    private static readonly Type[] ViewModels =
        [typeof(MainViewModel), typeof(ExchangeViewModel), typeof(ConversationItemViewModel), typeof(SpeakerProfileViewModel),
         typeof(ServerSettingViewModel), typeof(TaskItemViewModel)];

    private static IEnumerable<string> CommandKeys() =>
        ViewModels.SelectMany(t => t.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => typeof(IRelayCommand).IsAssignableFrom(p.PropertyType) || typeof(IAsyncRelayCommand).IsAssignableFrom(p.PropertyType))
            .Select(p => $"{t.Name}.{p.Name}"));

    private static HashSet<string> ToolNames() =>
    [
        .. typeof(ControlTools).GetMethods()
            .Select(m => m.GetCustomAttribute<McpServerToolAttribute>()?.Name)
            .OfType<string>(),
    ];

    [Fact]
    public void Every_window_command_has_a_control_route()
    {
        var missing = CommandKeys().Where(k => !ControlCoverage.Commands.ContainsKey(k)).ToList();
        Assert.True(missing.Count == 0, $"Window commands with no control route: {string.Join(", ", missing)} — {Fix}.");
    }

    [Fact]
    public void Every_remembered_preference_has_a_control_route()
    {
        var missing = typeof(UserPreferences).GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Where(p => p.CanWrite || p.SetMethod is not null)
            .Select(p => p.Name)
            .Where(n => !ControlCoverage.Preferences.ContainsKey(n))
            .ToList();
        Assert.True(missing.Count == 0, $"Remembered settings with no control route: {string.Join(", ", missing)} — {Fix}.");
    }

    /// <summary>What set_options side_view accepts is what the window's activity bar can show, so an agent cannot be
    /// told a view exists that the window would refuse.</summary>
    [Fact]
    public void The_side_views_an_agent_can_open_are_the_window_s()
    {
        var views = typeof(MainViewModel).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.Name.EndsWith("View") && f.FieldType == typeof(string))
            .Select(f => (string)f.GetValue(null)!).ToList();
        Assert.Equal(views.Order(), ControlTools.SideViews.Order());
    }

    [Fact]
    public void Mapped_tools_and_options_exist()
    {
        var tools = ToolNames();
        var routes = ControlCoverage.Commands.Concat(ControlCoverage.Preferences)
            .SelectMany(r => ControlCoverage.Flatten(r.Value).Select(v => KeyValuePair.Create(r.Key, v))).ToList();
        var badTools = routes.Where(r => r.Value is ControlCoverage.Tool t && !tools.Contains(t.Name)).Select(r => $"{r.Key} → {((ControlCoverage.Tool)r.Value).Name}").ToList();
        var badOptions = routes.Where(r => r.Value is ControlCoverage.Option o && !ControlTools.OptionNames.Contains(o.Name)).Select(r => $"{r.Key} → {((ControlCoverage.Option)r.Value).Name}").ToList();
        Assert.True(badTools.Count == 0, $"Mapped to tools that do not exist: {string.Join(", ", badTools)}.");
        Assert.True(badOptions.Count == 0, $"Mapped to set_options options that do not exist: {string.Join(", ", badOptions)}.");
    }

    [Fact]
    public void Exemptions_give_a_reason_and_no_stale_entries_remain()
    {
        Assert.All(ControlCoverage.Commands.Values.Concat(ControlCoverage.Preferences.Values).SelectMany(ControlCoverage.Flatten).OfType<ControlCoverage.Exempt>(),
            e => Assert.False(string.IsNullOrWhiteSpace(e.Reason)));
        var commands = CommandKeys().ToHashSet();
        Assert.DoesNotContain(ControlCoverage.Commands.Keys, k => !commands.Contains(k));
        var prefs = typeof(UserPreferences).GetProperties().Select(p => p.Name).ToHashSet();
        Assert.DoesNotContain(ControlCoverage.Preferences.Keys, k => !prefs.Contains(k));
    }
}
