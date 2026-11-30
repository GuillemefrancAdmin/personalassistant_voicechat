# Tasks

## 1. Restated sentences

- [x] 1.1 Make `ContinuationFilter` hold the continuation back sentence by sentence and drop a sentence that restates the opening (at least three words, 75 % of them in the opening, tags ignored). Verify: ContinuationFilterTests for the two cases seen live, a restatement in the middle, streamed characters, new content, short sentences, a decimal number, and no opening.
- [x] 1.2 Verify live: an ordinary question (« Pourquoi le ciel est bleu ? ») keeps its whole continuation. A restatement in other words (« Je suis Georges… » then « Je m'appelle Georges. », half its words in the opening) still passes: a word-overlap check cannot catch it, and a true assistant prefill on the relay route was tried and still restated.
