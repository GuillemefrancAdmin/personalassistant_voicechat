using System.Globalization;
using PersonalAssistant.VoiceChat.Core.Llm;
using PersonalAssistant.VoiceChat.Core.Speakers;
using PersonalAssistant.VoiceChat.Core.Tts;

namespace PersonalAssistant.VoiceChat.Core.Presentation;

/// <summary>One stat chip: label, formatted value and its French definition (tooltip).</summary>
public sealed record StatChip(string Label, string Value, string Help);

/// <summary>A labelled group of chips (Entrée, STT, LLM, Relais, Tokens, TTS, Latence).</summary>
public sealed record StatGroup(string Name, IReadOnlyList<StatChip> Chips);

/// <summary>Everything known about one message's timings.</summary>
public sealed record MessageStats(
    AnswerStats? Server = null,
    double? ClientFirstTokenMs = null,
    double? ClientTotalMs = null,
    double? StopToRequestMs = null,
    TtsStats? Tts = null);

/// <summary>Builds the per-message stat chips (port of the web UI's StatsBar).</summary>
public static class StatsPresenter
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>"350 ms" below one second, "1.40 s" from one second; null when unknown.</summary>
    public static string? FormatMs(double? ms)
    {
        if (ms is not { } v || double.IsNaN(v) || double.IsInfinity(v)) return null;
        return v >= 1000
            ? (v / 1000).ToString("0.00", Inv) + " s"
            : Math.Round(v, MidpointRounding.AwayFromZero).ToString("0", Inv) + " ms";
    }

    /// <summary>"0,72": the similarity with a French decimal comma.</summary>
    public static string FormatScore(double score) => score.ToString("0.00", Inv).Replace('.', ',');

    private static (string Label, string? Value, string Help)?[] SpeakerChips(SpeakerResult r)
    {
        var who = r switch
        {
            { Known: true } => r.Name,
            { Skipped: "short" } => "trop court",
            { Error: "timeout" } => "délai dépassé",
            { Error: { } e } => $"indisponible — {e}",
            { Score: not null } => "inconnue",
            _ => null,
        };
        var ran = r.Skipped is null && r.Error is null;
        return
        [
            ("Qui parle", who, "Personne reconnue à sa voix, ou « inconnue » : réponse sans prénom"),
            ("Score", r.Score is { } sc ? FormatScore(sc) : null,
                "Ressemblance (0 à 1) avec la voix enregistrée la plus proche ; reconnue à partir du seuil"),
            ("Temps", ran || r.Error == "timeout" ? FormatMs(r.Ms) : null,
                "Temps de la reconnaissance de la voix (en parallèle de la transcription)"),
        ];
    }

    public static IReadOnlyList<StatGroup> Build(MessageStats stats, string? voiceName = null)
    {
        var s = stats.Server;
        var tts = stats.Tts;
        var isAnswer = s?.Mode == PipelineMode.Answer;
        var sttMs = isAnswer ? s?.QuestionMs : s?.GenerateMs;
        var groups = new List<(string, (string Label, string? Value, string Help)?[])>();

        if (s is not null)
        {
            groups.Add(("Entrée",
            [
                ("Audio", FormatMs(s.AudioMs), "Durée de l'enregistrement"),
                ("Conversion", FormatMs(s.ConvertMs), "Rééchantillonnage : micro → WAV 16 kHz mono"),
            ]));
            groups.Add(("STT",
            [
                ("Moteur", s.Transcriber switch { Transcribers.Whisper => "Whisper", Transcribers.Gemma => "Gemma", _ => null },
                    "Qui a transcrit l'enregistrement (option « Transcription »)"),
                ("Décodage", FormatMs(sttMs), isAnswer
                    ? "Transcription de la question (avant la réponse, ou en parallèle)"
                    : "Transcription complète : envoi à LiteLLM → dernier token"),
                isAnswer || s.Transcriber == Transcribers.Whisper ? null : ("1er token", FormatMs(s.FirstTokenMs), "Envoi à LiteLLM → premier mot transcrit"),
                ("Temps réel", sttMs is > 0 && s.AudioMs > 0 ? (s.AudioMs / sttMs.Value).ToString("0.0", Inv) + "×" : null,
                    "Durée de l'audio / temps de décodage (plus c'est haut, plus c'est rapide)"),
            ]));
            if (isAnswer && s.Speaker is { } speaker)
                groups.Add(("Voix", SpeakerChips(speaker)));
            if (isAnswer)
            {
                groups.Add(("LLM",
                [
                    ("1er token", FormatMs(s.FirstTokenMs), "Envoi à LiteLLM → premier token de la réponse"),
                    ("Génération", FormatMs(s.GenerateMs), "Envoi à LiteLLM → dernier token de Gemma (le début seulement, en mode relais)"),
                    ("Émotion", s.Emotion is { } emotion ? ConversationEmotion.Label(emotion) : null,
                        "Le ton que le modèle a choisi pour la conversation (« Émotion de la voix ») : la voix, sa vitesse et les mots le suivent"),
                ]));
                if (s.Relay)
                {
                    groups.Add(("Relais",
                    [
                        ("Suite", s.Continued == true ? "oui" : s.OpenerChars is > 0 ? "rien à ajouter" : "réponse courte",
                            "Le modèle avancé a-t-il écrit la suite ? « réponse courte » : Gemma a tout dit avant la coupure"),
                        ("Intro remplacée", s.OpenerReplaced,
                            "L'introduction de Gemma enfreignait ses règles (une question, « je vois »…) : une intro neutre a été dite à la place"),
                        ("1er token", FormatMs(s.ContinueFirstTokenMs), "Demande au modèle avancé → premier mot de la suite"),
                        ("Durée", FormatMs(s.ContinueMs), "Demande au modèle avancé → fin de la suite"),
                        ("Recherche web", !s.WebSearch ? "désactivée"
                            : s.SearchQueries is { Count: > 0 } q
                                ? $"{q.Count} ({string.Join(" + ", s.SearchResults ?? [])} résultats)"
                                : s.BrowseSite is not null ? "site demandé"
                                : "non utilisée",
                            "Recherches web faites par le modèle avancé (résultats gardés par recherche)"),
                        ("Recherche automatique", s.SearchAuto == true ? "oui, lancée sans demander" : null, "« Recherche automatique » : la recherche a été lancée sans ta confirmation"),
                        ("Recherche proposée", s.SearchPending, "Gemma a jugé qu'il fallait chercher et demande ta confirmation"),
                        ("Ta réponse", s.ConfirmReply switch
                        {
                            "oui" => "oui, recherche lancée",
                            "non" => "non, arrêt",
                            "autre" => "autre question",
                            _ => null,
                        }, "Comment ta réponse à la demande de recherche a été comprise"),
                        ("Temps décision", FormatMs(s.SearchDecisionMs), "Gemma décide s'il faut chercher (ou comprend ta réponse)"),
                        ("Temps recherche", s.SearchQueries is { Count: > 0 } ? FormatMs(s.SearchMs) : null,
                            "Temps total passé à chercher sur le web"),
                        ("Erreur recherche", s.WebSearchError, "Dernière erreur de recherche ; la réponse continue sans les résultats"),
                        ("Pages lues", s.BrowsePages is int n ? (s.BrowseChoices is > 0 ? $"{n} ({s.BrowseChoices} choix de lien)" : $"{n}") : null,
                            "Pages web ouvertes et lues pour la réponse (« Lire les pages web »), et liens que le modèle a choisi de suivre"),
                        ("Navigation", s.BrowsePages is not null ? FormatMs(s.BrowseMs) : null, "Temps passé à ouvrir et lire les pages"),
                        ("Erreur navigation", s.BrowseError, "Le navigateur n'a pas pu servir ; la réponse est faite à partir des résultats"),
                    ]));
                }
            }
            groups.Add(("Tokens",
            [
                ("Entrée → sortie", s.PromptTokens is { } p ? $"{p} → {s.CompletionTokens?.ToString(Inv) ?? "?"}" : null,
                    "Tokens du prompt (audio + texte) → tokens générés"),
                ("Vitesse", s.TokensPerS is { } tps ? tps.ToString("0.0", Inv) + " tok/s" : null, "Vitesse de décodage après le premier token"),
                ("Traitement", FormatMs(s.ServerMs), "Temps total de traitement de la requête (conversion + modèles)"),
                ("Total", FormatMs(stats.ClientTotalMs), "Temps total vu par l'application, jusqu'au dernier mot"),
            ]));
        }

        if (tts is { Count: > 0 })
        {
            var synthTotal = tts.SynthMs.Sum();
            groups.Add(("TTS",
            [
                ("Voix", voiceName ?? tts.Voice, "Voix Voice Studio utilisée"),
                ("Phrases", tts.Count.ToString(Inv), "Nombre de morceaux synthétisés"),
                ("Synthèse", FormatMs(tts.SynthMs.Count > 0 ? synthTotal / tts.SynthMs.Count : null), "Temps moyen de synthèse par morceau"),
                ("1re phrase", FormatMs(tts.SynthMs.Count > 0 ? tts.SynthMs[0] : null), "Temps de synthèse du premier morceau"),
                ("Audio généré", FormatMs(tts.AudioMs), "Durée totale de l'audio synthétisé"),
                ("RTF", tts.AudioMs > 0 ? (synthTotal / tts.AudioMs).ToString("0.00", Inv) : null,
                    "Temps de synthèse / durée de l'audio (sous 1 = plus rapide que le temps réel)"),
                ("Attentes", tts.StallMs > 0 ? FormatMs(tts.StallMs) : null, "Silences entre deux morceaux en attendant la synthèse"),
            ]));
        }

        if (tts?.FirstAudioMs is not null || stats.ClientFirstTokenMs is not null)
        {
            var firstText = stats.ClientFirstTokenMs is { } cf && stats.StopToRequestMs is { } str ? str + cf : stats.ClientFirstTokenMs;
            groups.Add(("Latence",
            [
                ("Voix → voix", FormatMs(tts?.FirstAudioMs), "Fin de la parole → premier son de la réponse"),
                ("1er texte", FormatMs(firstText), "Fin de la parole → premier mot affiché"),
            ]));
        }

        return groups
            .Select(g => new StatGroup(g.Item1, g.Item2
                .Where(c => c is { Value: not null })
                .Select(c => new StatChip(c!.Value.Label, c.Value.Value!, c.Value.Help))
                .ToList()))
            .Where(g => g.Chips.Count > 0)
            .ToList();
    }
}
