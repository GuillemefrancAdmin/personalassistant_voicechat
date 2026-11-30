# Proposal

## Why

In conversation, the relay answer sounded odd. Two things went wrong:
- **A bare exclamation as the opening.** Gemma opened with an exclamation that said nothing: « Eh oui ! » after the user's « Exactement. », « Super ! » after a remark.
- **The reaction said twice.** The stronger model then reacted again: « Super ! Ah, super ! Ça, c'est très technique. »

The continuation filter only removes a word-for-word repeat of the opening, so an echo like « Ah, super ! » passed.

## What Changes

- **The opener prompt:**
  - For a remark, the opening is a sentence that says something about it, never a bare exclamation (« Super ! », « Eh oui ! », « Oh mais oui ! »).
  - When the user only agrees or confirms (« Exactement. », « Oui. », « D'accord. »), the opening goes on calmly with the topic instead of cheering back.
- **The continuation prompt:** do not react again with an exclamation or an interjection, since the opening already did.
- **The continuation filter:** a short exclamation (at most five words, ending with « ! ») at the start of the continuation is removed when every word is an interjection (ah, oh, eh, oui, mais…) or a word of the opening. When the opening already reacted, a leading « Ah, », « Oh, » or « Eh, » in the continuation is removed and the sentence kept.

## Capabilities

### New Capabilities

### Modified Capabilities
- `spoken-answers`: openings say something, and the continuation does not echo the opening's exclamation.

## Impact

- **Core:** `DefaultPrompts` (Opener, Continue) and `ContinuationFilter` in `Text/TextUtilities.cs`.
- **Tests:** Core (`ContinuationFilterTests`).
