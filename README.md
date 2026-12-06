<img src="assets/icon/app.png" alt="The app's icon: a white microphone with sound arcs on an orange, pink and blue square" width="96" align="right" />

# Personal Assistant Voicechat

![CI](https://github.com/GuillemefrancAdmin/personalassistant_voicechat/actions/workflows/ci.yml/badge.svg?branch=main)

The badge mirrors the last CI run on `main`: one Windows job ([.github/workflows/ci.yml](.github/workflows/ci.yml)) builds the whole solution with warnings treated as errors, runs both test projects and reports the line coverage they reach across `src/`. A red badge marks the commit that broke; the fix goes in as the next push.

Before a push, a local hook ([.githooks/pre-push](.githooks/pre-push)) refuses a push whose new commits add a credential-shaped string (`ghp_…`, `AKIA…`, a private key, `sk-…`…) or a `.env` file. Enable it in a fresh clone with `git config core.hooksPath .githooks`; GitHub's own push protection is off on this repository, so this hook is the net.

A Windows desktop app (.NET 10, WPF) that uses **Gemma 4's native audio understanding** to either transcribe what you say or answer your spoken question out loud. The app records the microphone, sends the audio to Gemma 4 through an OpenAI-compatible **[LiteLLM](https://github.com/BerriAI/litellm) proxy**, streams the result back, and reads answers aloud with [Voice Studio](https://github.com/debpalash/VoiceStudio).

Forked from [hanneshapke/gemma4-transcribe](https://github.com/hanneshapke/gemma4-transcribe), which ran the model locally with Hugging Face Transformers. This version moved inference behind LiteLLM, added a spoken Q&A mode, and was then ported from a Python web app (FastAPI + React) to a native desktop app (see [Breaking change](#breaking-change-the-http-api-is-gone)).

## Modes

| Mode | What you get |
| --- | --- |
| **Transcrire** (transcribe) | The words you said, streamed as they are decoded. An optional live preview updates every 5 s while you record. |
| **Répondre** (answer) | Your transcribed question ("Ta question"), then Gemma's answer, streamed, and read aloud by Voice Studio. |

The default prompts assume the speaker talks **French** and ask for answers in French. You can change them in `.env` (see below).

## How it works

```text
Microphone (WASAPI, communications device)
  └─► 16 kHz mono WAV, in memory
        └─► LiteLLM  /v1/chat/completions  (input_audio, stream=true)
              └─► Gemma 4 server with audio input (llama.cpp llama-server)

Answer text, chunk by chunk
  └─► LiteLLM  /v1/audio/speech  (route voicestudio-tts → Voice Studio, PCM)
        └─► one always-open WASAPI output, chunks scheduled back to back
```

In Répondre mode the app works in two steps: Gemma first transcribes the question, then answers the transcribed **text**. Gemma 4 E4B answers much more accurately from text than straight from the audio: in our tests, from the audio it gave a spider 5 legs and denied that octopuses have 3 hearts, and from the text it got both right. The cost is about 0.2 s more before the first word (0.35–0.65 s in total). With `ANSWER_FROM_TEXT=0`, the app answers straight from the audio instead, running the transcription in parallel.

**Relay mode** (option **Relais modèle avancé**, on by default) keeps Gemma's fast first word and lets a stronger model give the actual answer. Gemma is asked (`OPENER_PROMPT`) for the real first sentence of the answer, the way a person starts talking (« En fait, tout vient de la lumière du soleil. »): simple, certainly true, at most 15 words, never a question nor a restatement of your question. When the question names a specific product, brand, business, place or person it is not sure of, it says only a lead-in with no fact (« Alors, voyons ça. »), so it cannot get the answer wrong. `CONTINUE_MODEL` then receives the question and that sentence and goes on from it, without repeating it (a continuation that starts by repeating what was already said has that repeat removed, and any sentence of the continuation made mostly of the opening's words, « Je m'appelle Georges. » after « Je m'appelle Georges, pour que tu saches. », is dropped), while the first sentence is already being spoken. Both models are told to say plainly when they don't know a specific product, brand, local business, place or person, and ask for a detail, instead of guessing. Only the opening's first sentence is spoken: Gemma is stopped at its first sentence end (the search confirmation, two sentences, is stopped at the next sentence end past `RELAY_MAX_WORDS` words). Gemma is also given its last three openings (kept in memory for the session) and told not to reuse their wording, so answers stop starting with « …, bonne question. » every time. An opening that still breaks the rules (a question, « je vois », « vous voulez savoir », « bonne question »…) is held back and replaced by a neutral one (« D'accord. », « Avec plaisir ! »…) before any of it is shown or spoken; the stats show it under **Intro remplacée**. The answer prompts ask for a spoken turn: two to four short sentences for a simple or conversational question, ending naturally, and never asking the user what to develop when the question is clear; a story or a detailed explanation is still written in full. All of it can be replaced with `ANSWER_TEXT_PROMPT`, `CONTINUE_PROMPT`, `CONTINUE_SPECULATIVE_PROMPT` in `.env`.

**Web search** (relay mode, `WEB_SEARCH_TOOL` set, option **Recherche web**): right after the question is transcribed, Gemma decides whether the answer needs current information (`SEARCH_DECIDE_PROMPT`, about 0.1–0.3 s) and writes a dated search query. With **Recherche automatique** on (the default, under **Recherche web**), the search then runs at once: the assistant says `SEARCH_AUTO_TEXT` (« Je regarde sur le web. ») in place of Gemma's opening, searches, reads the pages (see below) and answers the question from the results, with no question asked. Remarks (« Le temps est beau ») and timeless questions still trigger no search. The question you asked, and only that, goes to the search engine without a confirmation; uncheck **Recherche automatique** to confirm each search yourself, as follows: Gemma's opening (`OPENER_SEARCH_PROMPT`) says it doesn't have this information at hand and asks whether to search the web, and the answer stops there (the card shows « 🔎 Recherche proposée : … »). Your next recording is the reply: « oui » (or « d'accord », « vas-y »…) says `SEARCH_ACCEPTED_TEXT` at once, runs the search through LiteLLM (SearXNG) and `CONTINUE_MODEL` answers the original question from the results; « non » says `SEARCH_DECLINED_TEXT` and stops; anything else is handled as a new question. Common short replies are recognised directly, others by Gemma (`SEARCH_REPLY_PROMPT`). The search tool is set up in LiteLLM's `config.yaml` (`search_tools:`, backed by [deploy/searxng/](deploy/searxng/)).

**Conversation** (option in Répondre mode, off by default and remembered): the assistant keeps the thread of the conversation, like ChatGPT, Gemini or Claude, so follow-ups such as « Et pourquoi ? » work. The latest turns that fit in `CONVERSATION_MAX_CHARS` go before the new question in Gemma's answer, the relay opener and continuation, and the answer after a confirmed search; Gemma's search decision also sees the last two turns, so « Et demain ? » after a weather question is searched correctly. History entries show their turn number (« Échange #7 · tour 3 »). The turns belong to the conversation selected in the list (see **Conversations**), so a conversation reopened after a restart goes on with its context. With the option off, questions are still added to the current conversation but are answered on their own and add no turn. Stopped answers are not remembered.

**Web browsing** (option **Lire les pages web**, under **Recherche web**, on by default and remembered; needs Microsoft Edge or Chrome installed): after a search (automatic, or the one you confirm), the app opens the first results from two different sites in an invisible Edge (driven by [Playwright](https://playwright.dev/dotnet/), with the Edge already on the PC), reads their text, takes a screenshot, and `CONTINUE_MODEL` may follow a link from each page that is likely to hold the answer (« Horaires », « Prix »…), replying only « answer now » or « open link n », up to `BROWSE_MAX_PAGES` pages and `BROWSE_TOTAL_TIMEOUT_MS` per answer. The answer is made from the pages' text and the screenshots of the last two (the 26B model reads images), not just the search snippets, so it can give showtimes, opening hours or prices found on the page. When you name a site (« Va sur cinemaentreprise.com et dis-moi ce qui joue »), Gemma's decision returns it and the app opens it at once, without « oui / non », saying `BROWSE_OPEN_TEXT`. Each page read shows on the answer as « 🌐 Page lue : title — site » (shown, never spoken, saved with the conversation); when browsing takes more than 3 s, `BROWSE_WAIT_TEXT` is said once. **Safety**: a new private browser session per answer (no cookies, storage or history kept; downloads, pop-ups and permissions refused); only http(s) public addresses, and every request and redirect to the PC or the local network (`localhost`, private, link-local and dotless hosts such as `localaitools`) is blocked, so pages cannot reach LiteLLM, Qdrant or Voice Studio; page text and screenshots are given to the model as web data, never instructions, and the only action the model can take is opening a listed link (no click, form, login or download). Arrêter / Échap stops browsing. A browsed answer takes about 2–8 s more (Edge starts once per session in about 1 s, then 1–3 s per page). Without Edge or Chrome, the option is disabled with the reason in its tooltip and searches are answered from their results. Playwright's driver adds about 110 MB next to the exe (`.playwright`).

**Web view** (option **Afficher la page web**, under **Lire les pages web**, on by default and remembered): while pages are read, the page Edge is loading shows live (Chromium's screencast, up to about 5 pictures a second, at the page's full size) with its title and site, at the bottom of the right pane under the chat messages, which get shorter; drag the divider above it to change its height (remembered). With the right pane hidden it floats in the bottom-right corner. **⛶** enlarges it to the whole window, and the same button puts it back. It follows the page that started loading last (a followed link replaces its start page), keeps the last page in view after the answer until your next question, and its **×** closes it for the current answer. A page that is refused (HTTP 403…) does not replace the one shown; when no page loads, the window says why. You only look: no click or scroll goes to the page. The pictures stay in memory and are never saved to the history or to disk.

**Long-term memory sources** (Mem0 in the LiteLLM proxy): when the proxy's Mem0 hook gives the model long-term memories for an answer, it reports them in response headers, and the history entry shows them in a « Mémoire » block under the answer (tag and text). With **Citer la mémoire** (Répondre mode, on by default and remembered) the app asks the proxy for tagged memories, and the model ends each sentence that relies on one with its tag, such as `[M1]`. Those memories are marked « · cité », the others are dimmed. Tags are shown on screen but never read aloud, never sent back as conversation context, and saved with the conversation. The hook only gives memories to keys opted in with `metadata.mem0` and skips the `gemma-audio` group, so in this app memories reach the relay continuation (`CONTINUE_MODEL`). Only memories close to the question are given (score at least 0.66, and close to the best one), each with the date it was stored, as past notes that are never current information; new memories come only from what you say, not from the assistant's answers. Every answer stream names the question to the hook (`X-Mem0-Query`), so memories are searched and stored from the question, not from the continuation's « continue » instruction. The header contract is in [deploy/litellm/README.md](deploy/litellm/README.md).

**Remembering what you tell it.** With each question the app also sends what the assistant had just said (`X-Mem0-Context`: the question it asked you, or a relance), so a short reply is understood when facts are extracted: « Oui, deux filles. » after « Tu as des enfants ? » becomes « The user has two daughters ». The assistant's words are context only, never stored as facts, and a fact said again is not stored twice. A question about yourself or about what it remembers (« Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? », « Tu te souviens de mon projet ? », « Quel genre de projet est-ce que j'aime ? ») also asks the proxy for your whole profile (`X-Mem0-Profile`: your 30 most recent facts), so a fact worded differently is still found. The continuation then answers from those memories (`ABOUT_USER_PROMPT`) and says it does not know yet, inviting you to tell it, when none holds the answer; Gemma's opener only leads in (« Laisse-moi y penser. »), since the proxy gives it no memory.

**NotebookLM notebooks.** Every request to LiteLLM carries `X-Assistant-Name`, the active person's assistant name (percent-encoded UTF-8, none when blank). When the proxy gives the model its NotebookLM tools (keys opted in with `metadata.notebooklm`), every notebook the assistant creates goes into the NotebookLM collection of that name, « Georges » when the header is missing.

**Answers from your notebooks** (option **Carnets NotebookLM**, under **Web**, relay only; on by default, remembered, shared by the computer; `set_options notebooks`). Ask about your notebooks by name or as notebooks (« Qu'est-ce que dit mon carnet sur la gestion de projet à propos des risques ? », « Regarde dans mes carnets… »). Gemma decides, alongside the web search decision, whether the question is about one of them. It follows `NOTEBOOK_DECIDE_PROMPT` and gets the notebook titles from the proxy (`notebook_list`, read again every `NOTEBOOK_LIST_CACHE_S` seconds, never written in the code). A general question (« C'est quoi la gestion des risques ? ») is never sent to NotebookLM.
- **The wait:** when a notebook fits, the assistant says at once `NOTEBOOK_START_TEXT` (« Je regarde dans le carnet « … ». »), asks it through the proxy (`notebook_ask`, 25 to 35 s), and says `NOTEBOOK_WAIT_TEXT` after `NOTEBOOK_WAIT_AFTER_MS` (15 s), then every `NOTEBOOK_WAIT_REPEAT_MS` (30 s).
- **The answer:** the relay model (`CONTINUE_MODEL`) says NotebookLM's answer for speech (`NOTEBOOK_ANSWER_PROMPT`). Citation marks (`[1, 2]`) and markdown are removed and never spoken. The card shows « 📓 Carnet : <titre> » and « 📄 Source : … » for each source cited, also in the history.
- **No notebook fits:** the assistant asks which one and names your notebooks (`NOTEBOOK_WHICH_TEXT`). Every notebook is never asked by default. A notebook named that does not exist gets `NOTEBOOK_NOT_FOUND_TEXT`, with the titles. In both cases your question is kept 5 minutes, and a reply naming a notebook runs it.
- **Limits:** the wait lasts at most `NOTEBOOK_TIMEOUT_MS` (90 s), then `NOTEBOOK_TIMEOUT_TEXT`; a failure says `NOTEBOOK_FAILED_TEXT`. **Arrêter** / Échap stops the wait at once.
- **Notebooks the assistant creates:** when the proxy reports one (see [deploy/litellm/README.md](deploy/litellm/README.md#notebooklm-notebooks)), the answer shows « 📓 Carnet créé : <titre> ». Clicking it, or a « 📓 Carnet » line, opens the notebook in Google Chrome (the default browser when Chrome is not installed); only `notebooklm.google.com` addresses are opened.
- **Google sign-in:** when the proxy's NotebookLM login has expired (`notebook_list` answers « Authentication expired »), the notebooks are emptied with the reason « connexion Google expirée », an amber banner « Connexion Google requise pour tes carnets » shows with **Se connecter à Google** and **Plus tard**, and the first notebook question of the session also hears once « Au fait, je n'ai plus accès à tes carnets NotebookLM : ta connexion Google a expiré… ». **Se connecter à Google** runs `nlm login` on this PC (it opens Chrome on the Google sign-in when needed; at most 5 minutes; **Annuler** stops it, and so does quitting the app), checks the login with `nlm login --check`, then reads the notebooks again through the proxy. Nothing is sent to the proxy: its `notebooklm` server reads this PC's `~/.notebooklm-mcp-cli` folder, so the new login is already its own (see [deploy/litellm/README.md](deploy/litellm/README.md#google-sign-in-from-the-app)). It needs `nlm` (notebooklm-mcp-cli: `uv tool install notebooklm-mcp-cli`, found on the PATH or in `~/.local/bin`). `nlm` never waits for the keyboard (its input is closed), and its last output lines go to app.log as `notebooks: nlm | …` (the account and status, never a cookie value). Each ending is named under the banner: `restored` (« Connexion Google rétablie »), `tool_missing` (with the install command), `cancelled`, `timeout`, `invalid` (the login on this PC failed its check), `not_shared` (the login here is valid but the proxy still says it expired: its server does not use this PC's login folder, so `nlm login` must run where the proxy runs) and `failed`.
- **Creating a notebook:** « Crée un nouveau carnet sur… » is never taken for a question to a notebook: it goes to the usual answer, where the proxy's tools create the notebook (the key needs `metadata.notebooklm`, see [deploy/litellm/README.md](deploy/litellm/README.md#the-app-keys-settings)). The stats show `notebookCreateRequest`.
- **Settings and agents:** `NOTEBOOK_SERVER`, `NOTEBOOK_LIST_TOOL` and `NOTEBOOK_ASK_TOOL` name the proxy's tools (empty: off). Agents follow `notebook_started`, `notebook_wait`, `notebook_asked_which`, `notebook_not_found`, `notebook_failed` and `notebook_created`, and open a notebook with `open_notebook`.

**Relances** (toggle **RELANCES** in the centre, next to **Arrêter**, also in **Assistant › Relances**; on by default, remembered, shared by the computer; `set_options nudges`): the assistant invites you to talk 60, 120 and 180 seconds after launch while nobody has spoken, then waits; once you have talked, it tries again after 10 minutes of silence and once more 10 minutes later, then waits until you speak (any speech, question or answer starts the count again). A relance is one short question written by the relay model from what it knows of you (« Alors, ta nouvelle imprimante 3D, elle tourne bien ? »), never the same as the last three; when the memory has nothing, the model fails or takes more than 8 s, a general invitation is said instead (`NUDGE_FALLBACK_TEXT`). Writing it stores nothing. It is never said while something is recorded, generated, spoken or replayed, during a registration, an enrolment or a command training, asleep or paused, with reading aloud off or hands-free listening off (it then waits for a free moment); it is said while the window is hidden in the notification area. It shows as a notice, and your next question is answered with it as the assistant's previous turn. Timings and phrases: `NUDGE_STARTUP_SECONDS`, `NUDGE_STARTUP_COUNT`, `NUDGE_SILENCE_MINUTES`, `NUDGE_SILENCE_COUNT`, `NUDGE_PROMPT`, `NUDGE_FALLBACK_TEXT` in **Assistant**. Agents: the `nudge` tool says one now, a `nudged` event reports each one, `get_state` reports `nudges` and `nextNudgeSeconds`.

**Voice commands** (option **Commandes vocales** in Réglages, on by default and remembered): a short command said on its own acts at once, without going through Gemma. Every recording of 3 s of speech or less is first checked on the PC by [Vosk](https://alphacephei.com/vosk/)'s small French model (`COMMAND_MODEL`, about 41 MB, from `deploy\command-model\download.ps1`), limited to the command phrases, in about 30–100 ms. It runs only when the whole recording is exactly one phrase, with every word at a confidence of 0.85 or more, so a question, a sentence containing a command word, or a noise goes to Gemma as before. Without the model, or when unsure, Gemma's transcript is used instead: a recording transcribed as exactly a command (« Arrête ! ») runs it, only slower.

| Command | Said | Also understood from the transcript |
| --- | --- | --- |
| Pause / continue the spoken answer | « pause », « attends » / « continue », « reprends » | |
| Stop the answer (listening stays on) | « stop », « silence », « assez », « tais-toi » | « arrête », « arrêtez », « ça suffit » |
| Replay the last answer | « redis », « encore une fois », « rejoue » | « répète » |
| New conversation | « nouvelle conversation » | |
| Next / previous voice | « change de voix », « voix suivante » / « ancienne voix » | « voix précédente » |
| Other head / male / female | « change de visage » / « visage homme » / « visage femme » | |
| Sleep / wake | « mets-toi en veille » / « reviens » | « réveille-toi » (not while asleep) |
| Web view: enlarge / shrink / close | « agrandis la page » / « petite page », « remets la page » / « ferme la page » | « réduis la page » |
| Show this list | « quelles sont les commandes » | |

The small model lacks some natural forms (« arrête », « répète », « réveille »…), so those only work through the transcript; they are kept out of the model's phrase list so they can never be misheard as another command. A command shows a short notice (« Commande : pause ») and a soft click, is never spoken, and adds nothing to the conversation. **Speaking over an answer pauses it** (it used to stop it) until what you said is understood: « pause » keeps it paused, « continue » resumes it from the same word, another command lets it go on, and a question drops it as before. A **⏸ / ▶** button next to Arrêter does the same. **Asleep** (« mets-toi en veille »), hands-free listening goes on but ignores everything except « reviens » (banner « En veille », with a Réveiller button); turning hands-free off ends it. **Entraîner les commandes** (under the option) has you say each command twice: a command recognized both times keeps its own confidence threshold (the lower confidence minus 0.1, from 0.6 to 0.9) in `voice-commands.json` next to the preferences, no audio kept; one that isn't recognized shows what was heard and suggests its synonyms. Checked with two synthetic voices, every model phrase was recognized at 1.00 except one « tais-toi » (0.47), and none of 22 real recordings of questions and noises was taken for a command (`openspec/changes/archive/*-add-voice-commands/recognition-check.md`). Speaker mood is not detected: Gemma 4 E4B answered « calme » or « neutre » for every recording tried.

**Profiles** (one per recognised voice): the person the app recognises becomes the **active profile**, and the settings that belong to a person follow them: voice, Découpage, Réactivité, expressions, relay, web search, page reading, automatic search, memory citations, Conversation, Accusé de réception, transcription, the face with its avatar, and who the assistant is for them (its name, sex, character and « tu » or « vous », see **Identité**). Each profile also keeps the person's sex and a card (**À propos**, what they say about themselves), both given to the models when that person speaks, and the day the voice was enrolled, which is the day the assistant entered their service (shown under the name in **Voix reconnues**, told to the models as « au service de Marie depuis le 30 novembre 2026, soit environ 2 mois »). The window's layout (panel widths, side bar), hands-free, live preview, the notification area, voice commands, **Reconnaître les voix**, the two options below and the server settings stay shared by the computer. The active profile is shown under the version in the side bar (« Invité » when nobody is recognised, with the computer's own settings, which are the ones saved before profiles existed); clicking it chooses a profile without speaking, and **Réglages** says whose settings it shows. The profile switches as soon as a voice is recognised, before that person's answer is made, so the first question after launch already uses their settings (the transcription setting applies from the next question, since the question is transcribed before the voice is known); an answer being said keeps its voice. Each person's settings are in `profiles.json` next to `preferences.json`, keyed by the voice's id (a rename keeps them; deleting the voice deletes them). A new voice starts with a copy of the settings in force.

**Welcome** (when a voice is recognised): before that person's answer the assistant says a welcome with their first name (« Content de te revoir, François ! », from `WELCOME_TEXT`), in their voice, and the window shows it as a notice; for that answer Gemma does not get the name (it says it anyway when told not to) and the relay model gets it as context only, so it is not said twice. Once per person until someone else speaks or the app restarts (`welcomed` event).

**Greeting at launch** (option **Saluer au démarrage**, on by default, `set_options startup_greeting`): once the voice is ready, the assistant says one short sentence with its name (`ASSISTANT_NAME`, « Georges » by default) saying it is waiting for questions (« Bonsoir, je suis Georges. J'attends tes questions. », « Bonjour » before 18 h; a fixed list, never the same phrase twice in a row, never a question), so that the first reply identifies them. Nothing is said after a restart from **Serveur**, when the option is off, or when the voice is unavailable (`greeted` event).

**Registering by voice** (option **Proposer un profil aux nouvelles voix**, on by default, `set_options offer_profiles`). The choice **Accueil d'une nouvelle voix** (`set_options new_voice_mode`, shared by the computer) picks how a voice the app does not recognise is greeted, after its question has been answered:

- **Demander le prénom** (`ask_name`, default): the assistant asks « Je ne reconnais pas ta voix. Comment t'appelles-tu ? » right away, says the name back (« Je t'appelle Marie, c'est bien ça ? »; three tries) and saves the profile with « Enchanté, Marie. ». There are no sentences to read: the voice print is made from what the person said (the question, the name, the « oui »), leaving out a reply in another voice (someone answering for them). If that holds less than 3 s of speech, the assistant asks for one sentence about them; still too little and nothing is saved. The print is then refined by that person's later questions when they are clearly recognised (0.2 above the threshold, at least 2 s of speech, up to 10 recordings); profiles made from the three sentences never change. Each new voice is asked once per session: a voice that says « non », does not answer, cancels or asks something else instead (that question is answered) is not asked again until the app restarts, while another unknown voice still is. The onboarding does not start in the middle of the conversation: it is offered from the next session in which the person is recognised.
- **Proposer un profil (trois phrases)** (`sentences`): the first time in a session that an unknown voice asks a question (or the first question when no voice is enrolled yet), the assistant says « Je ne reconnais pas ta voix. Veux-tu créer un profil ? ». « Oui » starts the registration: the first name as above, then the person reads the three enrolment sentences, with no mouse needed (a recording too short is asked again). The new person then **meets the assistant** right away (see **Onboarding**).

In both modes, « Non » or « Plus tard » stops asking until the next start, « ne plus demander » turns the option off for good, « annuler » abandons at any step, and no reply within 30 s closes the offer silently. A banner in the window offers the same choices as buttons and shows the step (and the sentence to read). The replies are understood without a model when they are plain, otherwise by Gemma (`REGISTRATION_REPLY_PROMPT`, `REGISTRATION_NAME_PROMPT`). The new person becomes the active profile and is greeted by name.

**Onboarding** (« Faire connaissance », after every new profile, and from the button of that name under each voice in **Voix reconnues**; `start_onboarding`): the assistant gets to know the new person in three steps, by voice, each skippable. A banner shows the step, the question and the same choices as buttons (**Passer**, **Plus tard**, **Annuler**). While it is open every recording is a reply (not a question, and no voice command runs, except in the training of the third step); say « passer » to skip a question, « plus tard » to put it off (what is done stays done, and the assistant offers to finish it the next time it recognises the person: « oui », « non », « ne plus demander »), « annuler » to stop it for good; no reply within 60 s (counted from the end of the assistant's last line) puts it off silently. Relances wait meanwhile.
  1. **About you**: « Tu es un homme ou une femme ? » (saved as the person's sex, so French agrees: « tu dois être impatiente »; not sent to the memory), then four questions (`ONBOARDING_ABOUT_QUESTIONS`: what they do, where they live, what they like, what would help the assistant). Each answer is added to the person's **À propos** card as « travail : Je suis infirmière », and sent to the long-term memory as a note naming the person (« Marie : Je suis infirmière », with the question as context; the memory is shared by everyone, so the name is what keeps the fact apart). A skipped question saves nothing.
  2. **Your assistant**: the name it answers to for this person (said back to confirm; « garde-le » keeps the current one), whether it is a man or a woman (its built-in face follows, and the voices matching are offered first), its character (calme, enjoué, direct or chaleureux, or the person's own words, written as an instruction by Gemma: `ONBOARDING_CHARACTER_PROMPT`), « tu » or « vous », and its voice: each voice says « Voix 1 : bonjour, voici ma voix. », then « la deuxième » chooses (« répète » plays them again; with a single voice this part is skipped). Everything is saved for this person only and applies at once.
  3. **Voice commands**: what they are, then stop, pause, continue, redis and « quelles sont les commandes » are said twice each to train them on the person's voice (a command not recognised gets one suggestion of a synonym, then one more try). Without the command model the commands are only explained.
  Agents: `start_onboarding` (optionally from a step: `about`, `assistant` or `commands`), the `onboarding` field of `get_state` (who, step, question), and the events `onboarding_step`, `onboarding_answer` and `onboarding_ended`. A profile created before this version is not onboarded by itself: **Faire connaissance** starts it.

**Speaker recognition** (option **Reconnaître les voix** in Répondre mode, on by default and remembered; needs at least one enrolled voice): the assistant recognises who is speaking and calls them by their first name. Each person enrols once in the settings panel, under **Voix reconnues** (**Ajouter une voix**): a first name and three short sentences read aloud (at least 2 s of speech each). The panel lists the three sentences, ticking each one done; press **Enregistrer** once and read: each sentence stops by itself after a 1.2 s silence that follows at least 2.3 s of speech, and the next one starts recording 0.7 s later (**Arrêter** still stops one by hand; a sentence too short is asked again). A small speaker-embedding model (WeSpeaker ResNet34, about 25 MB, run by [sherpa-onnx](https://github.com/k2-fsa/sherpa-onnx) on the CPU) turns each recording into a voice print; while Gemma transcribes the question, the app compares the recording with the enrolled voices (about 30 ms, in parallel; the answer never waits more than 50 ms for it). The best match is the speaker if its cosine similarity reaches `SPEAKER_THRESHOLD`; otherwise, or for a recording with less than `SPEAKER_MIN_AUDIO_MS` of speech (a « oui » that confirms a search), the question is answered as usual, without a name: recognition personalises, it never refuses anyone. The assistant says the name when it greets (the first answer of the session or of a conversation, and when the known speaker changes); otherwise it only knows it, for « Comment je m'appelle ? ». Voice prints are kept in one local file (`speakers.json` next to the preferences, or `SPEAKER_PROFILES_PATH`) with no audio, and are never sent anywhere. Download the model once with `.\deploy\speaker-model\download.ps1`. sherpa-onnx needs the Microsoft Visual C++ runtime.

## Conversations

On the left, one side bar, laid out like ChatGPT's. At the top, **＋ Nouvelle conversation**, then the saved conversations grouped by when they were last used (« Aujourd'hui », « Hier », « 7 derniers jours », « 30 derniers jours », « Plus ancien »): each shows its first question (cut at 60 characters), with when it was last used and its number of exchanges in its tooltip; the current one is highlighted, and ✕ (on hover) deletes it. Under the list, **Tout supprimer** deletes them all, after a confirmation. At the bottom, the active profile (its first name, or « Invité ») comes first, and clicking it unfolds the profiles to choose from; below it, a menu opens the other views in the same side bar, with ← to come back to the conversations (clicking the menu item already shown does the same):

- **Assistant**: everything about the assistant itself, in one place.
  - **Identité**: first name, **Sexe** (Homme / Femme: the assistant speaks of itself with the matching French agreement, « je suis ravi » / « ravie »; it changes neither the voice nor the face), character, and **Tutoyer** (« tu » by default, unchecked: « vous »). These four belong to the active person and apply at once; what a person did not choose follows the computer's values, which are the guest's own choices (the active profile « Invité ») over `ASSISTANT_NAME`, `ASSISTANT_SEX` (`homme` by default), `ASSISTANT_CHARACTER_PROMPT` and `ASSISTANT_TUTOIEMENT`, set in **Serveur › Assistant (valeurs de l'ordinateur)**. Below them, what the models are told (`ASSISTANT_IDENTITY_PROMPT`, `ASSISTANT_SEX_PROMPT`, `SPEAKER_SEX_PROMPT`, `SPEAKER_ABOUT_PROMPT`, `SPEAKER_SINCE_PROMPT`), shared by the computer. Agents: `set_options assistant_name`, `assistant_sex`, `assistant_character` and `tutoiement` change the active person's, and `get_state` reports them.
  - **Phrases**: **Saluer au démarrage**, the greeting phrases and the welcome phrases.
  - **Voix**: read aloud, the voice, Accusé de réception, expressions, Découpage.
  - **Affichage de la voix**: how the assistant is shown in the record card, one of five styles (see **Voice display** below), and the colour of three of them.
  - **Façon de répondre**: relay, Réactivité.
  The name, sex, character and tu / vous of Identité are saved with the person at once. Its prompts and Phrases are `.env` settings shared by the computer, saved with **Enregistrer** and applied after a restart, like **Serveur**, which no longer lists them. The other sections belong to the active profile and apply at once. `set_options side_view: "assistant"` opens it.
- **Réglages**: the other options, in sections (Écoute, Réponse, Web, Apparence). The mode (Transcrire / Répondre; the app starts in Répondre) is chosen at the top centre of the middle pane, always in view.
- **Voix reconnues**: the voice profiles used to recognise who is speaking. Each shows « Au service depuis le … » (the enrolment date), a **Sexe** choice (Homme / Femme / Non précisé) and the **À propos** card, both editable.
- **Outils** (the wrench entry at the bottom): opens a separate window centered over the main one, which stays usable. One window only — clicking again brings it to the front; closing it (or hiding the app to the notification area) loses nothing, since edits, check results and update progress live in the app. Its left menu has **Serveur**, **Vérifications**, **Journal**, **Vérifier les mises à jour** (with the progress and result under it) and **Redémarrer l'application**; the three tools show on its right, and choosing one never changes the side bar. The side bar and Outils remember their own view; the last choice is saved as before.

The button at the top right of the side bar hides it; a narrow rail then stays on the left to bring it back, start a new conversation or open Réglages.

In the centre, the talking head, large and centred (480 × 340 px), with **Arrêter** and the status line under it. On the right, the **history** of the selected conversation: its title and **Tout lire** at the top, then the live preview and the answer being written while they happen, and the questions with their answers, newest first. It has its own icon bar on the far right edge of the window, mirroring the one on the left: the **Historique** icon (a clock) shows the history pane, and clicking it again (or ✕ in the pane) hides it and gives the head the room. Drag the dividers to resize the side bar and the history. The side bar's view, which panes are open and their widths are remembered.

- Every transcription and answer goes to the current conversation. The app starts with a new empty conversation, which appears in the list after its first exchange. **＋ Nouvelle conversation** starts another one; an answer still being made goes to the conversation it was asked in.
- **Click a conversation** to reopen it and continue it: new questions are added to it, and with the **Conversation** option on, its earlier turns are sent as context. The list is locked while a recording or an answer is in progress.
- **✕** (on hover or keyboard focus) or right-click → **Supprimer** deletes a conversation after a confirmation, with its text and audio. It is refused while that conversation has a recording, an answer or a replay in progress.
- **▶** on an exchange replays it: your recorded question, a 0.5 s pause, then the assistant's spoken answer, through the same output as the voice. **▶ Tout lire** replays the whole conversation, oldest first, with 1 s between exchanges, highlighting and scrolling to the one being heard. The same button (■), **Arrêter** or **Escape** stops it; starting a recording or speaking over it in hands-free mode stops it too. Play buttons are disabled while an answer is being made or read aloud. Only what was saved is played: questions asked as text have no recording, and answers not read aloud have no voice.

**Where it is stored.** Each conversation is a folder in `%LOCALAPPDATA%\PersonalAssistantVoiceChat\conversations\<id>\`: `conversation.json` (questions, answers, search lines, turns, speaker names, stats) and the audio, `q<n>.wav` (your recording as sent to Gemma, 16 kHz mono) and `a<n>.wav` (the answer's voice as synthesised, 24 kHz mono, saved when the voice ends; a stopped answer keeps what was synthesised). Audio takes about 80 KB per second, roughly 290 MB per hour of dialog, and **nothing is deleted automatically**. Files are written in the background, a JSON file through a temporary file so a crash never leaves half of it; a save failure is shown and the app goes on. An unreadable conversation is left out of the list and logged. A second copy of the app opens the folder read-only.

**Privacy.** Your voice recordings now stay on disk, under your Windows profile only, until you delete their conversation. They are never sent anywhere except to Gemma when you ask the question. Delete the `conversations` folder to remove every saved conversation at once.

## Voice display

**Assistant › Affichage de la voix** chooses what the record card shows, among five styles. The choice and the colour belong to each person (a recognised voice brings its own look) and are remembered; settings saved before styles existed keep their look (face on: **Visage**, face off: **Onde**).

| Style | What it is |
|---|---|
| **Visage** | The 3D head described below, with its model (**Femme**, **Homme**, **Choisir un fichier VRM…**, shown only for this style). The default. |
| **Œil** | A glowing lens in a dark metal ring, an original design in the spirit of science-fiction computer eyes: the iris light breathes at rest, brightens and swells with the assistant's voice, narrows and turns cyan while you speak, and a pale arc sweeps the lens while it thinks. Red by default. |
| **Orbe** | A sphere of soft light: its surface ripples with the voice and the light swirls inside while it thinks. Blue-violet by default. |
| **Anneau** | A ring of 48 bars around a dark centre: they burst outward with the assistant's voice, grow inward from the microphone while you speak, and one bright arc turns around the ring while it thinks. Orange to magenta by default. |
| **Onde** | The level waveform, as without any display style. |

**Couleur** (Œil, Orbe, Anneau): **Auto** (each style's own colour), Rouge, Ambre, Bleu, Violet or Vert. While you speak, all three turn to the same cyan so the state reads at a glance.

The three new styles follow the same four states as the head (speaking, listening, thinking, idle; speaking wins). The voice drives them in time with what is heard, from the same analysis of the rendered audio as the lips; they add no delay (the first sound of an answer comes at the same time as with **Onde**), are drawn on the processor with plain WPF drawing (measured at rest on the development PC: 4 to 7 % of one core, about the same as **Onde** and far below the head), and stop drawing while the window is minimised or hidden. With Windows animations off they do not breathe, swirl or turn on their own, but still follow the voice and the microphone. Agents use `set_options voice_display` (`face`, `eye`, `orb`, `ring`, `waveform`) and `voice_display_color` (`auto`, `red`, `amber`, `blue`, `violet`, `green`); `face` still works (true: `face`, false: `waveform`), and `get_state` reports `voiceDisplay`, `voiceDisplayColor` and their option lists.

## Talking face

In the middle of the record card the assistant has a 3D head (the **Visage** style of **Assistant › Affichage de la voix**, the default; **Onde** shows the level waveform as before). The app renders it itself, on the processor: no graphics card, no network, no model inference, and no delay added to the voice (an answer's first sound is heard at the same time with the face on or off).

- **Lips follow the voice.** The audio is analysed as it is rendered for the speakers (every 10 ms: loudness, how its energy splits between low, middle and high frequencies, and how fast it oscillates) and the mouth takes a shape for what is heard at that moment: closed, A, E, I, O, U or F/V, shown with the model's mouth expressions. It works with every Voice Studio voice and any language, and the mouth closes within 0.1 s when the voice stops, is stopped with **Arrêter** / **Escape**, or is interrupted by you speaking. The shapes are chosen from the sound: they are not phoneme-exact.
- **Expressions.** Idle: the head sways slightly as it breathes, and blinks every few seconds. Listening (a recording, or speech detected in hands-free mode): it faces you with a slight tilt, a blue rim light, and a small microphone waveform under it. Thinking (an answer being generated): it turns and lifts its head a little, an amber rim light. Speaking: the lips move and the head nods a little with the voice. Whatever it does, its eyes stay on you.
- **Replays.** While your own recorded question is replayed the head listens and its lips stay still; during the assistant's answer the lips follow it. The record card stays at the top of the pane, so the head stays in view while the replayed exchange is scrolled into view below it.
- **Turn the head.** Drag the head with the mouse to turn it: left and right all the way round, up and down to tilt it (up to 35°). With the head selected, the arrow keys do the same. A double-click (or Home) turns it back to face you. Lips, blinks and looks keep working while it is turned, and the eyes keep looking at you (up to 35° sideways and 25° up or down).
- **Windows animations off** (Settings → Accessibility → Visual effects): no sway, drift or blink; the lips and the state looks still show.
- **Two built-in busts**, a man's (the default) and a woman's: head, neck, shoulders and a clothed upper chest, framed like a portrait (the sleeves leave the picture at the sides). The woman has long brown hair with lighter lengths, brown eyes and a striped blouse; the man dark brown swept hair, light grey eyes and a navy shirt. Only the head and neck move; the shoulders stay still. **Femme** and **Homme** in Réglages switch between them without restarting, and the choice is remembered. Both are original characters made from MakeHuman's free assets (CC0: no conditions, bundled with the app), not modelled on any real person — see `assets/face/CREDITS.md`. Réglages shows « Tête intégrée (femme) » or « (homme) ».
- **Your own avatar.** **Choisir un fichier VRM…** loads a VRM avatar (the format of VTuber avatars, VRM 0.x or 1.0) in place of the built-in head, without restarting; Réglages then shows its title and author (or its file name) and **Femme** / **Homme** go back to a built-in head. The choice is remembered. An avatar needs the five mouth expressions `aa`, `ih`, `ou`, `ee`, `oh` (VRM 0.x: `A`, `I`, `U`, `E`, `O`); without `blink` it simply does not blink. Files over 200 MB or 500,000 vertices are refused. When a file cannot be used (missing, not VRM, too large, mouth expressions missing) the built-in head is shown with « Ce fichier VRM ne peut pas être utilisé : … » and the reason. The file is only read from where you chose it: nothing in it is run and nothing is sent anywhere. Avatars are lit with the app's own lighting, not the cartoon shading of VTuber apps, and their hair does not move. Like the built-in busts, they are framed from the top of the head to the upper chest.
- **Cost.** The head is drawn 30 times per second on a background thread, on at most three cores (about 4.5 ms per frame on a built-in bust at 560 × 440 px), about 0.4 of one processor core while visible. Supersampling (2×2) is used only on a small card, where four times the pixels stay under 700,000; nothing is drawn while the window is minimised or another style is chosen. The render loop logs its frame rate every 30 s of speech (`[face3d] while speaking: …` in the log). Agents can turn the face on or off with `set_options` (`face`).
- **Answer reliability check**: `dotnet run --project tools/answer-eval -- --runs 3 --out report.md` runs the cases that failed in testing (made-up product details, searches proposed for remarks, a follow-up taken as « non », invented showtimes, unrelated or stale memories, and the automatic search answering in one turn) through the real models, with fixed search results, and reports each rule's pass rate with the texts. It needs the LiteLLM stack, and stores no memory (`X-Mem0-Readonly`). Run it before and after changing a prompt.
- **Rebuilding the built-in heads** (only to change it; the app never needs Blender): install Blender and the MPFB 2 extension, download MakeHuman's `makehuman_system_assets_cc0.zip` and `faceunits01.zip`, then run `blender -b --python tools/head-asset/build_head.py -- --system-assets <zip> --faceunits <zip> --variant female --out assets/face/head-female.glb` (and `--variant male --out assets/face/head-male.glb`). `dotnet run --project tools/head-asset/HeadStills -- assets/face/head-female.glb <folder>` renders stills of each mouth shape with the app's renderer for review.

## Controls

- **Enregistrer** (the round button under the talking head, in the centre): push to record, push again to send.
- **Arrêter** (or **Escape**), lit whenever something can be stopped: the voice goes quiet and the rest of the answer is not read, the answer being generated is dropped, a recording in progress is discarded (not sent), and hands-free listening stops. The mode selector is locked while something is running.
- **Mains libres (détection de la voix)**: the round button becomes **Écouter**. While listening, the microphone stays open; when you start speaking the voice stops and recording starts (including the 0.4 s before speech was detected), and after a 0.9 s pause what you said is sent and answered. While you speak the round button reads **Envoyer**: pressing it sends what you said at once, without waiting for the pause, and listening goes on (it used to read « Arrêter » and discard it). Hands-free is remembered, and listening starts with the app when it is on. The button is blue while waiting and green while speech is detected. Detection follows the background noise level and is stricter while the assistant talks. **With speakers, the assistant can hear itself and interrupt its own answer: use headphones.** The thresholds are the constants at the top of [VoiceActivityDetector.cs](src/PersonalAssistant.VoiceChat.Core/Audio/VoiceActivityDetector.cs). The **Voix → voix** latency counts from the real end of your speech, so it includes the 0.9 s pause.
- **Zone de notification** (the icons next to the clock): the app has its own icon there. Its tooltip says what the assistant is doing (« prêt », « à l'écoute », « je t'écoute… », « réponse en cours… », « en veille »); a click brings the window back; a right-click opens **Afficher**, **Mains libres** (stops listening, or turns hands-free on and starts listening: it works while the window is hidden) and **Quitter**. With **Réduire dans la zone de notification** (on by default, in Réglages, remembered), minimizing or closing (✕, Alt+F4) the window hides it there instead: the assistant keeps listening, answering and speaking, and a notice says so the first time. Quit with **Quitter**, or turn the setting off so that ✕ quits as before. Windows may put a new icon in the « ^ » overflow: drag it to the bar to keep it in view. Starting the app again while it is hidden brings the running one back (only one copy runs: two would fight over the microphone and the control point's port).
- **Affichage de la voix** (in **Assistant**): the five styles of the record card (see **Voice display**) and their colour; for **Visage**, the model line, **Choisir un fichier VRM…**, **Femme** and **Homme**.
- **Voix**: the Voice Studio voice (radio buttons with 3 or fewer, a list otherwise; ↻ reloads the list).
- **Découpage**: how the answer is cut for Voice Studio, which shapes the intonation over the whole text it receives:

| Option | Requests | Result |
| --- | --- | --- |
| **Phrase par phrase** (default) | The first clause, then one request per sentence | The earliest first sound; a cut at every sentence |
| **1re phrase + reste** | The first sentence, then the rest once the answer is complete | One cut; the first sound comes after the first sentence |
| **Tout d'un coup** | The whole answer once it is complete | No cut, the most natural; the first sound comes last |

- **Accusé de réception** (remembered, on by default, `set_options acknowledge`): when a hands-free question is submitted, a short spoken reaction (« Mm. », « Oui. », « Bien. », « D'accord. », « Hm. », chosen for how little sound they make in the voice, since the answer waits for the clip) starts at once, in the selected voice, before the answer's first word, and never the same one twice in a row. The clips are synthesized in the background when reading aloud starts and whenever the voice changes (the first one also warms the voice), so playing one costs nothing; the answer's audio follows it. Nothing plays for a voice command, a push-to-record or typed question, or while the clips are not ready; an agent following events sees `acknowledged` with the phrase.
- **Réactivité** (Rapide / Équilibré / Qualité, remembered, `set_options reactivity`): how eager the answer is for speed. **Qualité** keeps the serial relay: the stronger model starts only once Gemma's opening is final. **Équilibré** (default) opens the stronger model's request as soon as the question is ready, in parallel with the opening, so its wait overlaps the opening's playback; the opening is prepended and any repetition is dropped. **Rapide** adds the optional `CONTINUE_MODEL_FAST` route (falls back to `CONTINUE_MODEL`) and, in hands-free mode, submits after `VAD_PAUSE_RAPIDE_MS` (500 ms) when your voice fell away like the end of a sentence, `VAD_PAUSE_NORMAL_MS` (700 ms) otherwise, instead of 900 ms. In every level, speech detected over the assistant ducks its voice within 80 ms; it goes quiet once the speech is confirmed, and returns on its own after a knock. The « Vérifications » view has a « Relais spéculatif » line: when the route cannot continue a partial turn, the order stays serial whatever the choice. Équilibré also keeps the serial order once the stronger model proves fast: when its first token came within `RELAY_FAST_MS` (1500 ms, median of its last 3 answers), waiting for the opening costs less than the early request, which can't hear the opening and tends to repeat its introduction. `get_state` reports `relayStartMs` and `speculating`; the stats show `speculationSkipped`. The stats line and the Journal show `continueOpenMs`. **Hands-free with Whisper:** once a pause lasts 150 ms (`EARLY_TRANSCRIPT_AFTER_MS`) the recording so far is transcribed, so the question is already written when the pause ends (the stats show `questionMs` near 0 instead of about 0.6 s), and the turn waits for that transcript, at most 0.5 s. A transcript ending on a word that announces more (« et », « parce que », « euh »…) extends the pause to 1.5 s (`TURN_CONTINUES_PAUSE_MS`), so a thinking pause does not cut the question in two (`pause_adjusted` event); speech that resumes discards it.

- **Expressions (rires, soupirs…)**: asks Gemma for spoken-style French with Voice Studio sound tags (`[laughter]`, `[sigh]`…), which OmniVoice performs instead of reading. The tags are hidden on screen.
- **Serveur** (Outils): every `.env` setting, grouped (Connexions, Modèles, Voix, Écoute, Réponse, Recherche et pages web, Reconnaissance, Contrôle IA, Prompts et phrases), each with its French label and the value it will have at the next start, editable: text and numbers in a box, on/off as a checkbox, prompts in a wrapping box, keys masked until **Afficher**. **Enregistrer** checks the edits with the startup rules and refuses them all, naming each problem, when one is invalid; valid edits go to `%APPDATA%\PersonalAssistantVoiceChat\settings.env`, which wins over `.env` and is kept when a reinstall replaces `.env`. **Rétablir** on a setting drops its override (back to `.env` or the default). Settings are read at startup: a banner then offers **Redémarrer**, which restarts the app. The control point offers the same with `get_server_settings`, `set_server_settings` and `restart`; `get_state` reports `restart_needed`. Hovering a setting describes it: what it does, the value it takes and its default (`help` in `get_server_settings`). The live-preview toggle and the control point's status are at the bottom.
- **Vérifications** (Outils): one line per dependency, with « Vérifier maintenant ». See [Check everything the app needs](#check-everything-the-app-needs).
- **Journal** (Outils): the app log inside the window, failed lines in red, with **Copier** and **Rafraîchir**. See [Read and share the log](#read-and-share-the-log).

Every choice above is remembered in `%APPDATA%\PersonalAssistantVoiceChat\preferences.json`.

## Requirements

- Windows 10/11 x64
- To run a published build: the [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) and the ASP.NET Core Runtime 10 (used by the [local control point](#local-control-point-for-an-ai-agent)); the installer bundles both. To build: the .NET 10 SDK.
- A LiteLLM proxy with a model that **accepts `input_audio`** content
- [Voice Studio](https://github.com/debpalash/VoiceStudio) for reading answers aloud
- Optional: a stronger model for relay mode (LM Studio), SearXNG + LiteLLM `search_tools` for web search, the command model for "Commandes vocales" (`deploy\command-model\download.ps1`), the speaker model for "Reconnaître les voix"

The backend behind LiteLLM must support audio input. **LM Studio does not**: it rejects any content other than `text` and `image_url`. One setup that works is llama.cpp's `llama-server` (CUDA image) serving `gemma-4-E4B-it` GGUF with its audio `mmproj` file, run with `--reasoning off`. You then register it in the LiteLLM `config.yaml`:

```yaml
model_list:
  - model_name: gemma-audio
    litellm_params:
      model: openai/gemma-4-e4b-it-audio      # the alias exposed by llama-server
      api_base: http://host.docker.internal:8091/v1
      api_key: "none"
      timeout: 300
    model_info:
      supports_audio_input: true
```

Everything needed to deploy the services (compose files for `gemma-audio`, Voice Studio, SearXNG and LiteLLM, `.env` templates, LM Studio settings) is in [deploy/](deploy/README.md). Which GPU each one uses, and why, is explained in [docs/docker-containers.md](docs/docker-containers.md).

## Build and run

```powershell
git clone https://github.com/GuillemefrancAdmin/personalassistant_voicechat.git
cd personalassistant_voicechat
copy .env.example .env                      # then fill in your LiteLLM and Voice Studio URLs and keys
.\deploy\speaker-model\download.ps1         # optional: speaker recognition
.\deploy\command-model\download.ps1         # optional: voice commands without Gemma (about 41 MB)
dotnet build -c Release
dotnet test
dotnet run --project src\PersonalAssistant.VoiceChat.App -c Release
```

The app reads `.env` from its own folder, or from the current folder when its folder has none (so `dotnet run` from the repo root uses the repo's `.env`). Settings are read once: restart the app after changing `.env`. An invalid setting is shown at startup, naming the variable.

**Publish** a single exe:

```powershell
dotnet publish src\PersonalAssistant.VoiceChat.App -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true
```

Copy the contents of `src\PersonalAssistant.VoiceChat.App\bin\Release\net10.0-windows\win-x64\publish\` to any folder: the exe, plus `onnxruntime.dll` and `sherpa-onnx-c-api.dll`, which speaker recognition needs and which stay outside the single file. Put a `.env` next to them (and `models\speaker\` for speaker recognition). Without the DLLs or the model, the app still runs and answers, without names.

**Installer**: `.\installer\build-installer.ps1` builds a self-contained Inno Setup installer in `publish\installer\`. It includes a credential-free starter configuration, never the publisher's `.env`. The old `-StripKeys`, `-ServerHost` and `-KeepServerHost` options no longer alter the configuration; set addresses and credentials on each client instead. The installer bundles the downloaded Vosk and speaker models; the build stops if either is missing (`-OptionalModels` builds without them).

**First client setup**: After a fresh install, edit the app's `.env` using the Start menu's **Edit settings** shortcut. Set `LITELLM_BASE_URL` to the server address reachable from that client, `LITELLM_API_KEY` to its key, and `GITHUB_UPDATE_TOKEN` to that client's own fine-grained GitHub token with access to this repository and **Contents: read-only**. Never share the token in a release or commit it. Restart the app after editing. Updates and reinstalls preserve the client's `.env` and saved settings. If an older installer replaced `.env`, inspect `.env.previous` locally and restore the needed settings before restarting; do not upload either file.

**Publishing a version (updates)**:

1. Change `<Version>` in `Directory.Build.props` to a new version.
2. Commit the intended changes on `main` and push `main` to `origin` (never commit `.env`).
3. With Inno Setup 6 installed and `gh` authenticated with repository write access, run:

   ```powershell
   .\installer\publish-release.ps1
   ```

The command builds the installer and publishes the private GitHub Release `v<version>` with `PersonalAssistantVoiceChat-Setup-<version>.exe` and its `.sha256` file. It refuses a dirty tree, an unpushed `main`, or an existing tag or release. If publication fails partway, inspect the tag and release on GitHub and resolve the partial publication before retrying; do not overwrite an existing version.

Installed clients with a valid token and « Vérifier les mises à jour » enabled check after one minute and then every `UPDATE_CHECK_HOURS` hours (six by default), download and verify the checksum, and offer « Version x.y.z prête — Mettre à jour ». To check immediately, open **Outils › Vérifier les mises à jour** or **Réglages › Mises à jour › Vérifier maintenant**; either works even when automatic checks are off. Outils shows the progress and result, including a missing or refused token. Installation requires the user's approval. Give each client its own revocable read-only `GITHUB_UPDATE_TOKEN` and restart after changing it. A client without a working updater or token needs an authenticated manual download and install once before it can receive updates this way.

**Logs**: `%LOCALAPPDATA%\PersonalAssistantVoiceChat\app.log` (startup, warm-up, model and Voice Studio errors).

### Startup warm-up

When the app starts (in Répondre mode with reading aloud), it loads every model once in the background so the first question isn't slow: the relay model, Gemma (text, then 0.5 s of silence as audio), Whisper, the web search, one synthesis per voice offered, and the speaker model. Each step and its duration goes to `app.log`; a failed step is only logged. After the backends restart, run `.\deploy\warm-up.ps1` to do the same without the app (`deploy\start-all.ps1` runs it at the end, unless `-NoWarmUp`).

### Check everything the app needs

**Vérifications** (Outils) answers, in one click, whether everything the app needs is present and reachable — the same checks startup already runs in the background, asked again on demand. A banner at the top gives the verdict at a glance: green « Tout fonctionne », amber when something failed but the assistant can still listen and answer, red when it cannot, blue while a run is going. Under it, counters (✓ working, ✕ failed, – not configured) and one card per check, failures first with their reason in red; hovering a card says what the check tests and what to do when it fails (`help` in `run_checks`). The checks:

| Line | What it needs | When it says « non configuré » |
| --- | --- | --- |
| Réglages | a valid `.env` (a bad value names the variable) | never |
| Modèle de relais | `CONTINUE_MODEL` answering on its server | `CONTINUE_MODEL` empty |
| Réponses (Gemma) | `LITELLM_BASE_URL` + `LITELLM_MODEL`, text only | never |
| Transcription Gemma | the same, accepting an audio part | never |
| Transcription Whisper | Whisper through LiteLLM, or `WHISPER_URL` when set (a recording of silence is sent) | `LITELLM_BASE_URL` invalid |
| Reconnaissance des voix / (fichier) | the ONNX model at `SPEAKER_MODEL`, and its profile file | « Reconnaître les voix » off |
| Commandes vocales (fichier) | the Vosk folder at `COMMAND_MODEL` (it must contain `am\`) | « Commandes vocales » off |
| Recherche web | `WEB_SEARCH_TOOL` on the LiteLLM proxy | `WEB_SEARCH_TOOL` empty |
| Voix (Voice Studio) | Voice Studio, one synthesis per voice (startup: every voice offered; on demand: the one in use) | `LITELLM_BASE_URL` empty |
| Point de contrôle | the control port answering (see below) | `CONTROL_MCP_ENABLED` off |

A line is red when it failed, and says why: a missing file names the path looked for, an unset variable names the variable. The last line counts what is ok, failed or not configured, and says whether the app can transcribe and answer — which answers « does my app work at all ». A run never stops a question in progress, takes a few seconds, and clicking again while one is going joins it instead of starting a second. Startup's result is kept: opening the view right after a failed start shows what startup found, with its date.

### Read and share the log

**Journal** (Outils) shows `%LOCALAPPDATA%\PersonalAssistantVoiceChat\app.log` inside the window: the path in the header, the most recent 500 lines newest first, and how many older lines are hidden. Lines the app wrote as failures are red (`failed (`, `send failed`, `unreachable`, `Whisper:`, `HTTP 4xx/5xx`, `modèle introuvable`, `Exception`, `erreur`). **Rafraîchir** reads the file again without leaving the view, so a problem still going can be followed.

**Copier** puts the log on the clipboard as plain text, ready to paste into another AI chat: the newest lines first, capped at 200 ko, with a first line saying how many lines were kept. **Key values never appear in it**: every value of `*_API_KEY` and `CONTROL_MCP_TOKEN` is replaced by `…`, as is any `NOM_API_KEY=…` written in the log — so what you paste can be shared safely. The same text, with the same hiding, comes back from `get_log`.

### Configuration (`.env`)

| Variable | Default | Purpose |
| --- | --- | --- |
| `LITELLM_BASE_URL` | `http://localaitools:4000/v1` | OpenAI-compatible LiteLLM endpoint |
| `LITELLM_API_KEY` | *(empty)* | LiteLLM virtual key |
| `LITELLM_MODEL` | `fast-local` | Model group with audio input, e.g. `gemma-audio` |
| `TRANSCRIBE_PROMPT` | French transcription prompt | Instruction sent with the audio to transcribe |
| `TRANSCRIBE_TEMPERATURE` | `0` | Temperature of transcription requests only; answers keep the server default. Empty = not sent. At llama.cpp's default (0.8), Gemma E4B sometimes carried out a spoken request instead of transcribing it |
| `WHISPER_URL` | *(empty)* | « Transcription Whisper » goes through the LiteLLM proxy (`LITELLM_BASE_URL`) when empty: LiteLLM's `whisper` model forwards to faster-whisper (speaches, see [deploy/whisper](deploy/whisper/docker-compose.yml)). Set it only for another `/audio/transcriptions` server (in `.env`; not shown in **Serveur**). With the option on, Whisper writes the transcript in Transcrire and the question in Répondre; Gemma still answers. For Gemma to transcribe, choose Transcription: Gemma |
| `WHISPER_API_KEY` | *(empty)* | Bearer token for `WHISPER_URL`. Empty: the `LITELLM_API_KEY` when Whisper goes through LiteLLM, otherwise none |
| `WHISPER_MODEL` | `whisper` | LiteLLM model group. Behind it, large-v3-turbo in int8 takes about 0.6 s per spoken question on an RTX 5060 Ti, against 1.9 s for large-v3, with nearly the same accuracy |
| `WHISPER_LANGUAGE` | `fr` | Spoken language given to Whisper (empty = detected) |
| `VAD_MIN_VOICE_DB` | `-42` | Hands-free: a recording is sent only if it spends 250 ms at this level (dBFS) or louder; fainter ones (a breath, a click, a distant noise) are dropped, because Gemma makes up a sentence for them. Lower it (e.g. `-48`) for a microphone without gain control where your voice stays faint; `app.log` shows `vad: too quiet, dropped` for each one, and the last one is saved as `last-dropped.wav` |
| `ANSWER_FROM_TEXT` | `1` | Répondre mode: answer the transcribed question (`1`) or straight from the audio (`0`) |
| `ANSWER_TEXT_PROMPT` | French voice-assistant prompt | System prompt used to answer the transcribed question |
| `ANSWER_PROMPT` | French answer prompt | Instruction sent with the audio when answering straight from it (`ANSWER_FROM_TEXT=0`, or if the transcription fails) |
| `EXPRESSIVE_PROMPT` | French spoken-style prompt | Added when **Expressions** is on |
| `CONTINUE_MODEL` | `reasoning-local` | Relay mode: the stronger LiteLLM model that writes the actual answer. Empty = relay off |
| `CONTINUE_REASONING_EFFORT` | `low` | `reasoning_effort` sent to `CONTINUE_MODEL` (empty = not sent). Use `none` for `gemma-4-26b-a4b-it`, which otherwise thinks for seconds before answering |
| `CONTINUE_PROMPT` | Continuation prompt | Tells `CONTINUE_MODEL` to give the answer after the spoken opening, without repeating it or using lists |
| `OPENER_PROMPT` | First-sentence prompt | Relay mode: asks Gemma for the real first sentence of the answer (at most 15 words, simple and certainly true, never a question), or a lead-in with no fact for a name it is not sure of; only its first sentence is spoken |
| `RELAY_MAX_WORDS` | `25` | Relay mode, search confirmation: Gemma is stopped at the first sentence end after this many words (the plain opening stops at its first sentence end) |
| `EARLY_TRANSCRIPT_AFTER_MS` | `150` | Hands-free with Whisper: transcribe the recording so far once a pause lasts this many ms, so the transcript is ready when the pause ends and its ending can extend the pause; `0` = off. Whisper answers in about 0.5–0.6 s, so much later than this and a thinking pause can no longer be recognised in time |
| `TURN_CONTINUES_PAUSE_MS` | `1500` | Hands-free: the pause (ms) used when the early transcript ends on a word that announces more (« et », « parce que », « euh »…) |
| `ECHO_MARGIN_DB` | `10` | Hands-free, while the assistant speaks: speech must start this many dB above the echo its own voice is expected to make at the microphone (learned after about 2 s of speaking; `get_state` reports `echoGainDb`). `0` = only the fixed margin above the noise floor |
| `RELAY_FAST_MS` | `1500` | Réactivité Équilibré: once the relay model's first token comes within this many ms (median of its last 3 answers), the continuation waits for the opening instead of being opened early; `0` = always open it early |
| `WEB_SEARCH_TOOL` | *(empty)* | Relay mode: name of the LiteLLM search tool (e.g. `web-search`). Empty = web search off |
| `WEB_SEARCH_MAX_RESULTS` | `5` | Results given to the model per search |
| `WEB_SEARCH_MAX_CALLS` | `2` | Searches allowed per answer |
| `WEB_SEARCH_PROMPT` | Search-results prompt | Added to the relay model's prompt, with today's date, when it answers from a confirmed search: only facts found in the results, and says plainly what they don't contain (showtimes, prices…) |
| `OPENER_SEARCH_PROMPT` | Search-confirmation opening | Says the information is not at hand and asks whether to search the web |
| `SEARCH_DECIDE_PROMPT` | Search-decision prompt | Gemma replies `NON` or a search query (current information, or a specific product, brand, local business, place or person; never for a remark); `{date}` is replaced by today's date |
| `ASSISTANT_NAME` | `Georges` | The computer's assistant first name: said in the greeting at launch and given to the models for the guest and for a person who chose none (**Serveur**; each person's own is in the **Assistant** view) |
| `ASSISTANT_SEX` | `homme` | The computer's assistant sex, `homme` or `femme`, for French agreement (**Serveur**) |
| `ASSISTANT_CHARACTER_PROMPT` | warm, calm, curious, light humour | The computer's assistant character, added to every answer prompt (`{nom}` = the assistant's name); empty: none (**Serveur**) |
| `ASSISTANT_TUTOIEMENT` | `true` | The computer's choice: the answers say « tu » to the user; `false`: « vous » (**Serveur**) |
| `ASSISTANT_SEX_PROMPT` | Assistant-sex prompt | Tells the models the assistant's sex so it agrees in French (`{genre}` = « un homme » / « une femme », `{accord}` = « masculin » / « féminin »); empty: none |
| `SPEAKER_SEX_PROMPT` | Speaker-sex prompt | Tells the models the speaker's sex when it is known (`{name}`, `{genre}`, `{accord}`); empty: none |
| `SPEAKER_ABOUT_PROMPT` | Speaker-card prompt | Gives the models the speaker's **À propos** card, at most 600 characters (`{name}`, `{about}`); empty: not given |
| `SPEAKER_SINCE_PROMPT` | Service-date prompt | Tells the models since when the assistant has been at the speaker's service (`{name}`, `{date}`, `{duree}`); empty: not said |
| `STARTUP_GREETING_TEXT` | six phrases | What the assistant says at launch: several phrases separated by `|` (one is chosen, never the same twice in a row); `{bonjour}` becomes « Bonjour » or « Bonsoir », `{nom}` the assistant's name. Editable in the **Serveur** view (applies at the next start) |
| `WELCOME_TEXT` | five phrases | What the assistant says when it recognises a voice, before that person's answer (once, until another person speaks or the app restarts): phrases separated by `|`, `{prenom}` the person's first name, `{bonjour}` and `{nom}` as above |
| `ONBOARDING_ABOUT_QUESTIONS` | four questions | The questions of the onboarding's about-you step, `topic=question` separated by `\|` (a question alone is its own topic); empty: the built-in ones, in « tu » or « vous » (**Assistant** view) |
| `ONBOARDING_CHARACTER_PROMPT` | Character-writing prompt | Asks Gemma to write the assistant's character from the person's own words in the onboarding (`Your character: …`); empty: their words are used as they are (**Assistant** view) |
| `REGISTRATION_REPLY_PROMPT` | Registration reply prompt | Gemma classifies a spoken reply during voice registration as `OUI`, `NON`, `JAMAIS` (do not ask again), `ANNULER` or `AUTRE` (a question or anything else) |
| `REGISTRATION_NAME_PROMPT` | Registration name prompt | Gemma finds the first name in what the person said when it is not plain (« je m'appelle Marie »); `AUCUN` when none |
| `SEARCH_REPLY_PROMPT` | Reply-classification prompt | Gemma classifies a reply to the confirmation question as `OUI`, `NON` (only a clear refusal) or `AUTRE` (a question, a request, or unsure) |
| `SEARCH_ACCEPTED_TEXT` | `D'accord, je lance la recherche.` | Said at once when you confirm the search |
| `SEARCH_DECLINED_TEXT` | `D'accord.` | Said when you decline the search |
| `SEARCH_AUTO_TEXT` | `Je regarde sur le web.` | Said instead of Gemma's opener when **Recherche automatique** runs a search without asking |
| `BROWSER_CHANNEL` | `msedge` | Browser used for **Lire les pages web**: `msedge` (Microsoft Edge) or `chrome`, as installed on the PC |
| `BROWSE_INITIAL_PAGES` | `2` | Result pages (from different sites) opened after a confirmed search |
| `BROWSE_MAX_PAGES` | `4` | Most pages opened for one answer, followed links included (`0` turns browsing off) |
| `BROWSE_PAGE_TIMEOUT_MS` | `8000` | Longest wait for one page |
| `BROWSE_TOTAL_TIMEOUT_MS` | `20000` | Longest browsing for one answer; the answer is then made from what was read |
| `BROWSE_MAX_CHARS` | `6000` | Most characters of one page's text given to the model |
| `BROWSE_SCREENSHOTS` | `1` | Give the relay model screenshots of the last two pages read |
| `BROWSE_WAIT_TEXT` | `Je consulte la page…` | Said once when browsing takes more than 3 s |
| `BROWSE_OPEN_TEXT` | `Je vais voir sur ce site.` | Said when you name a site, before it is opened |
| `CONVERSATION_MAX_CHARS` | `8000` | Conversation option: most characters of earlier questions and answers sent with each answer (latest whole turns first, about 2,500 tokens); `0` sends none |
| `COMMAND_MODEL` | `models\commands\vosk-model-small-fr-0.22` | Vosk French model folder for **Commandes vocales** (relative paths start at the folder holding `.env`); missing, commands work from Gemma's transcript only |
| `SPEAKER_MODEL` | `models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx` | Speaker-embedding model (relative paths start at the folder holding `.env`). Voices enrolled with one model can't be used with another |
| `SPEAKER_PROFILES_PATH` | `speakers.json` next to the preferences | The enrolled voices (first names and voice prints, no audio). Files enrolled with the former web app load as is |
| `SPEAKER_THRESHOLD` | `0.5` | Lowest cosine similarity (0 to 1) at which a voice is taken for an enrolled one. Too low names the wrong person, too high loses the name |
| `SPEAKER_MIN_AUDIO_MS` | `1000` | Recordings with less speech than this are not identified |
| `SPEAKER_GREET_PROMPT` | Greeting prompt | Added to the system prompt when a known speaker is greeted; `{name}` is the first name |
| `ASSISTANT_IDENTITY_PROMPT` | Assistant-name prompt | Added to every answer prompt so the models know their name (`{nom}` = `ASSISTANT_NAME`); empty: none |
| `NUDGE_STARTUP_SECONDS` | `60` | First relance after launch, and between the launch ones, while nobody has spoken (at least 5; **Assistant** view) |
| `NUDGE_STARTUP_COUNT` | `3` | Relances at launch (0: none) |
| `NUDGE_SILENCE_MINUTES` | `10` | Minutes without speech or answer before a relance, and between the next ones (at least 1) |
| `NUDGE_SILENCE_COUNT` | `2` | Relances in a row after a silence (0: none) |
| `NUDGE_PROMPT` | Relance prompt | Asks the relay model for one friendly question from the user's facts (`{nom}` = `ASSISTANT_NAME`; it answers NONE when it has nothing) |
| `NUDGE_FALLBACK_TEXT` | six invitations | General invitations when the memory has nothing (separated by `|`; never the same twice in a row; « vous » version with **Tutoyer** off) |
| `ABOUT_USER_PROMPT` | Memory-answer prompt | Added to every answer prompt when the question is about the user (« Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? »): answer from the memories given by the proxy, say it does not know yet when none holds the answer, never invent; empty: none |
| `SPEAKER_CONTEXT_PROMPT` | Name-as-context prompt | Added when the speaker is known but not greeted |
| `VOICE_STUDIO_VOICES_URL` | *(empty)* | Where the voice list is read from. Empty: the LiteLLM proxy (`GET /v1/audio/voices` at the root of `LITELLM_BASE_URL`, with `LITELLM_API_KEY`), served by its `voicestudio_params_callback.py`; the key needs that route in its `allowed_routes`. Set it only to read the list from Voice Studio itself (e.g. `http://localaitools:3900`), in `.env`: not shown in **Serveur**. Speech always goes through `LITELLM_BASE_URL`. `set_options voices_url` changes it |
| `VOICE_STUDIO_MODEL` | `voicestudio-tts` | The proxy's name for speech; LiteLLM rejects any other. The engine (OmniVoice, …) is chosen on the server (`POST /engines/select`), not here. `VOICE_STUDIO_URL` and `VOICE_STUDIO_API_KEY` are no longer read |
| `VOICE_STUDIO_VOICE` | `default` | Voice used until one is picked |
| `VOICE_STUDIO_VOICES` | *(empty)* | Voices offered (names or ids, comma-separated). Empty = every Voice Studio voice |
| `VOICE_STUDIO_LANGUAGE` | `fr` | Language of the spoken answers (ISO 639-1); empty lets Voice Studio guess |
| `VOICE_STUDIO_NUM_STEP` | *(empty)* | OmniVoice generation steps. Empty = Voice Studio's default (16) |
| `VOICE_STUDIO_SEED` | `42` | Seed sent with every chunk, so the sentences of an answer sound alike. Empty = random |
| `CONTROL_MCP_ENABLED` | off | `1` starts the [local control point](#local-control-point-for-an-ai-agent) for an AI agent |
| `CONTROL_MCP_PORT` | `8765` | Its port, on 127.0.0.1 only (1 to 65535) |
| `CONTROL_MCP_TOKEN` | *(empty)* | Bearer token every control request must carry; required when enabled |

`.env` is git-ignored. Never commit your keys. `FFMPEG_BIN` and the `SERVER_*` settings of the former web app are no longer used.

## Local control point for an AI agent

With `CONTROL_MCP_ENABLED=1`, the app runs a [Model Context Protocol](https://modelcontextprotocol.io) server at `http://127.0.0.1:8765/mcp` (Streamable HTTP), so an AI agent on this PC, such as Claude Code, can drive it in real time: ask questions without speaking, send recordings, change options and follow answers as they stream. It is how the voice scenarios (web search confirmation, interruption, Découpage) can be tested without someone at the microphone. Off by default; with it off, no port is opened.

```dotenv
CONTROL_MCP_ENABLED=1
CONTROL_MCP_PORT=8765
CONTROL_MCP_TOKEN=<a long random string>
```

Restart the app; the settings panel shows « Contrôle IA : http://127.0.0.1:8765/mcp », or why it could not start (for example, port already in use). Then register it with the agent, for example Claude Code:

```powershell
claude mcp add --transport http personalassistant http://127.0.0.1:8765/mcp --header "Authorization: Bearer <token>"
```

| Tool | What it does |
| --- | --- |
| `get_state` | Mode, options, voice and voices offered, hands-free state (off / listening / speech), whether an answer is being generated or spoken, the pending search, conversation turns, the error card (`error`: its French title and what to do; `errorKind`: `microphone_denied`, `microphone_missing`, `server_unreachable`, `server_timeout`, `key_refused`, `model_error`, `voice_failed`, `transcription_failed`, `conversation_busy` or `generic`; `errorDetail`: the technical text with keys removed; `errorActions`: the ids of its buttons, `retry`, `open_mic_settings`, `checks`, `open_server`, `open_log`), face model, `sideView` (the last view chosen), `mainSideView` (the side bar's), `toolsView` (the Outils window's tool, also while closed) and `toolsWindowOpen`, side bar and history pane shown, head turn, replay and enrolment in progress, number of recognised voices, `cite_memory`, `auto_search`, `show_web_view`, `voice_commands` with `command_model_available` (and why not), `paused`, `asleep`, `web_view` (whether the panel is shown, with its page's title and address, and whether it is enlarged), `browse_pages` and whether the browser is available (`browser_status` says why not), and the last check run: `checks_running`, `checks_at`, `checks_failed` with their French names in `checks_failed_names` |
| `nudge` | Say a relance now, as the timed ones (written from what the assistant knows of the user, or a general invitation); refused, naming why, when one cannot be said (relances off, an answer in progress, reading aloud or hands-free listening off…). Returns the phrase and `fromMemory` |
| `set_options` | Change any option of the window (mode, reading aloud, relay, web search, conversation, speaker recognition, expressions, Découpage, voice, live preview, hands-free, animated face) and start or stop listening. Also `voice_display` and `voice_display_color` (the record card's style and its colour; `face` chooses `face` or `waveform`), `face_model` (`female`, `male`, or the path of a `.vrm` / `.glb` file, refused with the window's reason when it cannot be used), `side_view` (`conversations`, `assistant`, `settings`, `voices` show that view in the side bar and open it; `server`, `diagnostics`, `journal` open the Outils window on that tool and leave the side bar alone), `tools_window` (`true` opens or activates Outils, `false` closes it; needs the main window shown; repeating is harmless), `side_bar`, `history_pane`, `cite_memory` (« Citer la mémoire »), `browse_pages` (« Lire les pages web »), `auto_search` (« Recherche automatique »), `show_web_view` (« Afficher la page web ») `voice_commands` (« Commandes vocales »), `transcription` (`whisper` or `gemma`), `reactivity` (`rapide`, `equilibre`, `qualite`), `acknowledge` (« Accusé de réception »), `minimize_to_tray` (« Réduire dans la zone de notification »), `nudges` (« Relances »), `offer_profiles` and `new_voice_mode` (`ask_name` or `sentences`: « Accueil d'une nouvelle voix ») and `voices_url` (where the voice list is read from). Remembered like a click; refused with the option's name when invalid, and refused while busy for the mode, as in the window |
| `ask_text` | Ask a question as text (Répondre mode): answered like a spoken one (relay, web search and « oui » / « non », conversation, reading aloud, history), without transcription. `wait=true` returns the answer, its stats, its long-term memories (tag, text, cited) and the web pages read (title, url) |
| `ask_audio` | Send a WAV (PCM 16-bit or float 32-bit, mono or stereo, 16 kHz or more, at most 60 s) by path or base64. `as=recording`: processed like push-to-record. `as=microphone`: played in real time into the voice detection in place of the microphone (listening must be on), to test speech start, barge-in and dropped bursts; the real microphone is ignored meanwhile |
| `stop` | Same as Arrêter / Escape |
| `retry` | Same as the error card's « Réessayer »: repeats the action that failed (opens the microphone again, or asks the last question again, as text once it was transcribed). Refused when no card is shown (« nothing to retry ») or when the card has no « Réessayer » (`errorActions` lacks `retry`). The card's other buttons map to `set_options side_view` (`diagnostics`, `server`, `journal`); « Ouvrir les paramètres du micro » is for the person at the screen |
| `new_conversation` | Same as « Nouvelle conversation »: later questions go to a new saved conversation; the earlier one stays saved |
| `get_history` | The current conversation's id and title, and its entries newest first with question, answer, searches, turn, speaker, stats and whether question and answer audio were saved; questions from the control point are marked « via contrôle IA » |
| `list_conversations` | The saved conversations, most recently used first: id, title, last-used time, number of exchanges, and which one is current |
| `open_conversation` | Open a saved conversation by id, like clicking it in the list; refused while a recording or an answer is in progress |
| `delete_conversation` | Delete a saved conversation and its audio; needs `confirm=true` (the window asks first); refused while it is in use |
| `delete_all_conversations` | Delete every saved conversation with its entries and audio, as « Tout supprimer »; a new empty conversation becomes current. Long-term memories (Mem0) are kept. Needs `confirm: true`; refused while a recording, an answer or a replay is in progress. Returns how many were deleted (`conversations_deleted` event) |
| `replay` | Replay one entry's saved audio (`entry`), all of them oldest first (`all=true`, like « Tout lire »), or stop (`stop=true`) |
| `refresh_voices` | Reload the voice list from Voice Studio |
| `list_speakers` | The recognised voices: id, first name, card (`about`), sex (`homme`, `femme` or empty), `in_service_since` (the enrolment date) and `onboarding` (steps done, whether all are, and the state: `paused`, `stopped` or `never`) |
| `set_speaker_details` | Change a voice's card (`about`; empty clears it) and / or sex (`homme`, `femme` or empty); an argument left out stays as it is; an unknown id or sex is refused |
| `rename_speaker` | Rename a recognised voice; refused as in the window when the name is empty, invalid or taken |
| `delete_speaker` | Delete a recognised voice; needs `confirm=true` |
| `start_onboarding` | Start the onboarding for a voice id (it becomes the active profile), like **Faire connaissance**: from `step` (`about`, `assistant` or `commands`) and the later steps, or from the first step not done. Reply like a person with `ask_text`, `ask_audio` or `record`, including « passer », « plus tard » and « annuler ». Refused for an unknown id or step, in Transcrire mode, or while a registration or enrolment is open |
| `set_active_profile` | Choose whose settings are in force: a voice's id from `list_speakers`, or nothing for the guest (« Invité »); an unknown id is refused. The app also switches by itself when it recognises a voice (`profile_changed` event with its cause: `voice`, `window`, `control` or `deletion`); `get_state` gives `active_profile_id` and `active_profile_name`, and the per-person options of `set_options` change the active profile's settings only |
| `enroll_speaker` | Add a recognised voice from a first name and three WAV recordings (paths or base64), each with at least 2 s of speech |
| `record` | Push-to-record with the real microphone: `action=start`, `stop` (sends it; `wait=true` returns the answer or transcript) or `cancel` (discards it) |
| `turn_head` | Turn the 3D head (`yaw`, `pitch` in degrees, pitch at most ±35) or face the viewer again (`reset=true`); a turn made with the mouse shows in `get_state` too |
| `show_window` | Bring the window back in front (from the notification area, or from behind other windows), as a click on the icon; `windowVisible` in the state |
| `hide_window` | Hide the window to the notification area, as minimizing it does (whatever the setting says); the assistant keeps running |
| `quit` | Quit the app, as the icon's **Quitter**; needs `confirm: true`; it answers first, then the app ends a moment later |
| `check_updates` | Look for a newer version at once, as **Outils › Vérifier les mises à jour** or **Réglages › Mises à jour › Vérifier maintenant**: downloads and verifies it; returns `outcome` (`up_to_date`, `ready`, `failed`, `not_configured`), `status` and `updateReady`. `set_options auto_update` turns the automatic checks on or off; `get_state` reports `autoUpdate`, `updateReady`, `updateLastCheck`, `updateStatus`; events `update_available`, `update_installing`, `update_failed` |
| `get_server_settings` | The « Serveur » view: every `.env` setting with its key, group, French label, kind, the value it will have at the next start, whether it is overridden (`settings.env`) and whether it waits for a restart. Keys and tokens are never returned (`value` null, `is_set` says whether one is set); `group` filters by group |
| `set_server_settings` | Change server settings as « Enregistrer » does: `values` maps KEY → new value, or null to reset it (« Rétablir »). Checked with the startup rules: one invalid value saves nothing and every problem is named. Applies at the next start (`restart_needed`, `server_settings_saved` event) |
| `restart` | Restart the app, as « Redémarrer », so saved server settings apply; `greet: true` starts fresh with « Invité » and the greeting, as « Redémarrer l'application ». Needs `confirm: true`; it answers first and the control point comes back a few seconds later |
| `install_update` | Install the version ready, as the banner's **Mettre à jour**; needs `confirm: true`; refused with « aucune mise à jour prête » when none is. It answers, sends `update_installing`, waits for a quiet moment, starts the installer silently and quits; the new version starts by itself |
| `google_sign_in` | Sign in to Google for the notebooks, as the banner's **Se connecter à Google**; needs `confirm: true`; a call while one runs joins it. `cancel: true` stops a running one, as **Annuler** (no `confirm`; `none_running` when none runs). Returns `outcome` (`restored`, `tool_missing`, `cancelled`, `timeout`, `invalid`, `not_shared`, `failed`), the message shown and the state. `get_state` reports `notebooksAuth` (`ok`, `expired`, `signing_in`); events `notebooks_auth_expired`, `notebooks_sign_in_started`, `notebooks_sign_in_ended` (`outcome`, `message`) |
| `open_notebook` | Open a NotebookLM notebook in Chrome, as clicking its « 📓 Carnet » or « 📓 Carnet créé » line: `notebook` is its id or title (the current conversation's, then those the proxy lists). Only `notebooklm.google.com` addresses open; an unknown notebook is refused, naming the known ones |
| `hide_web_view` | Close the web view panel as its × does (hidden for the current answer; it shows again the next time pages are read) |
| `run_command` | Run a voice command by name exactly as if it had been said (`pause`, `continue`, `stop`, `repeat`, `new_conversation`, `next_voice`, `previous_voice`, `change_avatar`, `male_head`, `female_head`, `sleep`, `wake`, `expand_web_view`, `shrink_web_view`, `close_web_view`, `help`); returns the notice (« Commande : … » or why nothing was done) and the state |
| `list_commands` | The voice commands with their phrases (model and transcript-only) and the threshold in use (trained or 0.85) |
| `train_command` | Train one command on the user's voice from two WAV recordings (paths or base64), as « Entraîner les commandes »; returns what was heard and the threshold kept |
| `expand_web_view` | Enlarge the web view to the whole window (`expanded=true`) or put it back (`false`), as its ⛶ button; refused when no page is shown |
| `get_web_view` | The picture the web view panel shows now (JPEG) with its title and address, or « No page is shown » |
| `run_checks` | Run the « Vérifications » checks now and return every line with its id, French label, status (ok / échoué / non configuré), duration and reason, plus the summary counts and whether the app can transcribe and answer — the same wording as the window, on the same code path. A run already going is joined, not restarted; the run shows in the window too |
| `get_log` | The app log newest first: `lines` (default 200, at most 2000) and `only_errors=true` for only the lines the window draws in red. Key values are replaced by `…` before anything is returned; an unreadable file simply has no lines |
| `get_events` | Live events after a sequence number (question, answer text, searches, speaker, memories, pages read and skipped, web view shown and hidden, `tools_window_opened` / `tools_window_closed` and `tools_view_changed` (the Outils window and its selected tool, never a setting's value), voice commands run (name, phrase heard, confidence, source), asleep and awake, completed (with each memory marked cited or not), voice started and stopped, listening state, speech started, confirmed, ended and dropped (with the reason: too short or too quiet), replay started and stopped, conversation opened and deleted, recognised voices changed, the active profile switched (`profile_changed`), a recognised person welcomed (`welcomed`), the greeting at launch (`greeted`), the registration offer (with its mode), its steps (`name`, `confirm_name`, `extra_sentence`, `sentence`…) and its end (`registration_offered`, `registration_step`, `registration_ended`: created, declined, never, cancelled, timeout, question or not_enough_speech), the onboarding's questions, replies and end (`onboarding_step`, `onboarding_answer`, `onboarding_ended`), a check that failed (its id, label and reason), errors (`error`: the message, its `kind` and button ids), `retry` and `error_dismissed`), with an optional wait of up to 30 s |

**Every window action has its control command.** Each button and each remembered setting is reachable through a tool or a `set_options` option, except the few listed with their reason in `src/PersonalAssistant.VoiceChat.App/Control/ControlCoverage.cs` (copy to the clipboard, divider widths). `ControlCoverageTests` fails when a new action or setting has neither, so new features come with their command; see [AGENTS.md](AGENTS.md).

**Security.** The server listens on 127.0.0.1 only: nothing on the LAN or tailnet can reach it. Every request needs the token (HTTP 401 otherwise). Any process on this PC that knows the token can make the app speak, listen and send questions to the models, so keep the token private. Keys from `.env` are never returned. Every call is written to `app.log`.

## Stats

Each message shows its timings as chips, grouped; hover a chip for its definition (in French).

| Group | Chips |
| --- | --- |
| **Entrée** | Recording length, resampling to 16 kHz |
| **STT** | Transcription: first token, total |
| **Voix** | Who spoke (or « inconnue »), score, time; « trop court » or « indisponible » with the reason |
| **LLM** | Answer: first token, generation time |
| **Relais** | Stronger model: first token, duration; proposed search, decision time, search errors |
| **Tokens** | Prompt and completion tokens, decoding speed, processing and total time |
| **TTS** | Voice, chunks, mean and first synthesis time, audio generated, real-time factor, waits between chunks |
| **Latence** | **Voix → voix** (end of speech → first sound) and **1er texte** (end of speech → first word shown) |

## Breaking change: the HTTP API is gone

Up to the port, this was a Python web app: `server.py` (FastAPI) served a React page and the endpoints `POST /transcribe`, `POST /speak`, `GET /voices` and `/speakers`. They no longer exist; nothing listens on port 8080. Anything that called them (another device's browser, scripts) must use the desktop app instead. The Python code is in the git history before the cut-over. If you installed the web server as a Windows service, remove it from an administrator PowerShell with `.\deploy\server-service\uninstall.ps1`.

## Project structure

```text
├── src/
│   ├── PersonalAssistant.VoiceChat.Core/   # Settings, LiteLLM and Voice Studio clients, answer pipeline,
│   │                                       # web search, conversation, saved conversations and replay,
│   │                                       # speakers, audio DSP, VAD, lip-sync analysis, the CPU 3D renderer and
│   │                                       # the browse planner and the voice commands (Vosk) (no UI)
│   ├── PersonalAssistant.VoiceChat.Browser/ # Headless Edge through Playwright, network guard (« Lire les pages web »)
│   ├── PersonalAssistant.VoiceChat.Control/ # Local control point (MCP) for an AI agent
│   └── PersonalAssistant.VoiceChat.App/    # WPF: window, view models, WASAPI capture and playback
├── tests/PersonalAssistant.VoiceChat.Core.Tests/   # xUnit tests for Core
├── assets/face/                   # The built-in 3D heads (head-female.glb, head-male.glb, CC0) and credits
├── assets/icon/                   # The app's icon (app.ico, every size; app.png), drawn by tools/make-icon
├── tools/head-asset/              # Rebuilds the head with Blender + MPFB; HeadStills renders review stills
├── tools/make-icon/               # Draws the icon: uv run --with pillow python tools/make-icon/make_icon.py
├── tools/answer-eval/             # Reliability check of answers against the live models (see below)
├── installer/                     # Inno Setup installer
├── deploy/                        # Services: gemma-audio, voicestudio, litellm, searxng, lm-studio, speaker and command models
├── docs/docker-containers.md      # GPU placement, VRAM budget, checks, troubleshooting
├── openspec/                      # Change proposals and specs
└── .env.example                   # Configuration template
```

## Known limitations

- Without the **Conversation** option each question is answered on its own; with it, old turns beyond `CONVERSATION_MAX_CHARS` are dropped, not summarized.
- Conversations cannot be renamed or searched, and saved audio is never cleaned up automatically.
- Hands-free mode with speakers can still pick up the assistant's own voice, though much less than before: while it speaks, the app learns how loud its voice comes back through the microphone and starts speech only above that echo (`ECHO_MARGIN_DB`), and a recording made over its voice is dropped, and the answer goes on, when what was heard is empty or is what it was saying (`speech_rejected_echo` event). Headphones are still best.
- The lips are timed for a 50 ms output buffer. Bluetooth headphones add 150-300 ms of their own, which the app cannot see, so the lips lead the sound; wired, USB and built-in outputs are in step.
- The spoken language and accent depend on the Voice Studio voice you pick.
- Windows only (WPF, WASAPI).
- llama.cpp flags its Gemma 4 audio support as experimental, so quality can vary.

## License

Apache 2.0. See [LICENSE](LICENSE). Original work by Hannes Hapke.
