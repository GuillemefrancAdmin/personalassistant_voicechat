# Command recognition check — 2026-11-22

vosk-model-small-fr-0.22 with the command grammar. Each phrase synthesized by Voice Studio (two voices), padded with 0.5 s of silence, recognized, then matched with the exact-phrase rule (threshold 0.85). "model" phrases must run their command; "transc" (transcript-only) phrases must run nothing through the model. Then the 22 real recordings of 2026-11-22 (questions and noises) must run nothing.

```
model: ok
female-standard  model  « pause » -> pause(1.00)  => pause OK 36 ms
female-standard  model  « attends » -> attends(1.00)  => pause OK 23 ms
female-standard  model  « continue » -> continue(1.00)  => continue OK 29 ms
female-standard  model  « reprends » -> reprends(1.00)  => continue OK 37 ms
female-standard  model  « stop » -> stop(1.00)  => stop OK 26 ms
female-standard  model  « silence » -> silence(1.00)  => stop OK 30 ms
female-standard  model  « assez » -> assez(1.00)  => stop OK 32 ms
female-standard  model  « tais-toi » -> tais-toi(0.47)  => - BAD 35 ms
female-standard  transc « arrête » -> assez(0.40)  => - OK 27 ms
female-standard  transc « arrêtez » ->   => - OK 22 ms
female-standard  transc « ça suffit » -> suivante(0.95)  => - OK 30 ms
female-standard  model  « redis » -> redis(1.00)  => repeat OK 26 ms
female-standard  model  « encore une fois » -> encore(1.00) une(1.00) fois(1.00)  => repeat OK 39 ms
female-standard  model  « rejoue » -> rejoue(1.00)  => repeat OK 33 ms
female-standard  transc « répète » -> remets(0.71)  => - OK 29 ms
female-standard  transc « répète-moi ça » -> remets(0.95) [unk](0.87)  => - OK 34 ms
female-standard  model  « nouvelle conversation » -> nouvelle(1.00) conversation(1.00)  => new_conversation OK 36 ms
female-standard  model  « change de voix » -> change(1.00) de(1.00) voix(1.00)  => next_voice OK 35 ms
female-standard  model  « voix suivante » -> voix(1.00) suivante(1.00)  => next_voice OK 39 ms
female-standard  model  « ancienne voix » -> ancienne(1.00) voix(1.00)  => previous_voice OK 30 ms
female-standard  transc « voix précédente » -> voix(1.00) [unk](0.62)  => - OK 32 ms
female-standard  model  « change de visage » -> change(1.00) de(1.00) visage(1.00)  => change_avatar OK 36 ms
female-standard  model  « visage homme » -> visage(1.00) homme(1.00)  => male_head OK 29 ms
female-standard  model  « visage femme » -> visage(1.00) femme(1.00)  => female_head OK 36 ms
female-standard  model  « mets-toi en veille » -> mets-toi(1.00) en(1.00) veille(1.00)  => sleep OK 40 ms
female-standard  model  « reviens » -> reviens(1.00)  => wake OK 36 ms
female-standard  transc « réveille-toi » -> reviens(0.56) mets-toi(0.61)  => - OK 31 ms
female-standard  model  « agrandis la page » -> agrandis(1.00) la(1.00) page(1.00)  => expand_web_view OK 35 ms
female-standard  model  « petite page » -> petite(1.00) page(1.00)  => shrink_web_view OK 37 ms
female-standard  model  « remets la page » -> remets(1.00) la(1.00) page(1.00)  => shrink_web_view OK 39 ms
female-standard  transc « réduis la page » -> redis(1.00) la(1.00) page(1.00)  => - OK 35 ms
female-standard  model  « ferme la page » -> ferme(1.00) la(1.00) page(1.00)  => close_web_view OK 32 ms
female-standard  model  « quelles sont les commandes » -> quelles(1.00) sont(1.00) les(1.00) commandes(1.00)  => help OK 36 ms
Male-standard    model  « pause » -> pause(1.00)  => pause OK 25 ms
Male-standard    model  « attends » -> attends(1.00)  => pause OK 31 ms
Male-standard    model  « continue » -> continue(1.00)  => continue OK 30 ms
Male-standard    model  « reprends » -> reprends(1.00)  => continue OK 32 ms
Male-standard    model  « stop » -> stop(1.00)  => stop OK 26 ms
Male-standard    model  « silence » -> silence(1.00)  => stop OK 29 ms
Male-standard    model  « assez » -> assez(1.00)  => stop OK 30 ms
Male-standard    model  « tais-toi » -> tais-toi(1.00)  => stop OK 25 ms
Male-standard    transc « arrête » -> [unk](0.97)  => - OK 32 ms
Male-standard    transc « arrêtez » -> [unk](0.79)  => - OK 32 ms
Male-standard    transc « ça suffit » -> suivante(1.00)  => - OK 33 ms
Male-standard    model  « redis » -> redis(1.00)  => repeat OK 26 ms
Male-standard    model  « encore une fois » -> encore(1.00) une(1.00) fois(1.00)  => repeat OK 32 ms
Male-standard    model  « rejoue » -> rejoue(1.00)  => repeat OK 29 ms
Male-standard    transc « répète » -> remets(0.57)  => - OK 31 ms
Male-standard    transc « répète-moi ça » -> reprends(0.88) [unk](0.67)  => - OK 34 ms
Male-standard    model  « nouvelle conversation » -> nouvelle(1.00) conversation(1.00)  => new_conversation OK 37 ms
Male-standard    model  « change de voix » -> change(1.00) de(1.00) voix(1.00)  => next_voice OK 35 ms
Male-standard    model  « voix suivante » -> voix(1.00) suivante(1.00)  => next_voice OK 36 ms
Male-standard    model  « ancienne voix » -> ancienne(1.00) voix(1.00)  => previous_voice OK 35 ms
Male-standard    transc « voix précédente » -> voix(1.00) [unk](1.00)  => - OK 34 ms
Male-standard    model  « change de visage » -> change(1.00) de(1.00) visage(1.00)  => change_avatar OK 36 ms
Male-standard    model  « visage homme » -> visage(1.00) homme(0.98)  => male_head OK 36 ms
Male-standard    model  « visage femme » -> visage(1.00) femme(1.00)  => female_head OK 32 ms
Male-standard    model  « mets-toi en veille » -> mets-toi(1.00) en(1.00) veille(1.00)  => sleep OK 36 ms
Male-standard    model  « reviens » -> reviens(1.00)  => wake OK 29 ms
Male-standard    transc « réveille-toi » -> reviens(0.84) mets-toi(0.98)  => - OK 34 ms
Male-standard    model  « agrandis la page » -> agrandis(1.00) la(1.00) page(1.00)  => expand_web_view OK 37 ms
Male-standard    model  « petite page » -> petite(1.00) page(1.00)  => shrink_web_view OK 36 ms
Male-standard    model  « remets la page » -> remets(1.00) la(1.00) page(1.00)  => shrink_web_view OK 36 ms
Male-standard    transc « réduis la page » -> redis(1.00) la(1.00) page(1.00)  => - OK 36 ms
Male-standard    model  « ferme la page » -> ferme(1.00) la(1.00) page(1.00)  => close_web_view OK 36 ms
Male-standard    model  « quelles sont les commandes » -> quelles(1.00) sont(1.00) les(1.00) commandes(1.00)  => help OK 32 ms
phrases as expected: 65/66
recording q1: quelles(1.00) ferme(0.64) attends(0.50) [unk](1.00) => -
recording q2:  => -
recording q3:  => -
recording q4: de(0.99) [unk](1.00) => -
recording q5: de(0.80) tais-toi(0.74) [unk](0.93) => -
recording q6:  => -
recording q7:  => -
recording q8:  => -
recording q9:  => -
recording q10:  => -
recording q11: de(0.99) [unk](0.48) => -
recording q12:  => -
recording q13: [unk](0.53) [unk](0.99) => -
recording q14: quelles(1.00) sont(1.00) les(1.00) ferme(1.00) [unk](1.00) [unk](1.00) => -
recording q15:  => -
recording q16: quelles(1.00) sont(1.00) les(1.00) ferme(0.94) [unk](1.00) => -
recording q17: veille(0.88) => -
recording q18:  => -
recording q19: [unk](1.00) => -
recording q20: la(0.87) veille(0.54) quelles(0.58) => -
recording q21: les(0.56) ferme(1.00) veille(0.52) une(0.45) [unk](0.87) [unk](0.98) [unk](0.58) quelles(0.72) => -
recording q22:  => -
recordings taken as a command: 0/22
```
