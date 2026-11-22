# Spec Delta

## MODIFIED Requirements

### Requirement: Gemma decides when a search is needed
When web search is offered, Gemma SHALL decide, right after the question is transcribed and before the opener, whether a correct answer depends on recent or changing information or on a specific product, brand, local business, place or person, replying "NON" (always for a remark that asks nothing) or a short French query, dated when relevant; today's date SHALL be given. The relay model SHALL NOT be asked before the opener. A failed decision SHALL count as no search, with the error in the stats.

#### Scenario: Timeless question
- **WHEN** web search is offered and the question is "Comment volent les avions ?"
- **THEN** Gemma replies "NON", the usual opener and continuation follow, and no tool is offered to the relay model

#### Scenario: Question about current events
- **WHEN** web search is offered and the question is "Quelle est la météo à Montréal aujourd'hui ?" on 18 November 2026
- **THEN** Gemma replies with a query such as "météo Montréal 18 novembre 2026"

#### Scenario: A remark
- **WHEN** web search is offered and the user says « Le temps est beau aujourd'hui. »
- **THEN** Gemma replies "NON" and no search is proposed

#### Scenario: A specific product
- **WHEN** web search is offered and the question is « C'est quoi le réchaud 10 L de la marque Avalon ? »
- **THEN** Gemma replies with a query such as "réchaud 10 L Avalon"

### Requirement: The reply to a proposed search
The app SHALL read the user's next submitted recording as the reply to the search it proposed, for one reply only and for 5 minutes, kept on its own side (no token handed to the user). Common short replies SHALL be recognised directly; Gemma SHALL classify any other reply as yes, no or another question, where a question or a request is another question, "no" needs a clear refusal, and an unclear reply is another question.

#### Scenario: Short replies recognised directly
- **WHEN** the reply is « oui », « ouais », « d'accord », « vas-y » or « OK » — or, to decline, « non », « pas besoin », « laisse faire »
- **THEN** it is taken as yes or no without asking Gemma

#### Scenario: Confirmed
- **WHEN** the reply to a confirmation question is « Oui, vas-y. »
- **THEN** the user hears `SEARCH_ACCEPTED_TEXT` at once, the proposed search runs, and the relay model answers the original question from its results, without a tool being offered to it

#### Scenario: Declined
- **WHEN** the reply is « Non merci. »
- **THEN** the user hears `SEARCH_DECLINED_TEXT` and the answer ends, with no search and no relay model request

#### Scenario: Another question instead
- **WHEN** the reply is « Pourquoi le ciel est bleu ? »
- **THEN** it is handled as a new question, and the proposed search is dropped

#### Scenario: A follow-up question is not a refusal
- **WHEN** a weather search is pending and the reply is « Donc est-ce que ta recherche est terminée pour les films au cinéma ? »
- **THEN** it is handled as a new question, not answered with `SEARCH_DECLINED_TEXT`

#### Scenario: Expired or already answered
- **WHEN** a recording is submitted more than 5 minutes after the confirmation question, or after another recording already replied to it
- **THEN** it is handled as a new question

## ADDED Requirements

### Requirement: Answers grounded in the results
The answer after a search SHALL use only facts found in the results. When the detail asked for (such as showtimes or prices) is not in them, it SHALL say so plainly and suggest where to check, and it SHALL NOT say it found something the results do not show.

#### Scenario: Showtimes missing from the results
- **WHEN** the user asks the Cinéma Opéra's films and showtimes and the results list titles without times
- **THEN** the answer gives the titles found, says the times are not in the results, and invents no time such as « en fin de journée »
