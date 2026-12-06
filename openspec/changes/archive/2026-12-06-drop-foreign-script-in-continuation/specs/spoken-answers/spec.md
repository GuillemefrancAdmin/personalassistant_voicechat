## ADDED Requirements

### Requirement: Continuation keeps to French script
The app SHALL remove Chinese, Japanese and Korean characters (CJK ideographs, kana, hangul syllables and CJK
punctuation) from the relay continuation before it is shown or spoken, including a run split across deltas, keeping one
space where a removed word stood between two words. It SHALL report the removed characters in the answer's stats as
`foreignDropped` and in the log.

#### Scenario: Chinese word in a French sentence
- **WHEN** the continuation model streams "Qu'est-ce que tu veux探讨 ?"
- **THEN** the answer reads "Qu'est-ce que tu veux ?" and `foreignDropped` is "探讨"

#### Scenario: Word split across deltas
- **WHEN** the continuation streams "On peut en 讨" then "论 parler ensemble."
- **THEN** the answer reads "On peut en parler ensemble." with a single space
