# Tasks

## 1. Restart with the greeting

- [x] 1.1 Make `RestartRequested` carry whether to greet, add `RestartFreshCommand` (« Redémarrer l'application ») and an `--greet` argument that keeps `LaunchedByRestart` false. Verify: the app builds, and a restart from the new item logs a greeting.
- [x] 1.2 Add the Outils menu item in `MainWindow.xaml`, with a tooltip. Verify: a screenshot shows the item.
- [x] 1.3 Add `greet` to the `restart` tool and `IAssistantController.RestartAsync`; map `RestartFreshCommand` in ControlCoverage; add a Core test against `FakeController`. Verify: the Core and App tests pass.
- [x] 1.4 Add `ASSISTANT_NAME` (default Georges) and greeting phrases that say the name and that the assistant waits for questions. Verify: the greeting tests check the name and « questions » in every phrase, and the live greeting says « Georges ».
- [x] 1.5 Make the phrases the `STARTUP_GREETING_TEXT` setting (« | » between phrases, {bonjour}, {nom}), editable in Serveur and through `set_server_settings`. Verify: Core tests for the parsing, the placeholders and the default.
- [x] 1.6 Check through MCP: `restart` with `greet: true` gives a `greeted` event with a phrase, and without `greet` one skipped for restart. Verify: the events read after each restart.
