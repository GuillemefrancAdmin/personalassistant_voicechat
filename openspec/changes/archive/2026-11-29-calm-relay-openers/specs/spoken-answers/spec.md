# Spec Delta

## ADDED Requirements

### Requirement: Openings say something
The opener prompt SHALL ask that a remark be answered with a sentence that says something about it, never a bare exclamation (« Super ! », « Eh oui ! »). When the user only agrees or confirms (« Exactement. », « Oui. », « D'accord. »), the opening SHALL go on calmly with the topic instead of exclaiming back. The continuation prompt SHALL ask the model not to react again with an exclamation or an interjection.

#### Scenario: User confirms
- **WHEN** the user says « Exactement. » after talking about CNC machines
- **THEN** the opening is a calm sentence about the topic, not « Eh oui ! » or « Oh mais oui ! »

### Requirement: Continuation does not echo the opening's exclamation
When the continuation starts with a short exclamation (at most five words, ending with « ! ») whose words are all interjections or words of the opening, it SHALL be removed before it is shown or spoken. When the opening already reacted (it starts with an interjection or ends with « ! »), a leading « Ah, », « Oh, » or « Eh, » in the continuation SHALL be removed and the rest of the sentence kept, capitalised; otherwise it stays (« Ah, j'ai trouvé… » after « D'accord, je lance la recherche. »).

#### Scenario: Echoed reaction
- **WHEN** after the opening « Super ! » the continuation streams « Ah, super ! Ça, c'est très technique. »
- **THEN** the answer reads « Super ! Ça, c'est très technique. »

#### Scenario: New content kept, its « Ah, » removed
- **WHEN** after the opening « Super ! » the continuation streams « Ah, la mécanique ! C'est passionnant. »
- **THEN** the answer reads « Super ! La mécanique ! C'est passionnant. »
