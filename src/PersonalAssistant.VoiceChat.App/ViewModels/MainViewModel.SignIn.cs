using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using PersonalAssistant.VoiceChat.Core.Notebooks;

namespace PersonalAssistant.VoiceChat.App.ViewModels;

/// <summary>The proxy's NotebookLM login: when it expired, a banner asks for a Google sign-in, the assistant says it once,
/// and « Se connecter à Google » (or an agent's google_sign_in) signs in and repairs the proxy's login.</summary>
public partial class MainViewModel
{
    public const string AuthOk = "ok";
    public const string AuthExpired = "expired";
    public const string AuthSigningIn = "signing_in";

    private readonly NotebookSignIn? _notebookSignIn;
    private Task<SignInOutcome>? _signInTask;
    private CancellationTokenSource? _signInCts;
    private bool _signInLineSaid;

    /// <summary>« ok », « expired » (the proxy's NotebookLM login expired) or « signing_in ».</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowSignInBanner), nameof(SigningIn), nameof(SignInBannerText))]
    public partial string NotebooksAuth { get; private set; } = AuthOk;

    /// <summary>What the last sign-in said (its outcome), or "".</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(SignInBannerText))]
    public partial string SignInMessage { get; private set; } = "";

    /// <summary>« Plus tard »: the banner stays hidden until the app restarts.</summary>
    [ObservableProperty, NotifyPropertyChangedFor(nameof(ShowSignInBanner))]
    public partial bool SignInDismissed { get; private set; }

    public bool SigningIn => NotebooksAuth == AuthSigningIn;

    /// <summary>The banner shows while the login is expired or being repaired, with « Carnets NotebookLM » on.</summary>
    public bool ShowSignInBanner => Notebooks && !SignInDismissed && NotebooksAuth != AuthOk;

    public string SignInBannerText => SigningIn
        ? "Connexion Google en cours : connecte-toi dans la fenêtre Chrome qui vient de s'ouvrir…"
        : SignInMessage.Length > 0 ? SignInMessage
        : "Ta connexion Google a expiré : l'assistant ne peut plus lire tes carnets NotebookLM.";


    /// <summary>The catalog's view of the login, after each list; reports the change to expired once.</summary>
    private void UpdateNotebooksAuth()
    {
        if (_notebookCatalog is null || SigningIn) return;
        var now = _notebookCatalog.AuthExpired ? AuthExpired : AuthOk;
        if (now == NotebooksAuth) return;
        NotebooksAuth = now;
        if (now == AuthExpired)
        {
            AppLog.Write("notebooks: Google sign-in needed (the proxy's NotebookLM login expired)");
            Report("notebooks_auth_expired");
        }
        else SignInMessage = "";
    }

    /// <summary>« Se connecter à Google » and the agent's google_sign_in: one sign-in at a time, a second call joins it.</summary>
    internal Task<SignInOutcome> SignInToGoogleAsync()
    {
        if (_signInTask is { IsCompleted: false } running) return running;
        return _signInTask = RunSignInAsync();
    }

    private async Task<SignInOutcome> RunSignInAsync()
    {
        if (_notebookSignIn is null || _notebookCatalog is null)
            return Ended(new(SignInOutcome.Failed, "Les carnets NotebookLM ne sont pas configurés (NOTEBOOK_SERVER)."));
        var before = NotebooksAuth;
        NotebooksAuth = AuthSigningIn;
        SignInMessage = "";
        AppLog.Write("notebooks: Google sign-in started");
        Report("notebooks_sign_in_started");
        SignInOutcome outcome;
        var cts = _signInCts = new CancellationTokenSource();
        try
        {
            outcome = await Task.Run(() => _notebookSignIn.SignInAsync(cts.Token));
            if (outcome.Outcome == SignInOutcome.Restored)
            {
                await _notebookCatalog.RefreshAsync();
                if (_notebookCatalog.AuthExpired)
                    outcome = new(SignInOutcome.NotShared,
                        "Connexion Google rétablie sur ce PC, mais le proxy ne la voit pas : son serveur notebooklm doit utiliser le dossier ~/.notebooklm-mcp-cli de ce PC. Sinon, il faut lancer « nlm login » là où tourne le proxy.");
                else if (!_notebookCatalog.Available)
                    outcome = new(SignInOutcome.Failed,
                        $"Connexion Google rétablie sur ce PC, mais le proxy ne donne pas les carnets ({_notebookCatalog.UnavailableReason}).");
            }
        }
        catch (OperationCanceledException) when (cts.IsCancellationRequested)
        {
            outcome = new(SignInOutcome.Cancelled, "Connexion Google annulée.");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            outcome = new(SignInOutcome.Failed, $"La connexion Google a échoué : {e.Message}");
        }
        finally
        {
            if (ReferenceEquals(_signInCts, cts)) _signInCts = null;
            cts.Dispose();
        }
        NotebooksAuth = _notebookCatalog.AuthExpired ? AuthExpired
            : outcome.Outcome == SignInOutcome.Restored ? AuthOk : before == AuthSigningIn ? AuthOk : before;
        UpdateNotebooks();
        return Ended(outcome);
    }

    private SignInOutcome Ended(SignInOutcome outcome)
    {
        SignInMessage = outcome.Outcome == SignInOutcome.Restored ? "" : outcome.Message;
        AppLog.Write($"notebooks: Google sign-in ended: {outcome.Outcome}");
        Report("notebooks_sign_in_ended", new { outcome = outcome.Outcome, message = outcome.Message });
        if (outcome.Outcome == SignInOutcome.Restored) ShowNotice(outcome.Message, sticky: false);
        return outcome;
    }

    /// <summary>Reads the notebook list now (a test, or after a sign-in); the view follows through the catalog's event.</summary>
    internal Task RefreshNotebooksAsync() => _notebookCatalog?.RefreshAsync() ?? Task.CompletedTask;

    [RelayCommand]
    private Task SignInToGoogle() => SignInToGoogleAsync();

    [RelayCommand]
    private void DismissSignIn() => SignInDismissed = true;

    /// <summary>Stops the running sign-in (nlm with its children, at once). False when none runs.</summary>
    internal bool CancelSignIn()
    {
        var cts = _signInCts;
        if (cts is null) return false;
        try { cts.Cancel(); }
        catch (ObjectDisposedException) { return false; } // it just ended
        return true;
    }

    /// <summary>« Annuler » and the agent's google_sign_in(cancel): the cancelled sign-in's outcome, or none_running.</summary>
    internal async Task<SignInOutcome> CancelSignInAsync()
    {
        var running = _signInTask;
        if (running is not { IsCompleted: false } || !CancelSignIn())
            return new(SignInOutcome.NoneRunning, "Aucune connexion Google en cours.");
        return await running;
    }

    [RelayCommand]
    private Task CancelGoogleSignIn() => CancelSignInAsync();

    /// <summary>A question about the notebooks while the login is expired: true the first time this session (the assistant
    /// then says <see cref="NotebookAuth.SpokenLine"/> after its answer).</summary>
    internal bool TakeSignInLine(string question)
    {
        if (_signInLineSaid || !Notebooks || NotebooksAuth != AuthExpired || !NotebookAuth.MentionsNotebook(question)) return false;
        _signInLineSaid = true;
        return true;
    }
}
