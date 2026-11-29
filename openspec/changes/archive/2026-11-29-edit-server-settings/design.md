# Design

## Decisions

- **D1 · Overrides in a user file, not `.env`.** The installer replaces `.env` on every install (keeping `.env.previous`),
  and the install folder is the installer's. Edits go to `settings.env` next to the preferences, in the same `KEY=VALUE`
  format, read after `.env`: environment < `.env` < `settings.env`. Removing a line restores the `.env` value.
- **D2 · One catalog of settings in Core.** `SettingsCatalog` lists each key with its group, French label, kind and a getter
  for the value in force from `AppSettings`. The view, the control tools and the tests all read it; a key missing from it is
  caught by a test that compares it with the keys `AppSettings.FromValues` reads.
- **D3 · Validate before writing.** Saving builds `AppSettings` from the merged values with the edits applied; any error
  refuses the whole save and nothing is written.
- **D4 · Restart instead of live reload.** Settings feed every service at construction (HTTP clients, pipeline, voice list,
  control port). Restart starts a new copy with `--restart`, which waits up to 15 s for the running copy's single-instance
  mutex instead of handing over to it, then quits the running copy.
- **D5 · Secrets.** `*_API_KEY` and `CONTROL_MCP_TOKEN` are masked in the window until « Afficher », and never returned by the
  control point (only whether they are set). An agent can still set them.
