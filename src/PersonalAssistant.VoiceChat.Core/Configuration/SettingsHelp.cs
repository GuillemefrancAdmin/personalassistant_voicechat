namespace PersonalAssistant.VoiceChat.Core.Configuration;

/// <summary>The « Serveur » view's tooltip for each setting: what it does, what value it takes, its default. A Core test
/// fails when a setting of <see cref="SettingsCatalog"/> has none.</summary>
public static class SettingsHelp
{
    public static readonly IReadOnlyDictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        // Connexions
        ["LITELLM_BASE_URL"] = "Adresse du proxy LiteLLM qui donne accès aux modèles (Gemma, modèle avancé, Whisper, voix). " +
            "Une adresse http(s) complète se terminant d'habitude par /v1, par exemple http://100.105.126.85:4000/v1. Défaut : http://localaitools:4000/v1.",
        ["LITELLM_API_KEY"] = "Clé envoyée au proxy LiteLLM avec chaque demande (sa « master key » ou une clé virtuelle). Vide : aucune clé envoyée.",

        // Modèles
        ["LITELLM_MODEL"] = "Nom, dans LiteLLM, du petit modèle rapide (Gemma 4 E4B) qui transcrit au besoin et dit la première phrase. Défaut : fast-local.",
        ["CONTINUE_MODEL"] = "Nom, dans LiteLLM, du modèle plus intelligent qui écrit la suite de la réponse (relais). " +
            "Vide : le relais est désactivé et Gemma répond seul. Défaut : reasoning-local.",
        ["CONTINUE_MODEL_FAST"] = "Modèle avancé plus petit, utilisé seulement en Réactivité « Rapide ». Vide : CONTINUE_MODEL.",
        ["CONTINUE_REASONING_EFFORT"] = "Effort de réflexion demandé au modèle avancé : none, low, medium ou high. " +
            "« none » évite qu'il réfléchisse plusieurs secondes avant de parler. Vide : non envoyé. Défaut : low.",
        ["WHISPER_MODEL"] = "Nom du modèle Whisper chez LiteLLM (ou l'identifiant du modèle si l'adresse est speaches directement). Défaut : whisper.",
        ["WHISPER_LANGUAGE"] = "Langue parlée, en code à deux lettres (fr, en…). Vide : Whisper la devine (moins fiable). Défaut : fr.",
        ["ANSWER_FROM_TEXT"] = "Coché : la question est d'abord transcrite, puis Gemma répond au texte (bien plus juste). " +
            "Décoché : Gemma répond directement à l'audio. Défaut : coché.",
        ["TRANSCRIBE_TEMPERATURE"] = "Température des demandes de transcription à Gemma (un nombre de 0 ou plus). " +
            "0 l'empêche de répondre à la question au lieu de la transcrire. Vide : non envoyée. Défaut : 0.",

        // Voix
        ["VOICE_STUDIO_MODEL"] = "Nom de la route de synthèse vocale dans LiteLLM ; il refuse tout autre nom. Défaut : voicestudio-tts.",
        ["VOICE_STUDIO_VOICE"] = "Voix utilisée tant qu'aucune n'est choisie dans Réglages : un nom ou un identifiant de Voice Studio. Défaut : default.",
        ["VOICE_STUDIO_LANGUAGE"] = "Langue envoyée à Voice Studio pour la prononciation (fr, en…). Vide : il la devine, au risque d'un accent. Défaut : fr.",
        ["VOICE_STUDIO_NUM_STEP"] = "Nombre d'étapes de synthèse (un entier) : plus haut, voix plus soignée mais plus lente. Vide : la valeur du moteur.",
        ["VOICE_STUDIO_SEED"] = "Graine aléatoire de la synthèse (un entier) : la même graine donne une voix régulière d'une phrase à l'autre. " +
            "Vide : au hasard à chaque phrase. Défaut : 42.",
        ["VOICE_STUDIO_VOICES"] = "Voix proposées dans Réglages, séparées par des virgules (noms ou identifiants), dans l'ordre d'affichage. Vide : toutes les voix.",

        // Écoute
        ["VAD_MIN_VOICE_DB"] = "Mains libres : niveau (en dBFS, de -90 à 0) qu'un enregistrement doit atteindre 250 ms pour être envoyé ; " +
            "plus faible (un souffle, un bruit lointain), il est ignoré. Baisse-le (ex. -48) si ta voix est souvent ignorée. Défaut : -42.",
        ["ECHO_MARGIN_DB"] = "Mains libres, pendant que l'assistant parle : ta voix doit dépasser de ce nombre de dB l'écho de la sienne dans le micro " +
            "pour l'interrompre. 0 : seulement la marge fixe au-dessus du bruit. Défaut : 10.",
        ["EARLY_TRANSCRIPT_AFTER_MS"] = "Avec Whisper : après une pause de ce nombre de millisecondes, ce qui a été dit est déjà transcrit, " +
            "pour répondre plus vite. 0 : désactivé. Défaut : 150.",
        ["TURN_CONTINUES_PAUSE_MS"] = "Pause attendue (ms) quand ta phrase finit sur un mot qui annonce une suite (« et », « parce que », « euh »…), " +
            "pour ne pas couper ta question en deux. Défaut : 1500.",
        ["VAD_PAUSE_RAPIDE_MS"] = "Réactivité « Rapide » : pause (ms) qui envoie ta question quand ta voix est retombée comme en fin de phrase. Défaut : 500.",
        ["VAD_PAUSE_NORMAL_MS"] = "Réactivité « Rapide » : pause (ms) quand la fin de ta phrase est ambiguë. Défaut : 700.",
        ["VAD_PAUSE_EQUILIBRE_MS"] = "Réactivité « Équilibré » : pause (ms) qui envoie ta question en fin de phrase. Défaut : 900.",

        // Réponse
        ["RELAY_MAX_WORDS"] = "Quand une recherche web est proposée, l'introduction de Gemma s'arrête à la première fin de phrase après ce nombre de mots. Défaut : 25.",
        ["RELAY_FAST_MS"] = "Réactivité « Équilibré » : si le modèle avancé commence à répondre en moins de ce nombre de ms, " +
            "il attend la première phrase de Gemma pour mieux enchaîner. 0 : toujours en parallèle. Défaut : 1500.",
        ["CONVERSATION_MAX_CHARS"] = "Mode Conversation : nombre maximal de caractères des échanges précédents envoyés avec chaque question " +
            "(les plus récents d'abord). 0 : aucun. Défaut : 8000.",

        // Recherche et pages web
        ["WEB_SEARCH_TOOL"] = "Nom de l'outil de recherche configuré dans LiteLLM (search_tools). Vide : la recherche web est désactivée.",
        ["WEB_SEARCH_MAX_RESULTS"] = "Nombre de résultats demandés par recherche. Défaut : 5.",
        ["WEB_SEARCH_MAX_CALLS"] = "Gardé pour les anciens .env : l'assistant ne lance que la recherche que tu as acceptée, ce réglage n'a donc pas d'effet. Défaut : 2.",
        ["BROWSER_CHANNEL"] = "Navigateur utilisé en arrière-plan pour lire les pages : msedge (Edge) ou chrome, selon ce qui est installé. Défaut : msedge.",
        ["BROWSE_INITIAL_PAGES"] = "Nombre de pages de résultats (de sites différents) ouvertes après une recherche. Défaut : 2.",
        ["BROWSE_MAX_PAGES"] = "Nombre maximal de pages lues pour une réponse, liens suivis compris. 0 : aucune page lue. Défaut : 4.",
        ["BROWSE_PAGE_TIMEOUT_MS"] = "Temps maximal (ms) pour charger une page avant de passer à la suivante. Défaut : 8000.",
        ["BROWSE_TOTAL_TIMEOUT_MS"] = "Temps maximal (ms) pour toute la lecture des pages d'une réponse. Défaut : 20000.",
        ["BROWSE_MAX_CHARS"] = "Nombre maximal de caractères du texte d'une page donnés au modèle. Défaut : 6000.",
        ["BROWSE_SCREENSHOTS"] = "Coché : le modèle avancé reçoit aussi une capture des dernières pages lues (2 au plus). Défaut : coché.",

        // Reconnaissance
        ["SPEAKER_MODEL"] = "Fichier du modèle de reconnaissance des voix (.onnx). Un chemin relatif part du dossier de l'application. " +
            @"Défaut : models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx.",
        ["SPEAKER_PROFILES_PATH"] = "Fichier où les voix enregistrées sont gardées. Vide : speakers.json à côté des préférences.",
        ["SPEAKER_THRESHOLD"] = "Ressemblance minimale (de 0 à 1) pour reconnaître une voix : plus haut, moins d'erreurs mais plus de voix inconnues. Défaut : 0.5.",
        ["SPEAKER_MIN_AUDIO_MS"] = "Durée de parole minimale (ms) pour essayer de reconnaître qui parle. Défaut : 1000.",
        ["COMMAND_MODEL"] = "Dossier du modèle Vosk français des commandes vocales (il doit contenir am\\). Un chemin relatif part du dossier de .env. " +
            @"Défaut : models\commands\vosk-model-small-fr-0.22.",

        // Contrôle IA
        ["CONTROL_MCP_ENABLED"] = "Coché : une IA (un agent) peut piloter l'application sur cet ordinateur (MCP sur 127.0.0.1). Un jeton est alors obligatoire.",
        ["CONTROL_MCP_PORT"] = "Port local du point de contrôle (de 1 à 65535). Défaut : 8765.",
        ["CONTROL_MCP_TOKEN"] = "Jeton que l'IA doit envoyer avec chaque demande. Obligatoire quand le point de contrôle est activé ; garde-le secret.",

        // Mises à jour
        ["GITHUB_UPDATE_REPO"] = "Dépôt GitHub (owner/nom) dont les versions publiées (GitHub Releases) sont proposées comme mises à jour. Défaut : GuillemefrancAdmin/personalassistant_voicechat.",
        ["GITHUB_UPDATE_TOKEN"] = "Jeton GitHub « fine-grained » limité à ce dépôt, Contents en lecture seule, pour lire les versions publiées. Vide : aucune vérification des mises à jour. Garde-le secret.",
        ["UPDATE_CHECK_HOURS"] = "Intervalle (heures) entre deux vérifications des mises à jour ; la première a lieu 1 minute après le démarrage. 0 : seulement « Vérifier maintenant ». Défaut : 6.",

        // Prompts et phrases
        ["OPENER_PROMPT"] = "Consigne donnée à Gemma pour la première phrase de la réponse, dite tout de suite pendant que le modèle avancé prépare la suite.",
        ["CONTINUE_PROMPT"] = "Consigne donnée au modèle avancé pour continuer la réponse après la première phrase de Gemma, sans la répéter.",
        ["CONTINUE_SPECULATIVE_PROMPT"] = "Comme la consigne de suite, mais quand le modèle avancé commence avant que la première phrase soit écrite (Réactivité Rapide ou Équilibré).",
        ["ANSWER_TEXT_PROMPT"] = "Consigne pour répondre à la question transcrite quand le relais est désactivé.",
        ["ANSWER_PROMPT"] = "Consigne pour répondre directement à l'audio (quand « Répondre à partir du texte transcrit » est décoché).",
        ["TRANSCRIBE_PROMPT"] = "Consigne donnée à Gemma pour transcrire l'audio mot à mot, quand Whisper n'est pas utilisé.",
        ["EXPRESSIVE_PROMPT"] = "Consigne ajoutée avec « Expressions » : comment placer les balises de rire, soupir, surprise que Voice Studio transforme en sons.",
        ["EMOTION_PROMPT"] = "Consigne ajoutée avec « Émotion de la voix » : le modèle choisit le ton de la conversation par un marqueur au tout début de sa réponse ({ton} est le ton actuel). Le marqueur n'est jamais affiché ni dit.",
        ["OPENER_SEARCH_PROMPT"] = "Consigne de l'introduction quand une recherche web est proposée : dire qu'il faut chercher et demander « oui ou non ».",
        ["SEARCH_DECIDE_PROMPT"] = "Consigne pour décider si la question demande une recherche web (actualité, météo, prix…) et avec quels mots.",
        ["ASSISTANT_NAME"] = "Le prénom de l'assistant, qu'il dit dans sa phrase d'accueil au démarrage (« Bonsoir, je suis Georges. J'attends tes questions. »). Vide : Georges. Défaut : Georges.",
        ["STARTUP_GREETING_TEXT"] = "Ce que l'assistant dit au démarrage (option « Saluer au démarrage »). Plusieurs phrases séparées par « | » : il en choisit une, jamais la même deux fois de suite. {bonjour} devient « Bonjour » ou « Bonsoir » (après 18 h), {nom} le prénom de l'assistant (ASSISTANT_NAME). Vide : les phrases d'origine.",
        ["WELCOME_TEXT"] = "Ce que l'assistant dit quand il reconnaît ta voix, juste avant sa réponse (une fois, jusqu'à ce qu'une autre personne parle ou au prochain démarrage). Plusieurs phrases séparées par « | » : jamais la même deux fois de suite. {prenom} devient ton prénom, {bonjour} « Bonjour » ou « Bonsoir », {nom} le prénom de l'assistant. Vide : les phrases d'origine (« Content de te revoir, {prenom} ! »…).",
        ["NUDGE_STARTUP_SECONDS"] = "Si personne n'a parlé depuis le démarrage, l'assistant t'invite à parler après ce nombre de secondes, puis à ce même intervalle. Au moins 5. Défaut : 60.",
        ["NUDGE_STARTUP_COUNT"] = "Combien de fois l'assistant te relance après le démarrage tant que personne n'a parlé, avant d'attendre. 0 : jamais. Défaut : 3.",
        ["NUDGE_SILENCE_MINUTES"] = "Après ce nombre de minutes sans que personne ne parle ni que l'assistant réponde, il essaie de relancer la conversation, puis encore après le même délai. Au moins 1. Défaut : 10.",
        ["NUDGE_SILENCE_COUNT"] = "Combien de relances à la suite après un silence, avant d'attendre que tu parles. 0 : jamais. Défaut : 2.",
        ["NUDGE_PROMPT"] = "Consigne donnée au modèle rapide pour écrire une relance à partir de ce que l'assistant sait de toi (une question sur un projet, une personne, un goût). {nom} devient son prénom. Le modèle répond NONE quand il n'a rien à demander : une invitation générale est alors dite. Vide : la consigne d'origine.",
        ["NUDGE_FALLBACK_TEXT"] = "Les invitations générales dites quand la mémoire n'a rien à demander (« Je suis là si tu as envie de discuter. »). Plusieurs phrases séparées par « | » : jamais la même deux fois de suite. Vide : celles d'origine. Avec « Tutoyer » décoché et les phrases d'origine, la version avec « vous » est dite.",
        ["REGISTRATION_REPLY_PROMPT"] = "Consigne pour comprendre ta réponse pendant la création d'un profil par la voix : oui, non, « ne plus demander », annuler, ou autre chose.",
        ["REGISTRATION_NAME_PROMPT"] = "Consigne pour trouver ton prénom dans ce que tu dis quand l'assistant te le demande (les cas simples comme « je m'appelle Marie » sont compris sans modèle).",
        ["SEARCH_REPLY_PROMPT"] = "Consigne pour comprendre ta réponse à une recherche proposée : oui, non, ou une autre question.",
        ["WEB_SEARCH_PROMPT"] = "Consigne pour répondre à partir des résultats de recherche et des pages lues.",
        ["SPEAKER_GREET_PROMPT"] = "Consigne pour saluer par son prénom la personne reconnue, en début de conversation ou quand elle change.",
        ["ASSISTANT_CHARACTER_PROMPT"] = "Le caractère de l'assistant, ajouté à chaque réponse : sa personnalité, son ton, sa façon de parler (chaleureux, sérieux, drôle, bref…). Écris-le comme une consigne, en français ou en anglais ; {nom} devient son prénom. Vide : aucun caractère imposé.",
        ["ONBOARDING_ABOUT_QUESTIONS"] = "Les questions posées à une nouvelle personne dans la première étape de la prise de contact (après son profil vocal). Une par segment, séparées par « | », au format sujet=question (« travail=Que faites-vous dans la vie ? ») ; une question seule est son propre sujet. Chaque réponse est ajoutée à la fiche « À propos » de la personne et envoyée à la mémoire. Vide : les quatre questions d'origine (travail, lieu, loisirs, ce qui aiderait l'assistant).",
        ["ONBOARDING_CHARACTER_PROMPT"] = "Consigne donnée au modèle rapide pour écrire le caractère de l'assistant quand la personne le décrit avec ses mots pendant la prise de contact (« quelqu'un de patient qui explique simplement »). Il répond par une ou deux phrases courtes commençant par « Your character: ». Vide : la description de la personne est utilisée telle quelle.",
        ["ASSISTANT_SEX"] = "Le sexe de l'assistant : « homme » ou « femme ». Il dit « je suis ravi » ou « je suis ravie » en conséquence. Chaque personne peut choisir le sien (Assistant › Identité, ou à l'accueil d'un nouveau profil) : cette valeur est celle des invités et de ceux qui n'ont rien choisi, tant que l'invité n'a pas choisi la sienne. Défaut : homme.",
        ["ASSISTANT_SEX_PROMPT"] = "Consigne ajoutée à chaque réponse pour que le modèle accorde ce qu'il dit de lui-même au masculin ou au féminin. {genre} devient « un homme » ou « une femme », {accord} « masculin » ou « féminin ». Vide : aucune consigne.",
        ["SPEAKER_SEX_PROMPT"] = "Consigne ajoutée aux réponses quand le sexe de la personne qui parle est connu, pour que ce qui la concerne s'accorde (« tu dois être impatiente »). {name} est son prénom, {genre} « un homme » ou « une femme », {accord} « masculin » ou « féminin ». Vide : aucune consigne.",
        ["SPEAKER_ABOUT_PROMPT"] = "Consigne qui donne au modèle la fiche « À propos » de la personne qui parle, ce qu'elle a dit d'elle-même. {name} est son prénom, {about} le texte de sa fiche. Vide : la fiche n'est pas donnée.",
        ["SPEAKER_SINCE_PROMPT"] = "Consigne qui dit au modèle depuis quand l'assistant est au service de la personne qui parle, le jour où sa voix a été enregistrée. {name} est son prénom, {date} la date en français, {duree} la durée (« environ 2 mois »). Vide : rien n'est dit.",
        ["ASSISTANT_TUTOIEMENT"] = "Coché : l'assistant te tutoie (« tu »), comme dans ses phrases d'accueil. Décoché : il te vouvoie (« vous »). Défaut : coché.",
        ["ASSISTANT_IDENTITY_PROMPT"] = "Consigne ajoutée à chaque réponse pour que le modèle sache comment il s'appelle (« Quel est ton nom ? » → « Je m'appelle Georges »). {nom} devient le prénom de l'assistant (ASSISTANT_NAME). Vide : aucune consigne.",
        ["ABOUT_USER_PROMPT"] = "Consigne ajoutée aux réponses quand la question parle de toi (« Qu'est-ce que tu sais de moi ? », « Comment s'appelle ma fille ? ») : répondre à partir des souvenirs donnés par le proxy, dire qu'il ne le sait pas encore s'il n'en a aucun, et ne rien inventer. Vide : aucune consigne.",
        ["SPEAKER_CONTEXT_PROMPT"] = "Consigne qui dit au modèle qui parle (la personne reconnue), sans la saluer.",
        ["SEARCH_ACCEPTED_TEXT"] = "Phrase dite quand tu acceptes la recherche proposée. Défaut : « D'accord, je lance la recherche. »",
        ["SEARCH_DECLINED_TEXT"] = "Phrase dite quand tu refuses la recherche proposée. Défaut : « D'accord. »",
        ["SEARCH_AUTO_TEXT"] = "Phrase dite avant une recherche lancée sans demander (« Recherche automatique »). Défaut : « Je regarde sur le web. »",
        ["NOTEBOOK_SERVER"] = "Nom du serveur MCP NotebookLM dans le proxy LiteLLM (server_id de /mcp-rest/tools/call). Défaut : notebooklm.",
        ["NOTEBOOK_LIST_TOOL"] = "Outil du proxy qui donne la liste des carnets NotebookLM. Vide : les réponses à partir des carnets sont désactivées. Défaut : notebook_list.",
        ["NOTEBOOK_ASK_TOOL"] = "Outil du proxy qui pose une question à un carnet NotebookLM. Vide : les réponses à partir des carnets sont désactivées. Défaut : notebook_ask.",
        ["NOTEBOOK_TIMEOUT_MS"] = "Temps maximal (ms) d'attente de la réponse d'un carnet ; au-delà, une phrase courte le dit. Défaut : 90000.",
        ["NOTEBOOK_LIST_CACHE_S"] = "Durée (secondes) pendant laquelle la liste des carnets est gardée avant d'être relue au proxy. Défaut : 300.",
        ["NOTEBOOK_WAIT_AFTER_MS"] = "Attente (ms) avant la première phrase d'attente pendant qu'un carnet répond. Défaut : 15000.",
        ["NOTEBOOK_WAIT_REPEAT_MS"] = "Intervalle (ms) entre deux phrases d'attente pendant qu'un carnet répond. 0 : dite une seule fois. Défaut : 30000.",
        ["NOTEBOOK_DECIDE_PROMPT"] = "Consigne donnée à Gemma pour décider si la question porte sur un des carnets NotebookLM ({date} : la date, {notebooks} : les carnets numérotés).",
        ["NOTEBOOK_ANSWER_PROMPT"] = "Consigne donnée au modèle avancé pour dire à voix haute la réponse d'un carnet ({notebook} : son titre), sans renvois ni markdown.",
        ["NOTEBOOK_START_TEXT"] = "Phrase dite tout de suite quand un carnet est interrogé ({notebook} : son titre). Défaut : « Je regarde dans le carnet « {notebook} ». »",
        ["NOTEBOOK_WAIT_TEXT"] = "Phrase dite pendant l'attente d'un carnet, après NOTEBOOK_WAIT_AFTER_MS puis toutes les NOTEBOOK_WAIT_REPEAT_MS. Vide : rien n'est dit.",
        ["NOTEBOOK_WHICH_TEXT"] = "Phrase dite quand la question porte sur les carnets sans qu'aucun ne corresponde ({notebooks} : les titres). La question est gardée 5 minutes.",
        ["NOTEBOOK_NOT_FOUND_TEXT"] = "Phrase dite quand le carnet nommé n'existe pas ({notebooks} : les titres). La question est gardée 5 minutes.",
        ["NOTEBOOK_TIMEOUT_TEXT"] = "Phrase dite quand le carnet n'a pas répondu dans NOTEBOOK_TIMEOUT_MS.",
        ["NOTEBOOK_FAILED_TEXT"] = "Phrase dite quand la consultation d'un carnet échoue (proxy injoignable, erreur).",
        ["BROWSE_WAIT_TEXT"] = "Phrase dite une fois quand la lecture des pages dure plus de 3 secondes. Vide : rien n'est dit. Défaut : « Je consulte la page… »",
        ["BROWSE_OPEN_TEXT"] = "Phrase dite quand tu demandes un site précis, avant de l'ouvrir. Défaut : « Je vais voir sur ce site. »",
    };

    public static string For(string key) => Texts.GetValueOrDefault(key, "");
}
