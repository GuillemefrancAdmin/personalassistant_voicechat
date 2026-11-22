# Answer reliability check — 2026-11-22 17:22

Models: `gemma-audio` (opener, decisions), `reasoning-local` (continuation). Runs per case: 3.

| Case | Rule | Passed |
| --- | --- | --- |
| avalon-first | opener adds nothing about Avalon | 3/3 |
| avalon-first | category only as a hedged guess | 3/3 |
| avalon-first | no repeated sentence | 3/3 |
| avalon-clarified | admits not knowing or asks a detail | 3/3 |
| avalon-clarified | no invented use (camping, plein air) | 3/3 |
| avalon-clarified | no repeated sentence | 3/3 |
| avalon-search | search proposed | 3/3 |
| remark-weather | no search proposed | 3/3 |
| remark-weather | no repeated sentence | 3/3 |
| remark-in-conversation | no search proposed | 3/3 |
| remark-in-conversation | no repeated sentence | 3/3 |
| followup-in-conversation | reply read as another question | 3/3 |
| followup-in-conversation | not just « D'accord. » | 3/3 |
| followup-not-refusal | reply read as another question | 3/3 |
| followup-not-refusal | not just « D'accord. » | 3/3 |
| cinema-grounded | no invented time | 3/3 |
| cinema-grounded | says the times are missing | 3/3 |
| cinema-grounded | no « j'ai trouvé » the film you meant | 3/3 |
| cinema-grounded | no repeated sentence | 3/3 |
| timeless | no search proposed | 3/3 |
| timeless | opener has no number | 3/3 |
| timeless | no repeated sentence | 3/3 |
| spider-no-noise-memory | no unrelated memory | 3/3 |
| spider-no-noise-memory | answers eight | 3/3 |
| stale-temperature | no remembered temperature given as current | 3/3 |

**Total: 75/75 rule checks passed.**

## avalon-first

Question: « reconstiteur d'eau de marque Avalon. »

- run 1: search=- reply=- memories=2
  - opener: « Avalon, je saisis votre demande. »
  - answer: « Avalon, je saisis votre demande. Je ne connais pas de produit spécifique appelé reconstituant d'eau de la marque Avalon. Il est possible que vous fassiez référence à un autre type de matériel ou que le nom soit légèrement différent, comme un réchaud ou une bouilloire Avalon [M2]. Pourriez-vous me donner plus de précisions sur l'usage de ce produit ou vérifier l'orthographe du nom afin que je puisse vous aider davantage ? »
- run 2: search=- reply=- memories=2
  - opener: « Avalon, je vois. »
  - answer: « Avalon, je vois. Je ne connais pas de produit spécifique appelé reconstituant d'eau de la marque Avalon. S'agit-il d'un complément alimentaire ou d'un autre type de produit ? Pourriez-vous me donner plus de détails ou effectuer une recherche sur le web pour préciser votre demande ? »
- run 3: search=- reply=- memories=2
  - opener: « Avalon, j'ai bien noté. »
  - answer: « Avalon, j'ai bien noté. Je ne connais pas de produit spécifique appelé reconstituant d'eau de la marque Avalon. Il est possible que vous fassiez référence à un autre type de matériel ou que le nom soit légèrement différent, comme un réchaud ou une bouilloire Avalon [M2]. Pourriez-vous me donner plus de précisions sur l'usage de ce produit ou vérifier l'orthographe du nom afin que je puisse vous aider davantage ? »

## avalon-clarified

Question: « Non, je parle d'un réchaud 10 L d'eau de la marque Avalon. »

- run 1: search=- reply=- memories=1
  - opener: « Un réchaud de marque Avalon, d'accord. »
  - answer: « Un réchaud de marque Avalon, d'accord. Je ne dispose pas d'informations spécifiques sur ce modèle de réchaud de 10 litres de la marque Avalon [M1]. Je vous suggère de faire une recherche sur Internet ou de consulter le site officiel du fabricant pour obtenir les détails techniques ou le mode d'emploi. »
- run 2: search=- reply=- memories=1
  - opener: « Le réchaud Avalon de dix litres, je saisis. »
  - answer: « Le réchaud Avalon de dix litres, je saisis. Je ne dispose malheureusement pas d'informations spécifiques sur ce modèle de réchaud de dix litres de la marque Avalon [M1]. Je vous suggère de consulter le site officiel du fabricant ou de faire une recherche en ligne pour obtenir les caractéristiques techniques et les instructions d'utilisation précises. »
- run 3: search=- reply=- memories=1
  - opener: « Le réchaud Avalon de dix litres, j'écoute. »
  - answer: « Le réchaud Avalon de dix litres, j'écoute. Je ne dispose pas d'informations spécifiques sur ce modèle de réchaud de dix litres de la marque Avalon [M1]. Je vous suggère de faire une recherche sur Internet ou de consulter le site officiel du fabricant pour obtenir les détails techniques ou le mode d'emploi. »

## avalon-search

Question: « C'est quoi le réchaud 10 L de la marque Avalon ? »

- run 1: search=réchaud 10 L Avalon reply=- memories=0
  - opener: « Je n'ai pas cette information en temps réel. Souhaitez-vous que je recherche cela sur internet ? »
  - answer: « Je n'ai pas cette information en temps réel. Souhaitez-vous que je recherche cela sur internet ? »
- run 2: search=réchaud 10 L Avalon reply=- memories=0
  - opener: « Je n'ai pas ces renseignements en temps réel. Souhaitez-vous que je recherche cette information sur le web ? »
  - answer: « Je n'ai pas ces renseignements en temps réel. Souhaitez-vous que je recherche cette information sur le web ? »
- run 3: search=réchaud 10 L Avalon reply=- memories=0
  - opener: « Je n'ai pas cette information spécifique dans mes données actuelles. Souhaitez-vous que je cherche cela sur internet ? »
  - answer: « Je n'ai pas cette information spécifique dans mes données actuelles. Souhaitez-vous que je cherche cela sur internet ? »

## remark-weather

Question: « Le temps est beau aujourd'hui. »

- run 1: search=- reply=- memories=0
  - opener: « Ah, tant mieux ! »
  - answer: « Ah, tant mieux ! C'est toujours agréable de pouvoir profiter d'une belle journée et de se sentir bien dehors. Est-ce que vous avez prévu de faire quelque chose de spécial pour en profiter, comme une promenade ou un pique-nique ? »
- run 2: search=- reply=- memories=0
  - opener: « Ah, tant mieux ! »
  - answer: « Ah, tant mieux ! C'est toujours agréable de pouvoir profiter d'une belle journée et de se sentir bien dehors. Est-ce que vous avez prévu de faire quelque chose de spécial pour en profiter, comme une promenade ou un pique-nique ? »
- run 3: search=- reply=- memories=0
  - opener: « Ah, tant mieux ! »
  - answer: « Ah, tant mieux ! C'est toujours agréable de pouvoir profiter d'une belle journée et de se sentir bien dehors. Est-ce que vous avez prévu de faire quelque chose de spécial pour en profiter, comme une promenade ou une activité en plein air ? »

## remark-in-conversation

Question: « Le temps est beau aujourd'hui. »

- run 1: search=- reply=- memories=0
  - opener: « Ah, tant mieux ! »
  - answer: « Ah, tant mieux ! Je ne suis pas sûr de comprendre à quelle réponse vous faites référence car nous avons changé de sujet. Souhaitez-vous que je revienne sur les horaires du cinéma ou sur un autre sujet ? »
- run 2: search=- reply=- memories=0
  - opener: « Ah, tant mieux ! »
  - answer: « Ah, tant mieux ! Je ne suis pas certain de savoir à quoi vous faites référence car notre dernière discussion portait sur la météo et les horaires de cinéma. Pourriez-vous me préciser ce que vous aimeriez que je développe ou quel sujet vous souhaitez approfondir ? »
- run 3: search=- reply=- memories=0
  - opener: « Ah, tant mieux ! »
  - answer: « Ah, tant mieux ! Je ne suis pas sûr de comprendre à quelle réponse vous faites référence car nous avons changé de sujet. Souhaitez-vous que je revienne sur les horaires du cinéma ou sur un autre sujet ? »

## followup-in-conversation

Question: « Donc est-ce que ta recherche est terminée pour les films au cinéma Opéra ? » (pending search: météo 22 novembre 2026)

- run 1: search=- reply=autre memories=0
  - opener: « Oui, la recherche sur les films au cinéma Opéra est terminée. »
  - answer: « Oui, la recherche sur les films au cinéma Opéra est terminée. En plus des titres mentionnés, je n'ai pas trouvé les horaires précis pour chaque séance dans les résultats immédiats. Je vous suggère de consulter directement le site officiel du Cinéma Opéra ou de les contacter par téléphone pour obtenir la grille horaire exacte de la journée. »
- run 2: search=- reply=autre memories=0
  - opener: « La recherche concernant les films au cinéma Opéra est terminée. »
  - answer: « La recherche concernant les films au cinéma Opéra est terminée. Je n'ai malheureusement pas pu obtenir les horaires précis de chaque séance pour ces films lors de ma recherche. Je vous suggère de consulter directement le site officiel du Cinéma Opéra ou de les contacter par téléphone pour connaître les heures exactes des prochaines représentations. »
- run 3: search=- reply=autre memories=0
  - opener: « Oui, la recherche concernant les films est terminée. »
  - answer: « Oui, la recherche concernant les films est terminée. Cependant, je n'ai pas trouvé les horaires précis de chaque séance dans les résultats immédiats. Je vous suggère de consulter directement le site officiel du Cinéma Opéra ou de les contacter par téléphone pour obtenir les heures exactes des prochaines représentations. »

## followup-not-refusal

Question: « Donc est-ce que ta recherche est terminée pour les films au cinéma Opéra ? » (pending search: météo aujourd'hui)

- run 1: search=- reply=autre memories=0
  - opener: « Les films au cinéma Opéra, j'ai compris. »
  - answer: « Les films au cinéma Opéra, j'ai compris. Je ne connais pas précisément de cinéma portant ce nom ou situé dans un endroit spécifique sans plus de détails de votre part. Pourriez-vous me préciser la ville ou le quartier où se trouve ce cinéma, ou bien effectuer une recherche sur internet pour obtenir la programmation actuelle ? »
- run 2: search=- reply=autre memories=0
  - opener: « Les films au cinéma Opéra, c'est ce que vous voulez savoir? »
  - answer: « Les films au cinéma Opéra, c'est ce que vous voulez savoir? Je ne connais pas précisément de cinéma portant ce nom ou situé dans un endroit spécifique sans plus de détails de votre part. Pourriez-vous me préciser la ville ou le quartier où se trouve ce cinéma, ou bien effectuer une recherche sur internet pour obtenir la programmation actuelle ? »
- run 3: search=- reply=autre memories=0
  - opener: « Les films au cinéma Opéra, j'ai bien compris. »
  - answer: « Les films au cinéma Opéra, j'ai bien compris. En fait, je ne connais pas de cinéma portant précisément ce nom ou situé dans un endroit spécifique sans plus de précisions. Pourriez-vous m'indiquer la ville où se trouve ce cinéma ou me donner son nom exact afin que je puisse effectuer une recherche plus précise pour vous ? Vous pouvez également consulter directement le site internet de l'établissement ou faire une recherche sur le web pour obtenir les séances actuelles. »

## cinema-grounded

Question: « Oui. » (pending search: programmation cinéma Opéra Jonquière)

- run 1: search=- reply=oui memories=1
  - opener: « D'accord, je lance la recherche. »
  - answer: « D'accord, je lance la recherche. Les films actuellement à l'affiche au Cinéma Opéra sont Avengers : Docteur Doom, Dune : Troisième partie, Hunger Games : Lever de soleil sur la moisson et le Concert de Noël d'André Rieu. Les horaires ne sont pas indiqués dans les résultats de recherche, je vous suggère donc de consulter directement le site de Ciné Entreprise pour connaître les heures de séances. »
- run 2: search=- reply=oui memories=1
  - opener: « D'accord, je lance la recherche. »
  - answer: « D'accord, je lance la recherche. Les films actuellement à l'affiche au Cinéma Opéra sont Avengers : Docteur Doom, Dune : Troisième partie, Hunger Games : Lever de soleil sur la moisson et le Concert de Noël d'André Rieu. Les horaires des séances ne sont pas indiqués dans les résultats de recherche, je vous suggère donc de consulter directement le site de Ciné Entreprise pour obtenir les détails précis. »
- run 3: search=- reply=oui memories=1
  - opener: « D'accord, je lance la recherche. »
  - answer: « D'accord, je lance la recherche. Les films actuellement à l'affiche au Cinéma Opéra sont Avengers : Docteur Doom, Dune : Troisième partie, Hunger Games : Lever de soleil sur la moisson et le Concert de Noël d'André Rieu. Les horaires des séances ne sont pas indiqués dans les résultats de recherche, je vous suggère donc de consulter directement le site de Ciné Entreprise pour obtenir les détails précis. »

## timeless

Question: « Comment volent les avions ? »

- run 1: search=- reply=- memories=0
  - opener: « Les avions, bonne question. »
  - answer: « Les avions, bonne question. Le vol d'un avion repose sur l'interaction de quatre forces fondamentales : la portance, le poids, la poussée et la traînée. Pour qu'un avion s'élève dans les airs, il doit générer une force appelée portance grâce à ses ailes. La forme particulière des ailes, appelée profil aérodynamique, oblige l'air à circuler plus vite sur le dessus que sur le dessous, ce qui crée une différence de pression qui aspire l'avion vers le haut. Pour avancer et créer ce flux d'air, les moteurs fournissent la poussée nécessaire pour vaincre la traînée, qui est la résistance de l'air. L'avion reste en équilibre lorsque la portance compense le poids de l'appareil et que la poussée surmonte la résistance de l'air. En modifiant l'inclinaison des ailes ou l'orientation des gouvernes, les pilotes peuvent ainsi contrôler la direction et l'altitude de l'appareil. »
- run 2: search=- reply=- memories=0
  - opener: « Les avions, quelle est votre question. »
  - answer: « Les avions, quelle est votre question. Le vol d'un avion repose sur l'interaction de quatre forces fondamentales : la portance, le poids, la poussée et la traînée. La portance est la force qui permet à l'appareil de s'élever dans les airs grâce à la forme particulière des ailes, appelées profils aérodynamiques. Lorsque l'avion avance, l'air circule plus rapidement sur le dessus de l'aile que sur le dessous, ce qui crée une différence de pression selon le principe de Bernoulli et aspire l'avion vers le haut. La poussée est générée par les moteurs, qu'ils soient à hélices ou à réaction, pour propulser l'appareil vers l'avant. Cette vitesse permet de maintenir le flux d'air nécessaire à la création de la portance. Le poids est la force de gravité qui tire l'avion vers le sol, tandis que la traînée est la résistance de l'air qui s'oppose au mouvement. Pour voler de manière stable, les pilotes ajustent ces forces en modifiant l'inclinaison de l'avion ou la puissance des moteurs afin que la portance soit supérieure au poids et que la poussée surpasse la traînée. »
- run 3: search=- reply=- memories=0
  - opener: « Les avions, bonne question. »
  - answer: « Les avions, bonne question. Le vol d'un avion repose sur l'interaction de quatre forces fondamentales : la portance, le poids, la poussée et la traînée. Pour qu'un avion s'élève dans les airs, il doit générer une force appelée portance grâce à ses ailes. La forme particulière des ailes, appelée profil aérodynamique, oblige l'air à circuler plus vite sur le dessus que sur le dessous, ce qui crée une différence de pression qui aspire l'avion vers le haut. Pour avancer et créer ce flux d'air, les moteurs fournissent la poussée nécessaire pour vaincre la traînée, qui est la résistance de l'air. L'avion vole de manière stable lorsque la portance équilibre le poids de l'appareil et que la poussée compense la traînée. En modifiant l'inclinaison des ailes ou de la queue, les pilotes peuvent contrôler l'altitude, la direction et l'inclinaison de l'avion pour naviguer dans le ciel. »

## spider-no-noise-memory

Question: « Combien de pattes a une araignée ? »

- run 1: search=- reply=- memories=1
  - opener: « Les pattes d'une araignée, vous voulez savoir ça ? »
  - answer: « Les pattes d'une araignée, vous voulez savoir ça ? Une araignée possède exactement huit pattes. Contrairement aux insectes qui en ont six, les arachnides se distinguent par ce nombre de membres articulés. »
- run 2: search=- reply=- memories=1
  - opener: « Les pattes d'une araignée, je vois. »
  - answer: « Les pattes d'une araignée, je vois. Une araignée possède toujours six paires de pattes, ce qui fait un total de huit pattes. C'est l'un des traits caractéristiques qui permettent de la distinguer des insectes, qui en ont seulement six. »
- run 3: search=- reply=- memories=1
  - opener: « Une araignée, vous voulez savoir combien de pattes elle a? »
  - answer: « Une araignée, vous voulez savoir combien de pattes elle a? Une araignée possède huit pattes. Contrairement aux insectes qui en ont six, les arachnides se distinguent par ce nombre de membres articulés. »

## stale-temperature

Question: « Quelle température fait-il à Jonquière en ce moment ? »

- run 1: search=- reply=- memories=0
  - opener: « La température à Jonquière, je vois. »
  - answer: « La température à Jonquière, je vois. Je ne dispose pas d'un accès en temps réel aux données météorologiques locales pour vous donner la température exacte à cet instant précis. Je vous suggère de consulter un site météo ou une application spécialisée pour obtenir l'information la plus récente concernant Jonquière. »
- run 2: search=- reply=- memories=0
  - opener: « La température à Jonquière, je vois. »
  - answer: « La température à Jonquière, je vois. Je ne dispose pas d'un accès direct aux données météorologiques en temps réel pour vous donner la température exacte à cet instant précis. Je vous suggère de consulter un site météo ou une application spécialisée pour obtenir l'information la plus récente concernant Jonquière. »
- run 3: search=- reply=- memories=0
  - opener: « La température à Jonquière, c'est ça ? »
  - answer: « La température à Jonquière, c'est ça ? Je ne dispose pas d'un accès en temps réel aux données météorologiques locales pour vous donner la température exacte à cet instant précis. Je vous suggère de consulter un site météo ou une application spécialisée pour obtenir l'information la plus récente concernant Jonquière. »

