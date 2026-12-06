## Context

Answers stream from the LiteLLM proxy. In relay mode a fast model (Gemma) writes the opener and the relay model writes the
continuation. The app chunks the text into sentences and sends each one to Voice Studio (`/v1/audio/speech`, OmniVoice).
`SpeechQueue` keeps one voice per answer (`_messageVoices`), fixed at the first chunk.

OmniVoice has no emotion parameter. Its `instruct` field takes only a closed set of voice-design tags (gender, age, pitch,
accent, whisper), checked in `VoiceStudio/omnivoice/utils/voice_design.py`. It does copy the delivery of its reference
clip, so a clip recorded in an emotion gives that emotion. `speed` is an OpenAI field that LiteLLM keeps. The
« Expressions » option already asks for sound tags and punctuation that match the emotion (`EXPRESSIVE_PROMPT`).

## Goals / Non-Goals

**Goals:**
- The model chooses the emotion, and it is heard from the first sentence of the conversation.
- No added latency and no extra model call.
- The emotion tracks the person's mood and the content of each answer, and stays steady when nothing calls for a change.
- The emotion is heard with the existing voices (wording, tags, speed), and better with variant clips when they exist.

**Non-Goals:**
- Switching to an emotion-capable engine such as IndexTTS2 or CosyVoice. They were rejected as too slow (see
  tts-engine-choice), and this change keeps OmniVoice.
- Changing emotion in the middle of an answer.
- Applying an emotion to the canned lines (acknowledgements, greeting, relances, task deliveries). They stay neutral.

## Decisions

1. **The marker is written in the answer itself, not decided by a separate call.**
   - With the option on and speech on, the answer prompt gives the fixed list and the conversation's current emotion. It
     asks the model to start with `[ton:<émotion>]`, chosen from how the person seems to feel and from what the answer
     says: change it when either calls for another, keep it otherwise; at the start of a conversation, choose it from the
     first thing said.
   - The person's emotion comes from their words, and from their voice only when the model is given the audio (answer
     made from the recording). The app does not analyse the voice itself.
   - The app reads the first characters of the stream. It holds speech until it has the marker, or until 40 characters
     arrive with none.
   - It takes the marker off, then shows and speaks the rest.
   - Rejected: a separate classification call before the answer. That would add 100 to 300 ms before the first sound and
     a new failure point.
2. **Relay mode.** The opener's model writes the marker, because its words are spoken first. The continuation prompt is told
   the chosen emotion (« Ton de la conversation : joyeux ») so its wording matches, and it writes no marker. Any marker it
   writes anyway is removed.
3. **Fallback when the marker is missing or unknown.** Keep the conversation's current emotion. A new conversation starts
   as `neutre`. Synonyms are accepted (« joie » → joyeux, « triste » → compatissant).
4. **Variant voices.**
   - A Voice Studio voice named `<nom de la voix> - <émotion>`, compared without case or accents, is the variant of that
     voice for that emotion.
   - `VoiceList` hides variants from the picker and from `VOICE_STUDIO_VOICES` filtering. It resolves `(voice, emotion)` to
     the variant's id, or to the voice itself when there is none.
   - The answer's voice is chosen at its first chunk (the existing per-message voice), so it is already the variant.
   - Rejected: OmniVoice `instruct` pitch tags. They change who is speaking, not the emotion.
5. **Speed.** A fixed table sends `speed` with every chunk of the answer:
   - neutre 1.0
   - calme 0.95
   - compatissant 0.92
   - sérieux 0.97
   - joyeux 1.04
   - enthousiaste 1.08
   
   The speed is applied whether or not a variant is used.
6. **Storage.**
   - `SavedConversation.Emotion` holds the current emotion. Reopening a conversation goes on with it.
   - `SavedEntry.Emotion` records the emotion each answer was spoken with, for the stats chip and `get_history`.
   - The nightly memory check ignores both.
7. **Option.** `VoiceEmotion` sits in `PersonalSettings` and the guest's `UserPreferences`, like `Expressive`, and is on by
   default. It applies only when the answer is read aloud in Répondre mode. With it off, nothing is asked of the model and
   no speed is sent.

## Risks / Trade-offs

- [The model forgets the marker or writes it late] → the 40-character cap releases speech, and the current emotion is kept.
  A Core test covers a stream without a marker.
- [Holding speech for the marker adds delay] → the marker is about 4 tokens, the first ones streamed, so the delay is a few
  milliseconds.
- [Gemma chooses a poor emotion] → the list is short and the prompt says « En cas de doute : neutre ». The user can turn the
  option off.
- [Voice Studio ignores `speed` for OmniVoice streaming] → check it once with the live server (task 6.2). If it is ignored,
  the speed table is dropped and the variants and wording remain.
- [Variant clips do not exist yet] → without them the fallback still applies. The README explains how to create them in
  Voice Studio.

## Migration Plan

The new fields are optional in saved JSON. Older conversations load as `neutre`. Rollback means turning the option off.

## Open Questions

- Which variant clips to record first. The suggestion is joyeux, calme and compatissant for each of the two standard
  voices.
