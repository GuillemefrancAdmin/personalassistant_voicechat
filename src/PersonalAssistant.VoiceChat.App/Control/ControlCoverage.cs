namespace PersonalAssistant.VoiceChat.App.Control;

/// <summary>How an AI agent reaches each action of the window through the local control point: every command of the
/// view models and every remembered preference has a tool, a <c>set_options</c> option, or an exemption with its reason.
/// The App test suite fails when one is missing, so a new window action comes with its control tool.</summary>
public static class ControlCoverage
{
    public abstract record Route;
    /// <summary>Reached through this MCP tool.</summary>
    public sealed record Tool(string Name) : Route;
    /// <summary>Reached through this <c>set_options</c> option.</summary>
    public sealed record Option(string Name) : Route;
    /// <summary>Deliberately not offered to agents, and why.</summary>
    public sealed record Exempt(string Reason) : Route;
    /// <summary>A command whose parameter chooses what it does (the error card's buttons): a route for each value.</summary>
    public sealed record PerParameter(IReadOnlyDictionary<string, Route> Routes) : Route;

    /// <summary>The route itself, or each route of a <see cref="PerParameter"/>.</summary>
    public static IEnumerable<Route> Flatten(Route route) => route is PerParameter p ? p.Routes.Values.SelectMany(Flatten) : [route];

    /// <summary>Commands, keyed « ViewModelType.CommandProperty ».</summary>
    public static readonly IReadOnlyDictionary<string, Route> Commands = new Dictionary<string, Route>
    {
        ["MainViewModel.NewConversationCommand"] = new Tool("new_conversation"),
        ["MainViewModel.StopAllCommand"] = new Tool("stop"),
        // The error card (get_state: error, error_kind, error_detail, error_actions).
        ["MainViewModel.RetryCommand"] = new Tool("retry"),
        ["MainViewModel.ErrorActionCommand"] = new PerParameter(new Dictionary<string, Route>
        {
            ["retry"] = new Tool("retry"),
            ["checks"] = new Option("side_view"),      // side_view "diagnostics"
            ["open_server"] = new Option("side_view"), // side_view "server"
            ["open_log"] = new Option("side_view"),    // side_view "journal"
            ["open_mic_settings"] = new Exempt("opens a Windows Settings page for the person at the screen; an agent cannot grant the microphone, it reports error_kind microphone_denied"),
        }),
        ["MainViewModel.DismissErrorCommand"] = new Exempt("only hides the error card on screen; the next action clears it anyway, and get_state keeps reporting nothing new"),
        ["MainViewModel.RecordButtonCommand"] = new Tool("record"),
        ["MainViewModel.ToggleLiveCommand"] = new Option("live"),
        ["MainViewModel.ToggleListeningCommand"] = new Option("listening"), // the notification-area menu: hands_free + listening
        ["MainViewModel.ShowWindowCommand"] = new Tool("show_window"),
        ["MainViewModel.HideWindowCommand"] = new Tool("hide_window"),
        ["MainViewModel.QuitCommand"] = new Tool("quit"),
        ["MainViewModel.CheckUpdatesCommand"] = new Tool("check_updates"),
        ["MainViewModel.InstallUpdateCommand"] = new Tool("install_update"),
        ["MainViewModel.SignInToGoogleCommand"] = new Tool("google_sign_in"),
        ["MainViewModel.CancelGoogleSignInCommand"] = new Tool("google_sign_in"),
        ["MainViewModel.DismissSignInCommand"] = new Exempt("only hides the sign-in banner on screen until restart; an agent simply doesn't call google_sign_in"),
        ["MainViewModel.DismissUpdateCommand"] = new Exempt("only hides the update banner on screen; an agent simply doesn't call install_update"),
        ["MainViewModel.ReplayAllCommand"] = new Tool("replay"),
        ["MainViewModel.LoadVoicesCommand"] = new Tool("refresh_voices"),
        ["MainViewModel.ChooseFaceModelCommand"] = new Option("face_model"),
        ["MainViewModel.UseBuiltInFaceModelCommand"] = new Option("face_model"),
        ["MainViewModel.ShowSideViewCommand"] = new Option("side_view"),
        ["MainViewModel.OpenToolsWindowCommand"] = new Option("tools_window"),
        ["MainViewModel.OpenSettingsWindowCommand"] = new Option("settings_window"),
        ["MainViewModel.SaveProjectsRootCommand"] = new Option("projects_root"),
        ["MainViewModel.AskSuggestionCommand"] = new Tool("ask_text"), // get_state suggestions lists the samples shown
        // « Mise en route » (get_state setup).
        ["MainViewModel.OpenSetupWindowCommand"] = new Tool("setup"), // action open
        ["MainViewModel.SetupNextCommand"] = new Tool("setup"),
        ["MainViewModel.SetupBackCommand"] = new Tool("setup"),
        ["MainViewModel.SetupSkipCommand"] = new Tool("setup"),
        ["MainViewModel.SetupFinishCommand"] = new Tool("setup"),
        ["MainViewModel.PlaySetupSampleVoiceCommand"] = new Tool("setup"), // action play_sample
        ["MainViewModel.RetrySetupMicrophoneCaptureCommand"] = new Tool("setup"), // action retry_microphone
        ["MainViewModel.RetrySetupChecksCommand"] = new Tool("run_checks"),
        ["MainViewModel.OpenSetupServerCommand"] = new Option("side_view"), // side_view "server"
        // Nouveautés and À propos (get_state whats_new and tools_view "about", event whats_new_shown).
        ["MainViewModel.ShowWhatsNewInAboutCommand"] = new Option("side_view"), // side_view "about"
        ["MainViewModel.DismissWhatsNewCommand"] = new Exempt("only hides the banner on screen; get_state whats_new gives the same lines, and it never comes back for that version"),
        ["MainViewModel.OpenRepositoryCommand"] = new Exempt("opens a page in the user's browser; nothing changes in the app"),
        ["MainViewModel.OpenComponentCommand"] = new Exempt("opens a component's site in the user's browser; nothing changes in the app"),
        ["MainViewModel.OpenLicenceCommand"] = new Exempt("opens the licence file in the user's viewer; nothing changes in the app"),
        // Crashes (get_state last_crash, get_crash_report, event crash_reported).
        ["MainViewModel.RestartAfterCrashCommand"] = new Tool("restart"),
        ["MainViewModel.OpenCrashInJournalCommand"] = new Option("side_view"), // side_view "journal"; the report itself: get_crash_report
        ["MainViewModel.ViewCrashReportCommand"] = new Tool("get_crash_report"),
        ["MainViewModel.ShowLogInJournalCommand"] = new Tool("get_log"),
        ["MainViewModel.CopyCrashReportCommand"] = new Exempt("copies to the clipboard; get_crash_report gives the same text"),
        ["MainViewModel.ContinueAfterCrashCommand"] = new Exempt("only closes the crash window on screen; the app goes on either way"),
        ["MainViewModel.DismissCrashBannerCommand"] = new Exempt("only hides the banner on screen; the report stays readable with get_crash_report"),
        ["MainViewModel.OpenMicrophoneSettingsCommand"] = new Exempt("opens the Windows privacy page for the person at the screen; an agent cannot change it"),
        ["MainViewModel.ShowSettingsPageCommand"] = new Option("settings_page"),
        ["MainViewModel.ShowToolCommand"] = new Option("side_view"), // server, diagnostics, journal and about select the tool in Outils
        ["MainViewModel.SetActiveProfileCommand"] = new Tool("set_active_profile"),
        ["MainViewModel.ToggleProfileMenuCommand"] = new Exempt("only unfolds the profile menu on screen; set_active_profile chooses directly"),
        ["MainViewModel.ToggleBottomProfileMenuCommand"] = new Exempt("only unfolds the profile choices at the bottom of the side bar; set_active_profile chooses directly"),
        // The registration banner's buttons say what a spoken reply says: an agent answers the offer, the name and the
        // sentences with ask_text / ask_audio / record, or turns the offer off for good with offer_profiles.
        ["MainViewModel.AcceptRegistrationCommand"] = new Tool("ask_text"),
        ["MainViewModel.DeclineRegistrationCommand"] = new Tool("ask_text"),
        ["MainViewModel.CancelRegistrationCommand"] = new Tool("ask_text"),
        ["MainViewModel.NeverRegistrationCommand"] = new Option("offer_profiles"),
        // The onboarding banner's buttons say what a spoken reply says: an agent replies with ask_text / ask_audio / record, and
        // starts it with start_onboarding.
        ["MainViewModel.AcceptOnboardingCommand"] = new Tool("ask_text"),
        ["MainViewModel.LaterOnboardingCommand"] = new Tool("ask_text"),
        ["MainViewModel.NeverOnboardingCommand"] = new Tool("ask_text"),
        ["MainViewModel.SkipOnboardingCommand"] = new Tool("ask_text"),
        ["MainViewModel.CancelOnboardingCommand"] = new Tool("ask_text"),
        ["SpeakerProfileViewModel.StartOnboardingCommand"] = new Tool("start_onboarding"),
        ["MainViewModel.ToggleSideBarCommand"] = new Option("side_bar"),
        ["MainViewModel.SaveServerEditsCommand"] = new Tool("set_server_settings"),
        ["MainViewModel.CancelServerEditsCommand"] = new Exempt("only drops edits typed in the window and not saved"),
        ["MainViewModel.RestartCommand"] = new Tool("restart"),
        ["MainViewModel.RestartFreshCommand"] = new Tool("restart"), // with greet: true
        ["ServerSettingViewModel.ResetCommand"] = new Tool("set_server_settings"), // the key with a null value
        ["ServerSettingViewModel.ToggleRevealCommand"] = new Exempt("only shows a key on screen; agents never receive key values"),
        ["MainViewModel.ToggleHistoryCommand"] = new Option("history_pane"),
        ["MainViewModel.HideWebViewCommand"] = new Tool("hide_web_view"),
        ["MainViewModel.OpenNotebookCommand"] = new Tool("open_notebook"),
        ["MainViewModel.ToggleWebViewExpandedCommand"] = new Tool("expand_web_view"),
        ["MainViewModel.TogglePauseAnswerCommand"] = new Tool("run_command"),
        ["MainViewModel.WakeUpCommand"] = new Tool("run_command"),
        ["MainViewModel.RunHelpCommand"] = new Tool("run_command"),
        ["MainViewModel.CloseCommandHelpCommand"] = new Exempt("only closes the command list on screen; list_commands gives it"),
        // The window's step-by-step training (record, skip, finish) is one call per command for an agent.
        ["MainViewModel.StartCommandTrainingCommand"] = new Tool("train_command"),
        ["MainViewModel.RecordCommandSampleCommand"] = new Tool("train_command"),
        ["MainViewModel.SkipCommandTrainingCommand"] = new Tool("train_command"),
        ["MainViewModel.CancelCommandTrainingCommand"] = new Tool("train_command"),
        // The window's step-by-step enrolment (name, then three sentences with the record button) is one call for an agent.
        ["MainViewModel.StartEnrollmentCommand"] = new Tool("enroll_speaker"),
        ["MainViewModel.CancelEnrollmentCommand"] = new Tool("enroll_speaker"),
        ["MainViewModel.DeleteAllConversationsCommand"] = new Tool("delete_all_conversations"),
        ["ConversationItemViewModel.OpenCommand"] = new Tool("open_conversation"),
        ["ConversationItemViewModel.DeleteCommand"] = new Tool("delete_conversation"),
        ["ExchangeViewModel.PlayCommand"] = new Tool("replay"),
        ["ExchangeViewModel.CopyCommand"] = new Exempt("copies to the clipboard; get_history gives the same text"),
        // « Vérifications » and « Journal »: the window's buttons go through the same adapter calls as these tools.
        ["MainViewModel.RunChecksCommand"] = new Tool("run_checks"),
        ["MainViewModel.RefreshLogCommandCommand"] = new Tool("get_log"),
        ["MainViewModel.CopyLogCommand"] = new Exempt("copies to the clipboard; get_log gives the same text"),
        ["SpeakerProfileViewModel.RenameCommand"] = new Tool("rename_speaker"),
        ["SpeakerProfileViewModel.CancelRenameCommand"] = new Exempt("only closes the window's name field; rename_speaker takes the name at once"),
        ["SpeakerProfileViewModel.DeleteCommand"] = new Tool("delete_speaker"),
        // « Tâches »: the view's buttons go through the same view-model calls as these tools.
        ["TaskItemViewModel.RunNowCommand"] = new Tool("run_task"),
        ["TaskItemViewModel.EditCommand"] = new Tool("update_task"),
        ["TaskItemViewModel.DeleteCommand"] = new Tool("delete_task"),
        ["TaskItemViewModel.OpenResultCommand"] = new Tool("get_task_runs"), // the results of the « Tâches » conversation; open_conversation opens it
        ["MainViewModel.NewTaskCommand"] = new Tool("create_task"),
        ["MainViewModel.SaveTaskCommand"] = new Tool("create_task"), // the form saves a new task, or the one being edited (update_task)
        ["MainViewModel.CancelTaskEditCommand"] = new Exempt("only closes the form on screen; create_task and update_task take everything at once"),
    };

    /// <summary>Remembered preferences, keyed by their <c>UserPreferences</c> property.</summary>
    public static readonly IReadOnlyDictionary<string, Route> Preferences = new Dictionary<string, Route>
    {
        ["Voice"] = new Option("voice"),
        ["Chunking"] = new Option("chunking"),
        ["Reactivity"] = new Option("reactivity"),
        ["VoicesUrl"] = new Option("voices_url"),
        ["Expressive"] = new Option("expressive"),
        ["Relay"] = new Option("relay"),
        ["WebSearch"] = new Option("web_search"),
        ["CiteMemory"] = new Option("cite_memory"),
        ["Acknowledge"] = new Option("acknowledge"),
        ["MinimizeToTray"] = new Option("minimize_to_tray"),
        ["LastSeenVersion"] = new Exempt("an internal flag (the version started last, so « Nouveautés » shows once per version); get_state whats_new reports the banner"),
        ["LastCrashOffered"] = new Exempt("an internal flag (the last crash report offered at start, so each is offered once)"),
        ["SetupDone"] = new Exempt("an internal flag (« Mise en route » was finished or closed once); get_state setup.done reports it and the setup tool reopens it"),
        ["TrayNoticeShown"] = new Exempt("an internal flag (the first-close notice was shown once), not a setting the user chooses"),
        ["BrowsePages"] = new Option("browse_pages"),
        ["AutoSearch"] = new Option("auto_search"),
        ["Transcriber"] = new Option("transcription"),
        ["ShowWebView"] = new Option("show_web_view"),
        ["Notebooks"] = new Option("notebooks"),
        ["VoiceCommands"] = new Option("voice_commands"),
        ["Conversation"] = new Option("conversation"),
        ["RecognizeSpeakers"] = new Option("recognize_speakers"),
        ["OfferProfiles"] = new Option("offer_profiles"),
        ["NewVoiceMode"] = new Option("new_voice_mode"),
        ["StartupGreeting"] = new Option("startup_greeting"),
        ["Nudges"] = new Option("nudges"),
        ["ScheduledTasks"] = new Option("scheduled_tasks"),
        ["ArchiveConversations"] = new Option("archive_conversations"),
        ["ProjectsRoot"] = new Option("projects_root"),
        ["VoiceEmotion"] = new Option("voice_emotion"),
        ["AutoUpdate"] = new Option("auto_update"),
        ["AssistantName"] = new Option("assistant_name"),
        ["AssistantSex"] = new Option("assistant_sex"),
        ["AssistantCharacter"] = new Option("assistant_character"),
        ["AssistantTutoiement"] = new Option("tutoiement"),
        ["LastGreeting"] = new Exempt("an internal value (the last phrase said at launch, so two launches differ), not a setting the user chooses"),
        ["HandsFree"] = new Option("hands_free"),
        ["LiveEnabled"] = new Option("live"),
        ["Face"] = new Option("face"),
        ["VoiceDisplay"] = new Option("voice_display"),
        ["VoiceDisplayColor"] = new Option("voice_display_color"),
        ["Theme"] = new Option("theme"),
        ["Microphone"] = new Option("microphone"),
        ["FaceModelPath"] = new Option("face_model"),
        ["FaceBuiltIn"] = new Option("face_model"),
        ["SideView"] = new Option("side_view"),
        ["SideBarOpen"] = new Option("side_bar"),
        ["HistoryOpen"] = new Option("history_pane"),
        ["ListPaneWidth"] = new Exempt("a divider's position, dragged in the window"),
        ["HistoryPaneWidth"] = new Exempt("a divider's position, dragged in the window"),
        ["WebViewHeight"] = new Exempt("a divider's position (the docked web view's height), dragged in the window"),
    };
}
