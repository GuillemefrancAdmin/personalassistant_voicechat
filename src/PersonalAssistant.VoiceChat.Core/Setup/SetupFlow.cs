namespace PersonalAssistant.VoiceChat.Core.Setup;

/// <summary>« Mise en route »: its steps in order (Micro, Serveur, Voix, Google only when the proxy offers notebooks,
/// Terminé), the step shown, and what each button may do there. Refusals say why, in English (they go to an agent
/// through the control point; the window disables the button instead).</summary>
public sealed class SetupFlow
{
    public const string Microphone = "microphone";
    public const string Server = "server";
    public const string Voice = "voice";
    public const string Google = "google";
    public const string Done = "done";

    /// <summary>A step's status: not reached, shown now, gone through with « Suivant », or « Passer ».</summary>
    public const string Pending = "pending";
    public const string Current = "current";
    public const string Completed = "completed";
    public const string Skipped = "skipped";

    /// <summary>How it ended: « Terminer » on the last step, or closed before.</summary>
    public const string Finished = "finished";
    public const string Closed = "closed";

    private readonly Dictionary<string, string> _status = [];

    public SetupFlow(bool notebooksOffered = false) => SetNotebooksOffered(notebooksOffered);

    /// <summary>The steps, in order.</summary>
    public IReadOnlyList<string> Steps { get; private set; } = [];

    public bool IsOpen { get; private set; }

    /// <summary>The step shown (the first one while closed).</summary>
    public string Step { get; private set; } = Microphone;

    public int Index => Steps.ToList().IndexOf(Step);
    public bool IsFirst => Index == 0;
    public bool IsLast => Index == Steps.Count - 1;

    public string StatusOf(string step) =>
        IsOpen && step == Step ? Current : _status.GetValueOrDefault(step, Pending);

    /// <summary>The Google step comes and goes with notebooks being offered; the step shown stays when it can.</summary>
    public void SetNotebooksOffered(bool offered)
    {
        Steps = offered ? [Microphone, Server, Voice, Google, Done] : [Microphone, Server, Voice, Done];
        if (!Steps.Contains(Step)) Step = Done;
    }

    /// <summary>Opens on the first step, every step not reached yet (also when reopened from Outils).</summary>
    public string? Open()
    {
        _status.Clear();
        Step = Steps[0];
        IsOpen = true;
        return null;
    }

    public string? Next()
    {
        if (Closed_() is { } why) return why;
        if (IsLast) return "This is the last step: use finish.";
        return Move(Completed, +1);
    }

    public string? Skip()
    {
        if (Closed_() is { } why) return why;
        if (IsLast) return "There is nothing to skip on the last step: use finish.";
        return Move(Skipped, +1);
    }

    public string? Back()
    {
        if (Closed_() is { } why) return why;
        if (IsFirst) return "This is the first step: there is no previous step.";
        _status.Remove(Step);
        Step = Steps[Index - 1];
        _status.Remove(Step);
        return null;
    }

    /// <summary>« Terminer », on the last step only.</summary>
    public string? Finish()
    {
        if (Closed_() is { } why) return why;
        if (!IsLast) return $"« Terminer » is on the last step (now on {Step}): use next, skip or close.";
        _status[Step] = Completed;
        IsOpen = false;
        return null;
    }

    /// <summary>Closing the window: ends it on any step.</summary>
    public string? Close()
    {
        if (Closed_() is { } why) return why;
        IsOpen = false;
        return null;
    }

    private string? Closed_() => IsOpen ? null : "« Mise en route » is not open: use open first.";

    private string? Move(string status, int by)
    {
        _status[Step] = status;
        Step = Steps[Index + by];
        return null;
    }
}
