# Tasks

## 1. Hide the settings

- [x] 1.1 Remove the four settings from `SettingsCatalog.All` and their help. List them in `SettingsCatalog.EnvOnly`, so the catalog test still knows every key `AppSettings` reads. Verify: a ServerSettingsTests case, and the live Serveur view shows only the LiteLLM address and key under Connexions.
