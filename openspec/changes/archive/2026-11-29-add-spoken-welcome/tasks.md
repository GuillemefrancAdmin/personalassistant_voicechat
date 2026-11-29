# Tasks

## 1. Welcome

- [x] 1.1 Add `WELCOME_TEXT` (catalog, help, README) and a Core `Welcome.Pick` with {prenom}, {bonjour} and {nom}. Verify: Core tests for the default phrases (each holds the first name), a custom phrase, and no repeat.
- [x] 1.2 Add `AnswerRequest.SpokenWelcome` and `WelcomedSpeakerId`; when the welcome is said, the pipeline gives the name as context only. Verify: a SpeakerPipelineTests case shows no greeting mark when welcomed, and the greeting mark when not.
- [x] 1.3 In the view model, on `SpeakerIdentified`, say the welcome before the answer's chunks, show it as a notice, remember who was welcomed, and send the `welcomed` event. Verify: a live `ask_audio` with an enrolled test voice gives `welcomed` before `completed`.
- [x] 1.4 Offer only when the question's transcript has words. Verify: a live recording of a noise gives no `registration_offered`.
