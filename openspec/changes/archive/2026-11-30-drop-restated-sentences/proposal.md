# Proposal

## Why

In relay answers, the stronger model still says the opening again in other words, even serially (Qualité), where it is told what was already spoken and asked not to repeat it:
- « Je m'appelle Georges, pour que tu saches. » then « Je m'appelle Georges. »
- « Je suis là pour t'aider avec toutes tes questions. » then « Je crois qu'il y a un petit malentendu. Je suis là pour répondre à tes questions. »

The continuation filter only removes a word-for-word repeat at the start, so a reworded repeat, or one in the middle or at the end, is spoken.

## What Changes

- **The continuation filter:** the continuation is held back sentence by sentence, and a sentence of at least three words is dropped when at least 75 % of its words are words of the opening (inline tags such as « [sigh] » do not count). This applies wherever the sentence comes in the continuation, in every reactivity level. A sentence with new content, or a short one (« Oui. »), stays.

## Capabilities

### New Capabilities

### Modified Capabilities
- `spoken-answers`: the continuation does not restate the opening in other words.

## Impact

- **Core:** `ContinuationFilter` in `Text/TextUtilities.cs`. The continuation is shown a sentence at a time (it is spoken a sentence at a time already).
- **Tests:** Core (`ContinuationFilterTests`).
- **Control:** no new action or setting.
