using PersonalAssistant.VoiceChat.Core.Commands;
using PersonalAssistant.VoiceChat.Core.Configuration;
using PersonalAssistant.VoiceChat.Core.Speakers;

namespace PersonalAssistant.VoiceChat.Core.Onboarding;

/// <summary>What the steps share: the settings, the app, who is being met, and « tu » or « vous » as it stands now.</summary>
internal sealed class StepContext(AppSettings settings, IOnboardingHost host, string firstName)
{
    public AppSettings Settings { get; } = settings;
    public IOnboardingHost Host { get; } = host;
    public string FirstName { get; } = firstName;
    public bool Tutoiement { get; set; } = host.Identity.Tutoiement;
    public string AssistantName { get; set; } = host.Identity.Name;
    public string AssistantSex { get; set; } = host.Identity.Sex;
    private int _acks;

    /// <summary>A short acknowledgement, never the same twice in a row.</summary>
    public string Ack() => OnboardingLines.Ack(_acks++);
}

/// <summary>What a step did with a start or a reply: what to say, what to do, what is asked now, whether it is done.</summary>
internal sealed record StepTurn(List<Utterance> Say, List<OnboardingEffect> Effects, string? Question, bool Done)
{
    public static StepTurn Ask(string question, params string[] say) => new([.. say.Select(s => new Utterance(s))], [], question, false);

    public StepTurn Plus(params OnboardingEffect[] effects) => this with { Effects = [.. Effects, .. effects] };

    public static StepTurn Said(params string[] say) => new([.. say.Select(s => new Utterance(s))], [], null, false);

    public static StepTurn Finished(params string[] say) => new([.. say.Select(s => new Utterance(s))], [], null, true);
}

internal abstract class OnboardingStep(StepContext ctx)
{
    protected StepContext Ctx { get; } = ctx;
    public abstract string Id { get; }
    public virtual bool AwaitsCommandSample => false;
    public abstract StepTurn Start();
    /// <summary>A reply (free text); « passer », « plus tard » and « annuler » never reach it as text except « garde-le » and the like.</summary>
    public abstract Task<StepTurn> HearAsync(string text, CancellationToken ct);
    /// <summary>What the command recognizer heard in a recording, while <see cref="AwaitsCommandSample"/>.</summary>
    public virtual Task<StepTurn> HearCommandAsync(IReadOnlyList<RecognizedWord> words, CancellationToken ct) =>
        Task.FromResult(StepTurn.Said(OnboardingLines.SayAloud(Ctx.Tutoiement)));
    /// <summary>« passer » on the current question.</summary>
    public abstract StepTurn Skip();
}

/// <summary>Step 1: the person's sex, then a few questions about them.</summary>
internal sealed class AboutYouStep(StepContext ctx) : OnboardingStep(ctx)
{
    private enum Phase { Sex, Questions }

    private Phase _phase = Phase.Sex;
    private int _sexTries;
    private int _index;
    private IReadOnlyList<OnboardingLines.AboutQuestion> _questions = [];

    public override string Id => OnboardingSteps.About;

    public override StepTurn Start()
    {
        _questions = OnboardingLines.ParseAboutQuestions(Ctx.Settings.OnboardingAboutQuestions, Ctx.Tutoiement);
        var q = OnboardingLines.AskSex(Ctx.Tutoiement);
        return StepTurn.Ask(q, q);
    }

    private StepTurn AskNext(params string[] prefix)
    {
        if (_index >= _questions.Count) return StepTurn.Finished(prefix);
        var q = _questions[_index].Text;
        return StepTurn.Ask(q, [.. prefix, q]);
    }

    private StepTurn EndOfSex(params string[] prefix)
    {
        _phase = Phase.Questions;
        _index = 0;
        return AskNext(prefix);
    }

    public override Task<StepTurn> HearAsync(string text, CancellationToken ct)
    {
        text = text.Trim();
        if (_phase == Phase.Sex)
        {
            if (OnboardingReplies.Sex(text) is { } sex) return Task.FromResult(EndOfSex(Ctx.Ack()).Plus(new SetPersonSex(sex)));
            if (++_sexTries >= 2) return Task.FromResult(EndOfSex()); // not said: left unset
            var again = OnboardingLines.SexAgain(Ctx.Tutoiement);
            return Task.FromResult(StepTurn.Ask(OnboardingLines.AskSex(Ctx.Tutoiement), again));
        }
        var question = _questions[_index];
        _index++;
        return Task.FromResult(AskNext(Ctx.Ack()).Plus(new SaveAnswer(question.Topic, question.Text, text)));
    }

    public override StepTurn Skip()
    {
        if (_phase == Phase.Sex) return EndOfSex();
        _index++; // nothing is saved for a skipped question
        return AskNext();
    }
}

/// <summary>Step 2: the assistant's name, sex, character, « tu » or « vous », and voice.</summary>
internal sealed class AssistantStep(StepContext ctx) : OnboardingStep(ctx)
{
    private enum Phase { Name, ConfirmName, Sex, Character, Tutoiement, Voice }

    private const int MaxVoices = 6;
    private Phase _phase = Phase.Name;
    private string _candidate = "";
    private int _nameTries, _sexTries, _tuTries, _voiceTries;
    private List<VoiceOption> _voices = [];

    public override string Id => OnboardingSteps.Assistant;

    public override StepTurn Start()
    {
        var q = OnboardingLines.AskName(Ctx.Tutoiement, Ctx.AssistantName);
        return StepTurn.Ask(q, q);
    }

    // ---- The parts, in order: each is entered with the lines before it

    private StepTurn EnterSex(params string[] prefix)
    {
        _phase = Phase.Sex;
        var q = OnboardingLines.AskAssistantSex(Ctx.Tutoiement);
        return StepTurn.Ask(q, [.. prefix, q]);
    }

    private StepTurn EnterCharacter(params string[] prefix)
    {
        _phase = Phase.Character;
        var q = OnboardingLines.AskCharacter(Ctx.Tutoiement);
        return StepTurn.Ask(q, [.. prefix, q]);
    }

    private StepTurn EnterTutoiement(params string[] prefix)
    {
        _phase = Phase.Tutoiement;
        var q = OnboardingLines.AskTutoiement(Ctx.Tutoiement);
        return StepTurn.Ask(q, [.. prefix, q]);
    }

    /// <summary>The voices matching the assistant's sex by name come first; all of them are offered, at most six.</summary>
    private List<VoiceOption> OrderedVoices()
    {
        static bool IsFemale(string n) => n.Contains("female") || n.Contains("femme") || n.Contains("woman") || n.Contains("fille");
        static bool IsMale(string n) => !IsFemale(n) && (n.Contains("male") || n.Contains("homme") || n.Contains("man"));
        int Rank(VoiceOption v)
        {
            var n = v.Name.ToLowerInvariant();
            return (Ctx.AssistantSex == Sexes.Woman ? IsFemale(n) : IsMale(n)) ? 0 : 1;
        }
        return [.. Ctx.Host.Voices.OrderBy(Rank).Take(MaxVoices)];
    }

    private List<Utterance> Samples() => [.. _voices.Select((v, i) => new Utterance(OnboardingLines.VoiceSample(i + 1), v.Id))];

    private StepTurn EnterVoice(params string[] prefix)
    {
        _voices = OrderedVoices();
        if (_voices.Count < 2) return StepTurn.Finished(prefix); // nothing to choose between
        _phase = Phase.Voice;
        var q = OnboardingLines.AskVoice(Ctx.Tutoiement);
        var say = new List<Utterance>(prefix.Select(s => new Utterance(s))) { new(OnboardingLines.VoicesIntro(Ctx.Tutoiement, _voices.Count)) };
        say.AddRange(Samples());
        say.Add(new Utterance(q));
        return new StepTurn(say, [], q, false);
    }

    private StepTurn AfterName(params string[] prefix) => EnterSex(prefix);

    // ---- Replies

    public override async Task<StepTurn> HearAsync(string text, CancellationToken ct)
    {
        text = text.Trim();
        var control = OnboardingReplies.Control(text);
        var keep = control is OnboardingControl.Keep or OnboardingControl.Skip;
        switch (_phase)
        {
            case Phase.Name:
            case Phase.ConfirmName:
                return await HearNameAsync(text, control, ct).ConfigureAwait(false);

            case Phase.Sex:
                if (keep) return EnterCharacter();
                if (OnboardingReplies.Sex(text) is { } sex)
                {
                    Ctx.AssistantSex = sex;
                    return EnterCharacter(OnboardingLines.AssistantSexSet(sex)).Plus(new SetAssistantSex(sex));
                }
                if (++_sexTries >= 2) return EnterCharacter();
                return StepTurn.Ask(OnboardingLines.AskAssistantSex(Ctx.Tutoiement), OnboardingLines.SexAgain(Ctx.Tutoiement));

            case Phase.Character:
                if (keep) return EnterTutoiement();
                if (OnboardingLines.PresetFor(text) is { } preset)
                    return EnterTutoiement(OnboardingLines.CharacterSet(preset.Label)).Plus(new SetAssistantCharacter(preset.Instruction));
                var written = await Ctx.Host.WriteCharacterAsync(text, ct).ConfigureAwait(false);
                // The model failing is no reason to lose what the person said: their own words are the instruction.
                var instruction = string.IsNullOrWhiteSpace(written) ? $"Your character: {text}" : written.Trim();
                return EnterTutoiement(OnboardingLines.CharacterSetOwn()).Plus(new SetAssistantCharacter(instruction));

            case Phase.Tutoiement:
                if (keep) return EnterVoice();
                if (OnboardingReplies.Tutoiement(text) is { } tu)
                {
                    Ctx.Tutoiement = tu;
                    return EnterVoice(OnboardingLines.TutoiementSet(tu)).Plus(new SetTutoiement(tu));
                }
                if (++_tuTries >= 2) return EnterVoice();
                return StepTurn.Ask(OnboardingLines.AskTutoiement(Ctx.Tutoiement), OnboardingLines.TutoiementAgain());

            default: // Voice
                if (keep) return StepTurn.Finished();
                if (control == OnboardingControl.Repeat)
                {
                    var q = OnboardingLines.AskVoice(Ctx.Tutoiement);
                    return new StepTurn([.. Samples(), new Utterance(q)], [], q, false);
                }
                if (OnboardingReplies.Number(text) is { } n && n >= 1 && n <= _voices.Count)
                    return StepTurn.Finished(OnboardingLines.VoiceSet(n)).Plus(new SetVoice(_voices[n - 1].Id));
                if (++_voiceTries >= 2) return StepTurn.Finished();
                return StepTurn.Ask(OnboardingLines.AskVoice(Ctx.Tutoiement), OnboardingLines.VoiceAgain(Ctx.Tutoiement));
        }
    }

    private async Task<StepTurn> HearNameAsync(string text, OnboardingControl control, CancellationToken ct)
    {
        if (control is OnboardingControl.Keep or OnboardingControl.Skip)
            return AfterName(OnboardingLines.NameKept(Ctx.AssistantName));
        if (_phase == Phase.ConfirmName)
        {
            if (control == OnboardingControl.Yes)
            {
                Ctx.AssistantName = _candidate;
                return AfterName(OnboardingLines.NameSet(_candidate)).Plus(new SetAssistantName(_candidate));
            }
            if (control == OnboardingControl.No)
            {
                _phase = Phase.Name;
                if (++_nameTries >= 3) return AfterName(OnboardingLines.NameKept(Ctx.AssistantName));
                var again = OnboardingLines.NameAgain(Ctx.Tutoiement);
                return StepTurn.Ask(again, again);
            }
            // Neither yes nor no: it may be another name said straight away.
        }
        var name = await Ctx.Host.ExtractNameAsync(text, ct).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(name))
        {
            if (++_nameTries >= 3) return AfterName(OnboardingLines.NameKept(Ctx.AssistantName));
            _phase = Phase.Name;
            var q = OnboardingLines.NameAgain(Ctx.Tutoiement);
            return StepTurn.Ask(q, q);
        }
        _candidate = SpeakerPrompts.Sanitize(name);
        _phase = Phase.ConfirmName;
        var confirm = OnboardingLines.ConfirmName(_candidate);
        return StepTurn.Ask(confirm, confirm);
    }

    public override StepTurn Skip() => _phase switch
    {
        Phase.Name or Phase.ConfirmName => AfterName(OnboardingLines.NameKept(Ctx.AssistantName)),
        Phase.Sex => EnterCharacter(),
        Phase.Character => EnterTutoiement(),
        Phase.Tutoiement => EnterVoice(),
        _ => StepTurn.Finished(),
    };
}

/// <summary>Step 3: what the voice commands are, and training the main ones on the person's voice.</summary>
internal sealed class CommandsStep(StepContext ctx) : OnboardingStep(ctx)
{
    private const int Samples = 2;
    private int _index;
    private bool _suggested;
    private readonly List<IReadOnlyList<RecognizedWord>> _heard = [];
    private bool _training;

    public override string Id => OnboardingSteps.Commands;
    public override bool AwaitsCommandSample => _training;

    private OnboardingLines.CommandLesson Lesson => OnboardingLines.Lessons[_index];

    private string Prompt() => $"Dis « {Lesson.Command.Phrases[0]} » ({Math.Min(_heard.Count + 1, Samples)}/{Samples})";

    public override StepTurn Start()
    {
        var tu = Ctx.Tutoiement;
        if (!Ctx.Host.CommandsAvailable)
        {
            // Nothing can be tried (option off, model missing): the commands are only explained.
            var lines = new List<string> { OnboardingLines.CommandsIntro(tu), OnboardingLines.CommandsExplainOnly(tu) };
            lines.AddRange(OnboardingLines.Lessons.Select(OnboardingLines.Explain));
            lines.Add(OnboardingLines.CommandsEnd(tu));
            return StepTurn.Finished([.. lines]);
        }
        _training = true;
        return StepTurn.Ask(Prompt(), OnboardingLines.CommandsIntro(tu), OnboardingLines.CommandsTrainingIntro(tu), OnboardingLines.SayTwice(tu, Lesson));
    }

    private StepTurn NextLesson(params string[] prefix)
    {
        _index++;
        _suggested = false;
        _heard.Clear();
        if (_index >= OnboardingLines.Lessons.Count)
        {
            _training = false;
            return StepTurn.Finished([.. prefix, OnboardingLines.CommandsEnd(Ctx.Tutoiement)]);
        }
        return StepTurn.Ask(Prompt(), [.. prefix, OnboardingLines.SayTwice(Ctx.Tutoiement, Lesson)]);
    }

    public override Task<StepTurn> HearCommandAsync(IReadOnlyList<RecognizedWord> words, CancellationToken ct)
    {
        if (!_training) return Task.FromResult(StepTurn.Said());
        _heard.Add(words);
        if (_heard.Count < Samples) return Task.FromResult(StepTurn.Ask(Prompt(), OnboardingLines.AgainOnce(Ctx.Tutoiement)));
        var lesson = Lesson;
        var result = Ctx.Host.TrainCommand(lesson.Command, [.. _heard]);
        var heard = result.Samples.Select(s => s.Heard).FirstOrDefault(h => h.Length > 0) ?? "";
        _heard.Clear();
        if (result.Ok) return Task.FromResult(NextLesson(OnboardingLines.Recognised()));
        if (!_suggested && result.Suggestions.Count > 0)
        {
            // A synonym is suggested once; the command is then tried again, and left after a second failure.
            _suggested = true;
            return Task.FromResult(StepTurn.Ask(Prompt(), OnboardingLines.NotRecognised(Ctx.Tutoiement, heard, result.Suggestions[0])));
        }
        return Task.FromResult(NextLesson(OnboardingLines.GiveUp(Ctx.Tutoiement)));
    }

    public override Task<StepTurn> HearAsync(string text, CancellationToken ct) =>
        Task.FromResult(_training ? StepTurn.Ask(Prompt(), OnboardingLines.SayAloud(Ctx.Tutoiement)) : StepTurn.Finished());

    public override StepTurn Skip() => _training ? NextLesson() : StepTurn.Finished();
}
