<img src="assets/icon/app.png" alt="The app's icon: a white microphone with sound arcs on an orange, pink and blue square" width="96" align="right" />

# Personal Assistant Voicechat

![CI](https://github.com/GuillemefrancAdmin/personalassistant_voicechat/actions/workflows/ci.yml/badge.svg?branch=main)

**A voice assistant for Windows: you speak, it answers out loud.** It hears your question with Gemma 4's native audio
understanding, answers through a [LiteLLM](https://github.com/BerriAI/litellm) proxy (with web search, your NotebookLM
notebooks and a long-term memory), and reads the answer aloud with [Voice Studio](https://github.com/debpalash/VoiceStudio).
The window is in French.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="assets/screenshots/main-dark.png" />
  <img src="assets/screenshots/main-light.png" alt="The main window: conversations on the left, the amber Œil and the Écouter button in the centre, and sample questions on the right" />
</picture>

## Features

- **Two modes**: *Répondre* answers your spoken question aloud; *Transcrire* writes down what you say.
- **Hands-free**: it listens, notices when you stop, and you can interrupt its answer by speaking.
- **Answers that look things up**: web search and page reading, your NotebookLM notebooks, and memories of what you told it.
- **Voices it recognises**: each person gets their own name, settings and greeting.
- **Its own face**: an Œil, Orbe, Anneau, Onde or a talking 3D head that moves its lips with the voice.
- **Conversations kept** on your computer, replayable with their audio.
- **Light, dark or Windows theme**, keyboard and screen reader support, and animations that follow Windows.
- **Guided first start** (« Mise en route »), clear error cards, and updates from GitHub in one click.
- **Driven by an AI agent** through a local control point (MCP), so every action can be scripted and tested.

## Install

1. Download `PersonalAssistantVoiceChat-Setup-<version>.exe` from the repository's
   [Releases](https://github.com/GuillemefrancAdmin/personalassistant_voicechat/releases) and run it. It installs for
   your account only, without administrator rights, and bundles the .NET runtime.
2. The app needs a LiteLLM proxy and Voice Studio running somewhere on your network. Setting them up is described in
   [deploy/](deploy/README.md); which GPU each service uses is in [docs/docker-containers.md](docs/docker-containers.md).

To build from source instead, see [docs/configuration.md](docs/configuration.md#build-and-run).

## First steps

1. Start the app. « Mise en route » checks the microphone and the server, plays a voice sample, and offers the Google
   sign-in for notebooks.
2. Press **Écouter** and ask a question out loud, or click one of the sample questions.
3. Open **Réglages** for the options (listening, answers, web, appearance, updates) and **Outils** for the server
   settings, the checks, the log and « À propos ».

<img src="assets/screenshots/about-dark.png" alt="Outils › À propos in the dark theme: version, licence, source code link and the third-party components" width="640" />

## Documentation

| Page | What's in it |
| --- | --- |
| [docs/features.md](docs/features.md) | Modes, how an answer is built, conversations, voice display, talking face, controls, stats, known limitations |
| [docs/configuration.md](docs/configuration.md) | Requirements, building and running, the checks and the log, and every `.env` setting |
| [docs/architecture.md](docs/architecture.md) | The local control point (every tool and event), the project layout, and the end of the old HTTP API |
| [deploy/README.md](deploy/README.md) | The services the app talks to |
| [CHANGELOG.md](CHANGELOG.md) | What changed in each version (shown in the app as « Nouveautés ») |

## Contributing

The badge mirrors the last CI run on `main`: one Windows job ([.github/workflows/ci.yml](.github/workflows/ci.yml)) builds the whole solution with warnings treated as errors, runs both test projects and reports the line coverage they reach across `src/`. A red badge marks the commit that broke; the fix goes in as the next push.

Before a push, a local hook ([.githooks/pre-push](.githooks/pre-push)) refuses a push whose new commits add a credential-shaped string (`ghp_…`, `AKIA…`, a private key, `sk-…`…) or a `.env` file. Enable it in a fresh clone with `git config core.hooksPath .githooks`; GitHub's own push protection is off on this repository, so this hook is the net.

Every window action has its control command: see [AGENTS.md](AGENTS.md). Changes are planned in `openspec/`.

## License

Apache 2.0. See [LICENSE](LICENSE) and [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Forked from
[hanneshapke/gemma4-transcribe](https://github.com/hanneshapke/gemma4-transcribe); original work by Hannes Hapke.
