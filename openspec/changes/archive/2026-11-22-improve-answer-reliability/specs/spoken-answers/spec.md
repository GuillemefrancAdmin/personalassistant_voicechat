# Spec Delta

## MODIFIED Requirements

### Requirement: Relay opening by Gemma
When "Relais modèle avancé" is checked, the question was transcribed, and `CONTINUE_MODEL` is set, Gemma SHALL be asked for only a brief spoken reaction (`OPENER_PROMPT`, `max_tokens` 100) of at most 12 words, that may name the subject only with the user's own words and adds no fact, name, number, description or opinion about it. In any other case, relay SHALL be off for that answer.

#### Scenario: Relay off without continue model
- **WHEN** relay is checked but CONTINUE_MODEL is empty
- **THEN** the answer is generated normally and the stats report `relay` = false

#### Scenario: Unknown brand
- **WHEN** the question is « reconstiteur d'eau de marque Avalon. »
- **THEN** the opening says nothing about what Avalon makes, for example « Avalon, voyons ça. »

## ADDED Requirements

### Requirement: Continuation does not repeat the opening
If the continuation starts by repeating text already said (the opening, or `SEARCH_ACCEPTED_TEXT`), compared without case, punctuation or extra spaces, the repeated part SHALL be removed before it is shown or spoken. The continuation prompt SHALL tell the model never to build on the opening's content.

#### Scenario: Repeated search acknowledgement
- **WHEN** after « D'accord, je lance la recherche. » the continuation streams « D'accord, je lance la recherche. Ah, j'ai trouvé… »
- **THEN** the answer reads « D'accord, je lance la recherche. Ah, j'ai trouvé… » with the sentence once

### Requirement: Specifics are not guessed
The answer prompts SHALL tell the model that when it does not know a specific product, brand, local business, place or person, it says so plainly and asks for a detail or offers a web search, instead of describing it.

#### Scenario: Unknown product
- **WHEN** the user asks about « un réchaud 10 L d'eau de la marque Avalon » with web search off
- **THEN** the answer says it doesn't know this product and asks for a detail, without inventing its features
