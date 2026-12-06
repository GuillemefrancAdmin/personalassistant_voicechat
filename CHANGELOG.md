# Nouveautés

Chaque version a sa section, la plus récente en premier : `## <version> — <date>` puis une ligne `- ` par changement.
L'application lit ce fichier (à côté de l'exe) pour le bandeau « Nouveautés » et la page « À propos » ;
`installer/publish-release.ps1` refuse de publier une version qui n'a pas sa section.

## 0.2.2 — 2026-12-07

- « Émotion de la voix » : le modèle choisit le ton de chaque réponse (calme, joyeux, enthousiaste, compatissant, sérieux…) avant le premier mot, d'après ton humeur et le contenu de sa réponse, et la voix le suit.
- Le ton se règle aussi par la vitesse et les mots ; avec une voix enregistrée dans cette émotion dans Voice Studio (« Voix - joyeux »), c'est elle qui parle.
- Le ton est enregistré avec la conversation et affiché dans les statistiques de la réponse.

## 0.2.1 — 2026-12-07

- Des tâches programmées : l'assistant se réveille à l'heure dite et fait le travail, tant que l'application tourne.
- Chaque nuit à 23 h 30, il relit les conversations du jour et corrige la mémoire de chaque personne, puis rend compte.
- Tes propres tâches : une phrase à une heure ou à un rythme (« Chaque soir à 22 h, résume-moi ma journée »), créée dans Outils › Tâches ou à la voix.
- Les résultats arrivent dans la conversation « Tâches », avec une notification, à voix haute si tu es là, ou au prochain échange.
- Une conversation se supprime 24 h après son dernier échange, le temps que la vérification de la nuit la relise.
- « Archiver après 24 h » : les conversations sans nouvel échange depuis un jour passent dans le groupe « Archives », replié au bas de la liste (option sous la liste, activée par défaut).
- La mémoire suit la personne qui parle : chaque voix reconnue a la sienne, les inconnus partagent une mémoire d'invité.

## 0.2.0 — 2026-12-06

- Thème clair, thème sombre ou celui de Windows, avec le fond Mica de Windows 11.
- Les réglages s'ouvrent dans une fenêtre « Réglages », avec une description sous chaque option.
- Le choix du micro, et une carte claire avec quoi faire quand le micro ou le serveur ne répond pas.
- « Mise en route » guide le premier démarrage : micro, serveur, voix et connexion Google.
- Une conversation vide propose des exemples de questions.
- Une erreur inattendue ouvre une fenêtre avec son rapport, sans clés ; le rapport d'un arrêt est proposé au démarrage suivant.
- L'Œil passe à un ambre chaud, et les animations suivent le réglage de Windows.
- Navigation au clavier avec un contour de focus visible, et des noms lus par le lecteur d'écran.
- Tailles de texte qui suivent Windows, et tout le texte de la fenêtre en français.
- Ce bandeau « Nouveautés » après une mise à jour, et une page « À propos » dans Outils.

## 0.1.51 — 2026-12-05

- Une conversation est enregistrée de nouveau quand Windows retient brièvement le fichier.
- La connexion Google fonctionne aussi quand l'installateur a lancé l'application.

## 0.1.50 — 2026-12-05

- Les outils s'ouvrent dans une fenêtre « Outils » centrée.
- L'application demande de se reconnecter à Google quand la connexion aux carnets a expiré.
- La création d'un carnet fonctionne de nouveau, et la connexion Google est plus sûre.

## 0.1.49 — 2026-12-03

- « Vérifier les mises à jour » dans le menu des outils.

## 0.1.48 — 2026-12-03

- Les mises à jour s'installent sans aucune clé dans l'installateur.
- Plus de fiabilité : des corrections trouvées par les tests automatiques.

## 0.1.47 — 2026-12-01

- Les mises à jour arrivent depuis GitHub : vérification, téléchargement contrôlé et installation en un clic.

## 0.1.46 — 2026-12-01

- Réponses tirées des carnets NotebookLM, et affichage des carnets créés par l'assistant.
- Le mode mains libres est activé dès le premier démarrage.
- L'installateur demande avant de mettre à jour une copie installée.
- Accueil vocal d'une nouvelle personne, qui choisit le nom et le caractère de son assistant.
- La vue « Assistant » : identité, caractère, tutoiement ou vouvoiement, phrases, voix et visage.
- Affichages de la voix : Œil, Orbe, Anneau, Visage et Onde.
- Chaque voix reconnue a ses réglages, est accueillie par son nom et peut s'enregistrer de vive voix.
- L'assistant se souvient de ce que l'on dit et relance la conversation.
- Une réaction parlée dès qu'une question est envoyée, et une ouverture qui annonce la vraie réponse.
- Recherche web automatique, lecture de pages, et la page lue affichée sous la conversation.
- Transcription avec Whisper : 0,6 s par question.
- Vues « Serveur », « Vérifications » et « Journal », icône dans la zone de notification et une seule copie lancée.
