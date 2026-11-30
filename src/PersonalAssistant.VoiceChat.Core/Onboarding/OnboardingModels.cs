using System.Text.Json.Serialization;
using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Onboarding;

/// <summary>The steps of the onboarding, in the order they run. A later step is one more entry here and one more class.</summary>
public static class OnboardingSteps
{
    public const string About = "about";
    public const string Assistant = "assistant";
    public const string Commands = "commands";

    public static readonly IReadOnlyList<string> All = [About, Assistant, Commands];

    public static bool IsKnown(string? id) => id is not null && All.Contains(id);
}

/// <summary>Where a person is in the onboarding, kept with their settings: the steps already done (completed or skipped)
/// and whether it was paused (offered again next time), stopped, or refused for good.</summary>
public sealed record OnboardingProgress
{
    public const string Paused = "paused";
    public const string Stopped = "stopped";
    public const string Never = "never";

    public List<string> Done { get; init; } = [];
    /// <summary>null (never started or finished), <see cref="Paused"/>, <see cref="Stopped"/> or <see cref="Never"/>.</summary>
    public string? State { get; init; }

    [JsonIgnore]
    public bool IsFinished => OnboardingSteps.All.All(Done.Contains);

    /// <summary>The first step not done yet, or null when all are.</summary>
    [JsonIgnore]
    public string? NextStep => OnboardingSteps.All.FirstOrDefault(s => !Done.Contains(s));

    public OnboardingProgress With(string stepDone) => Done.Contains(stepDone) ? this : this with { Done = [.. Done, stepDone] };
}

/// <summary>How an onboarding ended.</summary>
public enum OnboardingOutcome
{
    Completed,
    /// <summary>« plus tard » or silence: what is done stays done, and it is offered again.</summary>
    Paused,
    /// <summary>« annuler »: not offered again on its own.</summary>
    Cancelled,
    Timeout,
    /// <summary>« ne plus demander » to the offer to resume: never offered again.</summary>
    Never,
    /// <summary>The reply to the offer to resume was an ordinary question.</summary>
    Question,
}

/// <summary>One thing the assistant says: a line, in the active voice or in the one given (the voice samples).</summary>
public sealed record Utterance(string Text, string? VoiceId = null);

/// <summary>What a step decided that the app has to carry out. The flow never touches settings, memory or audio itself.</summary>
public abstract record OnboardingEffect;
public sealed record SetPersonSex(string? Sex) : OnboardingEffect;
/// <summary>An answer of the about-you step: goes on the person's card and to the long-term memory.</summary>
public sealed record SaveAnswer(string Topic, string Question, string Answer) : OnboardingEffect;
public sealed record SetAssistantName(string Name) : OnboardingEffect;
/// <summary>The assistant's sex; the app also switches this person's built-in head to match.</summary>
public sealed record SetAssistantSex(string Sex) : OnboardingEffect;
public sealed record SetAssistantCharacter(string Text) : OnboardingEffect;
public sealed record SetTutoiement(bool Tutoiement) : OnboardingEffect;
public sealed record SetVoice(string VoiceId) : OnboardingEffect;
/// <summary>A step is done (completed or skipped): the app saves the progress.</summary>
public sealed record StepFinished(string Step) : OnboardingEffect;

/// <summary>What the flow decided after a start, a reply or a button: what to say, what to show, what to do, whether it ended.</summary>
public sealed record OnboardingTurn(
    IReadOnlyList<Utterance> Say, string? Question = null, IReadOnlyList<OnboardingEffect>? Effects = null,
    OnboardingOutcome? Ended = null, string? Step = null)
{
    public static readonly OnboardingTurn Nothing = new([]);
    public IReadOnlyList<OnboardingEffect> Done => Effects ?? [];
    public bool IsNothing => Say.Count == 0 && Effects is null or { Count: 0 } && Ended is null && Question is null;
}

/// <summary>A voice that can be offered: its id and name.</summary>
public sealed record VoiceOption(string Id, string Name);

/// <summary>What the onboarding needs from the app: the models, the voices and the command recognizer.</summary>
public interface IOnboardingHost
{
    /// <summary>Who the assistant is for this person now (their choices, else the computer's).</summary>
    AssistantIdentity Identity { get; }
    /// <summary>The voices that can be offered, in the app's order.</summary>
    IReadOnlyList<VoiceOption> Voices { get; }
    /// <summary>Voice commands can be trained: the option is on and the command model loaded.</summary>
    bool CommandsAvailable { get; }
    /// <summary>The first name in what was said (« appelle-toi Léa »), or null.</summary>
    Task<string?> ExtractNameAsync(string said, CancellationToken ct);
    /// <summary>A short character instruction written from what the person described, or null when the model failed.</summary>
    Task<string?> WriteCharacterAsync(string said, CancellationToken ct);
    /// <summary>Trains one command from the samples the recognizer heard (what the window's training does).</summary>
    CommandTraining.Result TrainCommand(VoiceCommand command, IReadOnlyList<IReadOnlyList<RecognizedWord>> heard);
}
