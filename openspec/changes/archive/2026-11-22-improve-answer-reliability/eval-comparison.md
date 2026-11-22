# Eval comparison

`tools/answer-eval`, 3 runs per case, live models (`gemma-audio` opener and decisions, `reasoning-local` continuation),
fixed search results.

| Stage | Passed | Report |
| --- | --- | --- |
| Baseline (before the change) | 54/75 | eval-baseline.md (41/63 on the first 9 cases, 12/12 on the two cases added later, and 1/3 on the corrected Avalon rule, which the first run scored 0/3) |
| New prompts and repeat removal only | 62/75 | eval-prompts.md (before the corrected Avalon rule: 0/3 there) |
| Prompts, memory hook and cleanup | 75/75 | eval-final.md |

Rule corrected during the change: "no invented product category" flagged any category word, even inside a hedged
guess (« il pourrait s'agir d'un produit de purification »). It became "category only as a hedged guess", which
targets the session's failure (« Avalon, c'est une marque… de soins capillaires », asserted). Re-scored on the saved
texts: baseline 1/3, prompts 3/3.

The remark and the follow-up question passed at baseline too (decisions run at temperature 0). The live failures
came with the spoken session's transcription and longer context. The prompts were tightened anyway.
