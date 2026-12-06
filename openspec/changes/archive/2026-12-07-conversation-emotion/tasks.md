## 1. Emotion model (Core)

- [x] 1.1 `ConversationEmotion` in Core: the six ids, synonym parsing, the speed table, the French label
- [x] 1.2 `EmotionMarker`: reads `[ton:<émotion>]` at the start of a stream (holds up to 40 characters), strips it anywhere for display and speech
- [x] 1.3 `SavedConversation.Emotion` (optional in JSON), set by `ConversationLibrary`; each answer's emotion is saved in its stats (`AnswerStats.Emotion`)
- [x] 1.4 `PersonalSettings.VoiceEmotion` and `UserPreferences.VoiceEmotion` (on), `AnswerRequest.Emotion` / current emotion passed in

## 2. Prompts and stream

- [x] 2.1 `DefaultPrompts.EmotionChoice` (+ `EMOTION_PROMPT` setting): the list, the current emotion, « keep unless the tone clearly changed », « doubt: neutre »
- [x] 2.2 Add it to the text, audio and relay-opener prompts when the option is on and the answer is spoken; tell the continuation the chosen emotion
- [x] 2.3 `AnswerPipeline` takes the marker off the first stream before any delta is shown or chunked; reports the chosen emotion in the stats

## 3. Voice

- [x] 3.1 `VoiceList`: variants (`<voix> - <émotion>`) hidden from the picker and the filter; `ResolveVoice(voice, emotion)` gives the variant or the voice
- [x] 3.2 `VoiceStudioClient.BuildPayload` sends `speed` for the emotion; `SpeechQueue` carries the answer's emotion with its voice
- [x] 3.3 The App picks the answer's voice and speed from the conversation's emotion at the first chunk

## 4. Window

- [x] 4.1 « Émotion de la voix » check box next to « Expressions » (Réglages › Voix and the side settings), view-model property saved per person
- [x] 4.2 Stats chip « Émotion <libellé> »; strings in Strings.resx, designer regenerated

## 5. Control

- [x] 5.1 `voice_emotion` in `set_options` and `ControlTools.OptionNames`; adapter on the same path; ControlCoverage entry
- [x] 5.2 `get_state.voiceEmotion` and `emotion`, `emotion_changed` event, `HistoryItem.Emotion`
- [x] 5.3 Core.Tests against `FakeController`: option set and reported, history emotion

## 6. Tests, docs, check

- [x] 6.1 Core tests: marker parsing (start, missing, late, unknown, synonym), stripped from display, emotion kept across answers and reopen, variant resolution, payload speed, option off sends nothing
- [x] 6.2 Live check through the control point: a joyful then a sad question; confirm Voice Studio honours `speed` (otherwise drop the table and note it)
- [x] 6.3 README: how to create emotion variants in Voice Studio; CHANGELOG line
