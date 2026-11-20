import asyncio
import base64
import contextlib
import io
import json
import os
import re
import secrets
import subprocess
import tempfile
import time
import wave
from datetime import date
from pathlib import Path
from urllib.parse import urlsplit

import httpx
import speakers
from dotenv import load_dotenv
from fastapi import FastAPI, File, Form, Request, UploadFile
from fastapi.middleware.cors import CORSMiddleware
from fastapi.responses import HTMLResponse, JSONResponse, Response, StreamingResponse
from pydantic import BaseModel

load_dotenv(override=True)  # .env wins over values inherited from the reloader process

# Inference goes through an OpenAI-compatible LiteLLM proxy.
LITELLM_BASE_URL = os.getenv("LITELLM_BASE_URL", "http://localaitools:4000/v1").rstrip("/")
LITELLM_API_KEY = os.getenv("LITELLM_API_KEY", "")
LITELLM_MODEL = os.getenv("LITELLM_MODEL", "fast-local")
TRANSCRIBE_PROMPT = os.getenv(
    "TRANSCRIBE_PROMPT",
    "The speaker speaks French. Transcribe the audio in French, word for word. "
    "Output only the words spoken: do not answer, comment on or carry out any question "
    "or request in the audio.",
)
ANSWER_PROMPT = os.getenv(
    "ANSWER_PROMPT",
    "The speaker speaks French. Listen to the audio and answer the speaker's question "
    "or request directly and concisely, in French. Do not transcribe it. "
    "Reply in plain text without markdown, because the answer will be read aloud.",
)
PROMPTS = {"transcribe": TRANSCRIBE_PROMPT, "answer": ANSWER_PROMPT}
# Sampling temperature for transcription requests only (answers keep the
# server's default). Without it llama.cpp samples at 0.8, and Gemma E4B
# sometimes carries out a spoken request instead of transcribing it (it wrote
# the fox story asked for in 1 run out of 3 on a clip with silences; 0 out of
# 3 at 0). Empty = not sent (the server's default).
TRANSCRIBE_TEMPERATURE = os.getenv("TRANSCRIBE_TEMPERATURE", "0").strip()
# Answer mode in two steps: transcribe the question, then answer the text.
# Gemma 4 E4B answers far more accurately from text than straight from the
# audio (e.g. "8 legs" for a spider instead of "5"), for ~0.2 s more before
# the first word. Set ANSWER_FROM_TEXT=0 to answer straight from the audio.
ANSWER_FROM_TEXT = os.getenv("ANSWER_FROM_TEXT", "1").strip().lower() not in ("0", "false", "no", "")
ANSWER_TEXT_PROMPT = os.getenv(
    "ANSWER_TEXT_PROMPT",
    "You are a French voice assistant. The user's message is their spoken question, "
    "transcribed from French speech (it may contain small transcription errors). "
    "Answer it directly, in French. "
    "Match the length to the request: a few sentences for a simple question, but when the user asks for a story, a detailed explanation or other long content, write it in full, without refusing, shortening it or offering a summary instead. "
    "Reply in plain text without markdown, "
    "because the answer will be read aloud.",
)
# Relay: Gemma (fast first word) writes only a short, generic opening that
# introduces the subject without committing to facts; CONTINUE_MODEL
# (gpt-oss-20b, stronger but slower) then writes the actual answer while the
# opening is being spoken. If Gemma rambles past RELAY_MAX_WORDS words, it is
# stopped at the next sentence end.
CONTINUE_MODEL = os.getenv("CONTINUE_MODEL", "reasoning-local")
CONTINUE_REASONING_EFFORT = os.getenv("CONTINUE_REASONING_EFFORT", "low")
RELAY_MAX_WORDS = int(os.getenv("RELAY_MAX_WORDS", "25"))
# Conversation option (Répondre mode): most characters of earlier turns sent
# with an answer, latest whole turns first (about 2,500 tokens); 0 sends none.
try:
    CONVERSATION_MAX_CHARS = int(os.getenv("CONVERSATION_MAX_CHARS", "8000"))
except ValueError:
    raise ValueError("CONVERSATION_MAX_CHARS must be an integer of 0 or more") from None
if CONVERSATION_MAX_CHARS < 0:
    raise ValueError("CONVERSATION_MAX_CHARS must be an integer of 0 or more")
# Speaker recognition ("Reconnaître les voix", Répondre mode; openspec change
# add-speaker-recognition): a local sherpa-onnx speaker model compares each recording with the
# enrolled voices while Gemma transcribes, and the recognised first name goes into the answer
# prompts. A relative path starts at the repo root. Profiles are kept in SPEAKER_PROFILES_PATH
# (default: speakers.json in the repo root), in the same file format as the .NET app.
SPEAKER_MODEL = os.getenv("SPEAKER_MODEL", "").strip() or r"models\speaker\wespeaker_en_voxceleb_resnet34_LM.onnx"
SPEAKER_PROFILES_PATH = os.getenv("SPEAKER_PROFILES_PATH", "").strip()
try:
    SPEAKER_THRESHOLD = float(os.getenv("SPEAKER_THRESHOLD", "0.5"))
except ValueError:
    raise ValueError("SPEAKER_THRESHOLD must be a number from 0 to 1") from None
if not 0 <= SPEAKER_THRESHOLD <= 1:
    raise ValueError("SPEAKER_THRESHOLD must be a number from 0 to 1")
try:
    SPEAKER_MIN_AUDIO_MS = int(os.getenv("SPEAKER_MIN_AUDIO_MS", "1000"))
except ValueError:
    raise ValueError("SPEAKER_MIN_AUDIO_MS must be an integer of 0 or more") from None
if SPEAKER_MIN_AUDIO_MS < 0:
    raise ValueError("SPEAKER_MIN_AUDIO_MS must be an integer of 0 or more")
# {name} is the speaker's first name. GREET asks to say it once, near the start of the reply;
# CONTEXT gives it without asking to say it.
SPEAKER_GREET_PROMPT = os.getenv(
    "SPEAKER_GREET_PROMPT",
    "The person speaking is named {name}. Address them by their first name once, naturally, near the "
    "start of your reply (for example \"Bonne question, {name} !\"), and not again.",
)
SPEAKER_CONTEXT_PROMPT = os.getenv(
    "SPEAKER_CONTEXT_PROMPT",
    "The person speaking is named {name}. Don't use their name unless the question is about it or calls for it.",
)
SPEAKER_GRACE_S = 0.05  # how long an answer waits for the identification once the question is transcribed


def _repo_path(value: str) -> Path:
    p = Path(value)
    return p if p.is_absolute() else Path(__file__).parent / p


def load_speaker_components():
    """(embedder, profile store, reason it is unavailable): the model and the profile file, loaded once.
    Never raises: a failure is the reason recognition is unavailable, and answers go on without a name."""
    model = _repo_path(SPEAKER_MODEL)
    embedder = None
    try:
        embedder = speakers.SpeakerEmbedder(model)
        embedder.load()
        path = _repo_path(SPEAKER_PROFILES_PATH or "speakers.json")
        return embedder, speakers.ProfileStore(path, embedder.model_name, embedder.dim), None
    except Exception as e:  # noqa: BLE001
        if embedder is not None:
            embedder.close()
        return None, None, f"modèle introuvable ({model})" if isinstance(e, FileNotFoundError) else str(e)


SPEAKERS = speakers.SpeakerIdentifier(load_speaker_components, SPEAKER_THRESHOLD, SPEAKER_MIN_AUDIO_MS)
OPENER_PROMPT = os.getenv(
    "OPENER_PROMPT",
    "You are a French voice assistant. The user's message is their spoken question, "
    "transcribed from French speech. Do NOT answer it: another assistant will give the "
    "actual answer right after you. Write only a short, natural spoken opening in French, "
    "one or two short sentences (at most 20 words in all), that reacts to the question and introduces "
    "its subject in general terms, without any fact, number, name, list or conclusion. "
    "Vary how you start (not always 'Ah'). For example, for 'Comment volent les avions ?': "
    "'Les avions, voilà une question qu'on se pose tous un jour en regardant le ciel. "
    "Et la réponse tient en quelques idées simples.' "
    "Plain text without markdown, because it will be read aloud.",
)
# Opener used instead of OPENER_PROMPT when Gemma decided the question needs a
# web search: it says the information is not at hand and asks the user to
# confirm the search. The answer stops there; the user's next spoken reply
# confirms or declines (see SEARCH_REPLY_PROMPT).
OPENER_SEARCH_PROMPT = os.getenv(
    "OPENER_SEARCH_PROMPT",
    "You are a French voice assistant. The user's message is their spoken question, "
    "transcribed from French speech. You cannot answer it: it needs current information that "
    "you don't have at hand. Do NOT answer or guess. Write only two short spoken sentences in "
    "French (at most 25 words in all): first say naturally that you don't have this current "
    "information at hand, then ask whether they want you to search the web for it. End with "
    "the question. No fact, number or name. Vary the wording. For example, for 'Quelle "
    "température fait-il à Saguenay aujourd'hui ?': 'Je n'ai pas la météo d'aujourd'hui sous "
    "la main. Voulez-vous que je fasse une recherche sur le web ?' Plain text without "
    "markdown, because it will be read aloud.",
)
CONTINUE_PROMPT = os.getenv(
    "CONTINUE_PROMPT",
    "The beginning of your answer, a short generic introduction written by a smaller "
    "model, has already been spoken aloud; it does not answer the question yet. Now give "
    "the actual answer, writing only what comes next, in the same voice and register: do "
    "not repeat, rephrase or greet again, and make the first sentence follow on naturally "
    "from the introduction (no pronoun without a clear antecedent). If the introduction "
    "says something wrong, correct it naturally (for example 'En fait, …'). "
    "Never repeat any sentence of the introduction. Use plain sentences, with no "
    "numbered or bulleted list. "
    "Match the length to the request: a few sentences for a simple question, but when the user asks for a story, a detailed explanation or other long content, write it in full, without refusing, shortening it or offering a summary instead.",
)
CONTINUE_END = "[FIN]"
# Added to the answer prompt when the UI asks for an expressive answer.
# Voice Studio's OmniVoice engine renders these inline tags as sounds (a
# laugh, a sigh, an interjection) instead of reading them; the UI hides them.
EXPRESSIVE_PROMPT = os.getenv(
    "EXPRESSIVE_PROMPT",
    "Write the way people speak in French, in short sentences, with punctuation that "
    "matches the emotion: '!' for joy, enthusiasm or surprise, '…' for hesitation, and "
    "calm, gentle sentences ending with '.' for sad or serious news (no '!' there). "
    "The answer is voiced by a speech engine that turns these "
    "inline tags into sounds: [laughter] (a laugh), [sigh] (a sigh), [surprise-oh] and "
    "[surprise-ah] (surprise), [question-ah] (a questioning 'ah?'), "
    "[dissatisfaction-hnn] (a doubtful 'hmm'). Insert a tag only where a person would "
    "really laugh, sigh or react, at most one or two per answer, and none when the tone "
    "is neutral. Examples: after a joke, '[laughter]'; before comforting words, "
    "'[sigh] Je suis vraiment désolé.'; before a surprising fact, '[surprise-oh] "
    "Eh oui !'. Never mention or explain the tags. You are the assistant: never repeat "
    "the speaker's own story as if it were yours.",
)

# ffmpeg converts the browser's webm to WAV. Set FFMPEG_BIN to its full path
# when ffmpeg is not on the PATH of the process running the server.
FFMPEG_BIN = os.getenv("FFMPEG_BIN") or "ffmpeg"

# Text-to-speech goes through Voice Studio's OpenAI-compatible /v1/audio/speech.
VOICE_STUDIO_URL = os.getenv("VOICE_STUDIO_URL", "http://localaitools:3900").rstrip("/")
VOICE_STUDIO_API_KEY = os.getenv("VOICE_STUDIO_API_KEY", "")
# Engine id: "omnivoice" handles French and cloned voices; "tts-1" means
# "whatever engine is active in Voice Studio" (KittenTTS speaks English only).
VOICE_STUDIO_MODEL = os.getenv("VOICE_STUDIO_MODEL", "omnivoice")
VOICE_STUDIO_VOICE = os.getenv("VOICE_STUDIO_VOICE", "default")
# Voices the user may pick (Voice Studio names or ids, comma-separated, in the
# order shown). /voices lists only these and /speak refuses any other voice.
# Empty = every Voice Studio voice.
VOICE_STUDIO_VOICES = [v.strip() for v in os.getenv("VOICE_STUDIO_VOICES", "").split(",") if v.strip()]
# Language of the spoken answers (ISO 639-1). Without it the engine guesses,
# and French text comes out with an English accent.
VOICE_STUDIO_LANGUAGE = os.getenv("VOICE_STUDIO_LANGUAGE", "fr")
# OmniVoice generation steps (32 is the model's "quality" preset).
VOICE_STUDIO_NUM_STEP = os.getenv("VOICE_STUDIO_NUM_STEP", "")  # empty = Voice Studio default (16)
# Same random seed for every chunk, so the sentences of an answer are sampled
# alike instead of each getting a fresh draw. Empty = random per request.
VOICE_STUDIO_SEED = os.getenv("VOICE_STUDIO_SEED", "42")
VOICE_STUDIO_PCM_RATE = 24000  # Voice Studio's raw PCM output: 24 kHz 16-bit mono
# Voice Studio runs one generation and queues one more; it answers 429 beyond
# that. /speak retries for up to this long before giving up.
VOICE_STUDIO_BUSY_WAIT_S = 20.0

# Web search in relay mode, with the user's spoken confirmation: Gemma decides
# right after the transcription whether the question needs current information
# (SEARCH_DECIDE_PROMPT, ~150 ms, no switch to CONTINUE_MODEL) and asks the
# user; on "oui" the search runs through LiteLLM's search endpoint
# (POST /v1/search/<WEB_SEARCH_TOOL>, provider configured only in LiteLLM)
# and CONTINUE_MODEL answers from the results. Empty WEB_SEARCH_TOOL = off.
WEB_SEARCH_TOOL = os.getenv("WEB_SEARCH_TOOL", "").strip()
WEB_SEARCH_MAX_RESULTS = int(os.getenv("WEB_SEARCH_MAX_RESULTS", "5"))
WEB_SEARCH_MAX_CALLS = int(os.getenv("WEB_SEARCH_MAX_CALLS", "2"))
WEB_SEARCH_TIMEOUT_S = 8.0
WEB_SEARCH_RESULTS_MAX_CHARS = 3000  # keeps LM Studio's prompt processing fast
WEB_SEARCH_PROMPT = os.getenv(
    "WEB_SEARCH_PROMPT",
    "You can call the web_search tool. Use it only when the answer depends on recent or "
    "changing information: news, prices, weather, schedules, results, events, or questions "
    "with 'aujourd'hui', 'en ce moment', 'dernier', 'cette année'. Do not search for timeless "
    "knowledge. Write a short query in the question's language. Answer from the results; if "
    "they don't answer the question, say so briefly. Never read URLs aloud; name a source "
    "only briefly when useful. "
    "When you need the web_search tool, call it immediately, before writing any text: never "
    "announce or promise a search in words, never say you will check or ask the user to wait, "
    "and never say you cannot access current information. After the results arrive, write the answer.",
)
# Appended to the question when web search is offered: next to the question,
# the 26B follows it far more reliably than in the system prompt alone
# (measured: 12/12 searches on current-info questions vs 8/12 without, and
# still 0/8 on timeless questions).
WEB_SEARCH_HINT = (
    "\n\n(Consigne : si la réponse dépend d'informations récentes ou du jour — météo, actualités, "
    "sports, prix, horaires — appelle d'abord l'outil web_search, sans rien écrire avant.)"
)
WEB_SEARCH_FUNCTION = {
    "type": "function",
    "function": {
        "name": "web_search",
        "description": (
            "Cherche sur le web des informations récentes ou changeantes "
            "(actualités, prix, météo, horaires, résultats, événements du jour)."
        ),
        "parameters": {
            "type": "object",
            "properties": {"query": {"type": "string", "description": "Requête de recherche courte"}},
            "required": ["query"],
        },
    },
}
# Gemma's search decision: "NON" or a search query. {date} is replaced by
# today's date, e.g. "18 novembre 2026" (measured: 48/48 right on 8 current-info
# and 8 timeless questions, 151 ms on average).
SEARCH_DECIDE_PROMPT = os.getenv(
    "SEARCH_DECIDE_PROMPT",
    "You decide whether a voice assistant needs a web search to answer the user's question. "
    "Today is {date}. The assistant only knows general, timeless knowledge and has no current information. "
    "A search is needed when a correct answer depends on recent or changing information: weather or "
    "forecasts, news, sports results or scores, prices, opening hours, schedules, who currently holds a "
    "position, today's or recent events. "
    "No search for timeless knowledge, explanations, science, history, definitions, recipes, stories, "
    "advice or conversation. "
    "Reply with only one line: NON if no search is needed, otherwise a short search query in French "
    "(add the place and the date when relevant). No other words.\n"
    "Examples:\n"
    "Quelle température fait-il à Saguenay aujourd'hui ? -> météo Saguenay {date}\n"
    "Pourquoi la mer est salée ? -> NON",
)
# Gemma classifies the user's reply to the confirmation question when the
# common words (SEARCH_YES_RE / SEARCH_NO_RE) don't settle it.
SEARCH_REPLY_PROMPT = os.getenv(
    "SEARCH_REPLY_PROMPT",
    "The assistant just asked the user: « Voulez-vous que je fasse une recherche sur le web ? ». "
    "The user's message is their spoken reply, transcribed from French speech. Reply with only one "
    "word: OUI if they accept the search (for example 'D'accord', 'Vas-y'), NON if they decline it, "
    "AUTRE if they ask something else instead.",
)
SEARCH_ACCEPTED_TEXT = os.getenv("SEARCH_ACCEPTED_TEXT", "D'accord, je lance la recherche.")
SEARCH_DECLINED_TEXT = os.getenv("SEARCH_DECLINED_TEXT", "D'accord.")
PENDING_SEARCH_TTL_S = 300  # a confirmation question older than this is forgotten
SEARCH_YES_RE = re.compile(
    r"^(oui|ouais|ouep|yes|ok|okay|d'accord|dac|vas-y|vas y|go|bien sûr|certainement|absolument|"
    r"volontiers|parfait|allez|allez-y|cherche|fais-le|fais la recherche)\b"
)
SEARCH_NO_RE = re.compile(r"^(non|nan|no|pas besoin|pas nécessaire|laisse|laissez|oublie|oubliez|c'est correct)\b")
FRENCH_WEEKDAYS = ("lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi", "dimanche")
FRENCH_MONTHS = (
    "janvier", "février", "mars", "avril", "mai", "juin",
    "juillet", "août", "septembre", "octobre", "novembre", "décembre",
)


def web_search_offered(relay: bool, requested: bool) -> bool:
    """Web search is offered only to a relay continuation, when configured and
    the request's option is on."""
    return relay and requested and bool(WEB_SEARCH_TOOL)


def french_date_sentence(day: date) -> str:
    """'Nous sommes le mardi 18 novembre 2026.' (1er for the first of the month)."""
    num = "1er" if day.day == 1 else str(day.day)
    return f"Nous sommes le {FRENCH_WEEKDAYS[day.weekday()]} {num} {FRENCH_MONTHS[day.month - 1]} {day.year}."


def format_search_results(query: str, results: list) -> tuple[str, int]:
    """Compact text for the model and the number of results kept.
    Skips results without a host (broken redirect links) and repeated titles,
    and keeps at most WEB_SEARCH_MAX_RESULTS (the searxng provider ignores
    max_results), within WEB_SEARCH_RESULTS_MAX_CHARS."""
    lines, seen = [], set()
    total = 0
    for r in results:
        if len(lines) >= WEB_SEARCH_MAX_RESULTS:
            break
        if not isinstance(r, dict):
            continue
        host = urlsplit(str(r.get("url") or "")).hostname or ""
        title = " ".join(str(r.get("title") or "").split())
        if not host or not title or title.lower() in seen:
            continue
        seen.add(title.lower())
        snippet = " ".join(str(r.get("snippet") or "").split())
        dated = str(r.get("date") or r.get("last_updated") or "")[:10]
        line = f"- {title} — {snippet}" + (f" ({dated})" if dated else "") + f" [{host.removeprefix('www.')}]"
        if total + len(line) > WEB_SEARCH_RESULTS_MAX_CHARS and lines:
            break
        lines.append(line[:WEB_SEARCH_RESULTS_MAX_CHARS])
        total += len(line) + 1
    if not lines:
        return no_results_text(query), 0
    return f"Résultats de recherche pour « {query} » :\n" + "\n".join(lines), len(lines)


def no_results_text(query: str) -> str:
    return (
        f"La recherche web n'a rien trouvé pour « {query} ». Réponds avec ce que tu sais "
        "et dis brièvement que tu n'as pas trouvé d'information récente."
    )


def search_failed_text(reason: str) -> str:
    return (
        f"La recherche web n'a pas fonctionné ({reason}). Réponds avec ce que tu sais "
        "et dis brièvement que tu n'as pas pu vérifier en ligne."
    )


async def run_web_search(client: httpx.AsyncClient, query: str) -> tuple[str, int, str | None]:
    """Run one search through LiteLLM. Returns (text for the model, results
    kept, error or None). Never raises: a failure becomes text that tells the
    model to answer without the search."""
    url = f"{LITELLM_BASE_URL}/search/{WEB_SEARCH_TOOL}"
    try:
        r = await client.post(
            url,
            json={"query": query, "max_results": WEB_SEARCH_MAX_RESULTS},
            headers={"Authorization": f"Bearer {LITELLM_API_KEY}"},
            timeout=WEB_SEARCH_TIMEOUT_S,
        )
    except httpx.TimeoutException:
        return search_failed_text("délai dépassé"), 0, "timeout"
    except httpx.HTTPError as e:
        return search_failed_text("service injoignable"), 0, f"unreachable: {e}"
    if r.status_code != 200:
        return search_failed_text(f"erreur {r.status_code}"), 0, f"HTTP {r.status_code}: {r.text[:200]}"
    try:
        results = r.json().get("results") or []
    except ValueError:
        return search_failed_text("réponse illisible"), 0, "invalid JSON"
    text, kept = format_search_results(query, results)
    return text, kept, None if kept else "no results"


def accumulate_tool_calls(calls: dict, delta_tool_calls: list) -> None:
    """Merge streamed delta.tool_calls fragments into calls, keyed by index:
    {index: {"id", "name", "arguments"}}. The id and name come in the first
    fragment, the argument JSON in many small pieces."""
    for tc in delta_tool_calls or []:
        entry = calls.setdefault(tc.get("index", 0), {"id": "", "name": "", "arguments": ""})
        if tc.get("id"):
            entry["id"] = tc["id"]
        fn = tc.get("function") or {}
        entry["name"] += fn.get("name") or ""
        entry["arguments"] += fn.get("arguments") or ""


def tool_call_query(arguments: str, fallback: str) -> str:
    """The query of a web_search call. Malformed JSON: use the raw argument
    text, or the user's question when there is none."""
    try:
        parsed = json.loads(arguments)
        if isinstance(parsed, dict) and str(parsed.get("query") or "").strip():
            return str(parsed["query"]).strip()
    except ValueError:
        pass
    raw = arguments.strip().strip("{}").strip()
    return raw or fallback


def french_date(day: date) -> str:
    """'18 novembre 2026' (1er for the first of the month)."""
    return f"{'1er' if day.day == 1 else day.day} {FRENCH_MONTHS[day.month - 1]} {day.year}"


async def gemma_line(client: httpx.AsyncClient, url: str, headers: dict, system: str, text: str, max_tokens: int) -> str:
    """One short, deterministic Gemma completion (LITELLM_MODEL)."""
    p = build_text_payload(system, text, stream=False)
    p["max_tokens"] = max_tokens
    p["temperature"] = 0
    r = await client.post(url, json=p, headers=headers, timeout=20.0)
    r.raise_for_status()
    return ((r.json()["choices"][0]["message"]["content"]) or "").strip()


async def decide_search(
    client: httpx.AsyncClient, url: str, headers: dict, question: str, today: date | None = None,
    history: list[dict] | None = None,
) -> tuple[str, str | None]:
    """Ask Gemma whether the question needs a web search. Returns (query, or ""
    for no search, error). Gemma is already loaded for the transcription, so
    this costs no model switch. An error means no search."""
    system = SEARCH_DECIDE_PROMPT.replace("{date}", french_date(today or date.today()))
    try:
        line = await gemma_line(client, url, headers, system, decision_text(question, history), max_tokens=40)
    except (httpx.HTTPError, ValueError, KeyError, IndexError, TypeError) as e:
        return "", f"decision failed: {e}"
    line = line.splitlines()[0].strip().strip('"«» ') if line else ""
    if not line or re.match(r"^non\b", line, re.IGNORECASE):
        return "", None
    return line[:200], None


def quick_reply(reply: str) -> str | None:
    """'oui' / 'non' for the common short replies to the confirmation question,
    None when Gemma has to decide."""
    text = " ".join(reply.lower().replace("\u2019", "'").split()).lstrip("«\"' ")
    if len(text.split()) > 6:
        return None
    if SEARCH_NO_RE.match(text):
        return "non"
    if SEARCH_YES_RE.match(text):
        return "oui"
    return None


async def classify_reply(client: httpx.AsyncClient, url: str, headers: dict, reply: str) -> str:
    """The user's reply to the confirmation question: 'oui', 'non' or 'autre'
    (another question, handled as a new one). An error counts as 'autre'."""
    if quick := quick_reply(reply):
        return quick
    try:
        word = await gemma_line(client, url, headers, SEARCH_REPLY_PROMPT, reply, max_tokens=5)
    except (httpx.HTTPError, ValueError, KeyError, IndexError, TypeError):
        return "autre"
    word = (word.upper().strip(" .!«»\"").split() or [""])[0]
    return {"OUI": "oui", "NON": "non"}.get(word, "autre")


# Confirmation questions waiting for the user's reply: token -> {question,
# query, expires}. In memory: the server runs as one process.
PENDING_SEARCHES: dict[str, dict] = {}


def add_pending_search(question: str, query: str, speaker_id: str | None = None, speaker_name: str | None = None) -> str:
    """speaker_*: who asked. A « oui » is too short to be identified, so the answer after the search keeps this name."""
    now = time.monotonic()
    for k in [k for k, v in PENDING_SEARCHES.items() if v["expires"] < now]:
        del PENDING_SEARCHES[k]
    token = secrets.token_urlsafe(9)
    PENDING_SEARCHES[token] = {
        "question": question, "query": query, "expires": now + PENDING_SEARCH_TTL_S,
        "speaker_id": speaker_id, "speaker_name": speaker_name,
    }
    return token


def take_pending_search(token: str) -> dict | None:
    """The pending search for this token (removed: a reply is used once), or
    None when unknown or expired."""
    entry = PENDING_SEARCHES.pop(token, None) if token else None
    if entry and entry["expires"] >= time.monotonic():
        return entry
    return None


async def timed_search(client: httpx.AsyncClient, query: str) -> tuple[str, int, str | None, float]:
    """run_web_search plus its duration in ms (searches run as parallel tasks)."""
    t0 = time.perf_counter()
    text, kept, error = await run_web_search(client, query)
    return text, kept, error, ms_since(t0)


async def aiter_empty():
    """An async iterator with no items (no Gemma stream to read)."""
    return
    yield


class SearchEvent(str):
    """Yielded by relay_continuation (between text deltas) when a search starts;
    the value is the query."""


@contextlib.asynccontextmanager
async def lifespan(_app: FastAPI):
    """Loads the models in the background at startup (see warm_up), so the server
    answers at once and the first question doesn't pay the model loading."""
    task = asyncio.create_task(warm_up()) if WARM_UP_ON_START else None
    yield
    if task:
        task.cancel()


app = FastAPI(lifespan=lifespan)

app.add_middleware(
    CORSMiddleware,
    allow_origins=["*"],
    allow_methods=["*"],
    allow_headers=["*"],
)

STATIC_DIR = Path(__file__).parent

HTML_TEMPLATE = """<!DOCTYPE html>
<html lang="en">
<head>
  <meta charset="UTF-8" />
  <meta name="viewport" content="width=device-width, initial-scale=1.0" />
  <title>Personal Assistant Voicechat</title>
  <script src="https://unpkg.com/react@18/umd/react.production.min.js"></script>
  <script src="https://unpkg.com/react-dom@18/umd/react-dom.production.min.js"></script>
  <script src="https://unpkg.com/@babel/standalone/babel.min.js"></script>
  <style>
    * { margin: 0; padding: 0; box-sizing: border-box; }
    body { background: #0f0f13; }
  </style>
</head>
<body>
  <div id="root"></div>
  <script type="text/babel" data-type="module">
    const { useState, useRef, useCallback, useEffect } = React;

    __JSX_CODE__

    ReactDOM.createRoot(document.getElementById("root")).render(
      React.createElement(Gemma4VoiceTranscriber)
    );
  </script>
</body>
</html>"""


@app.get("/", response_class=HTMLResponse)
def index():
    jsx_code = (STATIC_DIR / "personalassistant-voicechat.jsx").read_text(encoding="utf-8")
    jsx_code = jsx_code.replace(
        'import { useState, useRef, useCallback, useEffect } from "react";', ""
    )
    jsx_code = jsx_code.replace("export default function", "function")
    return HTML_TEMPLATE.replace("__JSX_CODE__", jsx_code)


def webm_to_wav_bytes(data: bytes) -> bytes:
    """Convert the browser's webm recording to 16 kHz mono WAV with ffmpeg."""
    with tempfile.TemporaryDirectory() as tmp:
        webm_path = Path(tmp) / "in.webm"
        wav_path = Path(tmp) / "out.wav"
        webm_path.write_bytes(data)
        subprocess.run(
            [FFMPEG_BIN, "-y", "-i", str(webm_path), "-ar", "16000", "-ac", "1", str(wav_path)],
            check=True,
            capture_output=True,
        )
        return wav_path.read_bytes()


def parse_history(raw: str) -> list[dict]:
    """The page's conversation turns (form field "history", a JSON list of
    {"user", "assistant"}). Malformed input is ignored: answer without context."""
    if not raw:
        return []
    try:
        turns = json.loads(raw)
        if not isinstance(turns, list):
            raise ValueError("not a list")
        return [
            {"user": str(t["user"]), "assistant": str(t["assistant"])}
            for t in turns
            if isinstance(t, dict) and isinstance(t.get("user"), str) and isinstance(t.get("assistant"), str)
        ]
    except (ValueError, KeyError, TypeError) as e:
        print(f"[history ignored] {e}")
        return []


def history_window(turns: list[dict], max_chars: int) -> list[dict]:
    """The latest whole turns whose total length fits in max_chars, oldest first.
    A latest turn larger than the cap is left out; 0 gives none."""
    start, total = len(turns), 0
    while start > 0 and total + len(turns[start - 1]["user"]) + len(turns[start - 1]["assistant"]) <= max_chars:
        total += len(turns[start - 1]["user"]) + len(turns[start - 1]["assistant"])
        start -= 1
    return turns[start:]


def turn_messages(turns: list[dict] | None) -> list[dict]:
    """Conversation turns as user/assistant message pairs."""
    out = []
    for t in turns or []:
        out.append({"role": "user", "content": t["user"]})
        out.append({"role": "assistant", "content": t["assistant"]})
    return out


DECISION_CONTEXT_TURNS = 2
DECISION_CONTEXT_ANSWER_CHARS = 300


def decision_text(question: str, turns: list[dict] | None) -> str:
    """The search decision's user text: the question alone, or the last turns
    folded in as plain context (chat turns before a one-line classifier make
    Gemma answer the question instead of replying NON or a query)."""
    if not turns:
        return question
    lines = ["Conversation récente :"]
    for t in turns[-DECISION_CONTEXT_TURNS:]:
        answer = t["assistant"]
        if len(answer) > DECISION_CONTEXT_ANSWER_CHARS:
            answer = answer[:DECISION_CONTEXT_ANSWER_CHARS] + "…"
        lines += [f"Q : {t['user']}", f"R : {answer}"]
    return "\n".join(lines) + f"\n\nNouvelle question : {question}"


def build_text_payload(system: str, text: str, stream: bool, history: list[dict] | None = None) -> dict:
    """System prompt, the conversation's turns (if any), then the question."""
    return {
        "model": LITELLM_MODEL,
        "stream": stream,
        "max_tokens": 2000,  # room for a long story
        "messages": [{"role": "system", "content": system}, *turn_messages(history), {"role": "user", "content": text}],
    }


def build_payload(wav_b64: str, prompt: str, stream: bool, transcription: bool = False,
                  history: list[dict] | None = None) -> dict:
    """Audio + prompt. transcription=True adds TRANSCRIBE_TEMPERATURE (not
    used when answering straight from the audio)."""
    payload = {
        "model": LITELLM_MODEL,
        "stream": stream,
        "max_tokens": 500,
    }
    if transcription and TRANSCRIBE_TEMPERATURE:
        payload["temperature"] = float(TRANSCRIBE_TEMPERATURE)
    payload["messages"] = [
            *turn_messages(history),
            {
                "role": "user",
                "content": [
                    {"type": "input_audio", "input_audio": {"data": wav_b64, "format": "wav"}},
                    {"type": "text", "text": prompt},
                ],
            }
        ]
    return payload


async def fetch_text(
    client: httpx.AsyncClient, url: str, headers: dict, payload: dict
) -> tuple[str, dict, float]:
    """Non-streaming completion; returns (text, usage, elapsed ms)."""
    t0 = time.perf_counter()
    r = await client.post(url, json=payload, headers=headers)
    r.raise_for_status()
    body = r.json()
    text = (body["choices"][0]["message"]["content"] or "").strip()
    return text, body.get("usage") or {}, ms_since(t0)


def ms_since(t0: float) -> float:
    return round((time.perf_counter() - t0) * 1000, 1)


def wav_duration_ms(wav: bytes) -> float:
    # 16 kHz mono 16-bit PCM after the 44-byte header (see webm_to_wav_bytes).
    return round(max(len(wav) - 44, 0) / 32000 * 1000, 1)


def one_line(text: str) -> str:
    # The UI's SSE parser is line-based; keep each payload on one line.
    # Also turn typographic spaces and non-breaking hyphens (gpt-oss writes U+2011 in
    # "Assure-toi") into plain ones, which the TTS reads reliably.
    return (
        text.replace("\r", " ").replace("\n", " ")
        .replace(chr(0x2011), "-").replace(chr(0x202F), " ").replace(chr(0xA0), " ")
    )


@app.post("/transcribe")
async def transcribe(
    audio: UploadFile = File(...),
    mode: str = Form("transcribe"),
    expressive: bool = Form(False),
    relay: bool = Form(False),
    web_search: bool = Form(True),
    confirm_search: str = Form(""),
    history: str = Form(""),
    recognize_speakers: bool = Form(False),
    previous_speaker: str = Form(""),
):
    if mode not in PROMPTS:
        return JSONResponse({"error": f"Unknown mode: {mode}"}, status_code=400)
    prompt = PROMPTS[mode]
    expressive = expressive and mode == "answer"
    if expressive:
        prompt = f"{prompt} {EXPRESSIVE_PROMPT}"
    t_request = time.perf_counter()
    webm = await audio.read()
    t0 = time.perf_counter()
    wav = webm_to_wav_bytes(webm)
    # Timing and token stats, sent to the UI as an SSE "stats" event at the end.
    stats = {
        "mode": mode,
        "expressive": expressive,
        "upload_bytes": len(webm),
        "audio_ms": wav_duration_ms(wav),
        "convert_ms": ms_since(t0),
    }
    wav_b64 = base64.b64encode(wav).decode()
    url = f"{LITELLM_BASE_URL}/chat/completions"
    headers = {"Authorization": f"Bearer {LITELLM_API_KEY}"}
    client = httpx.AsyncClient(timeout=httpx.Timeout(300.0, connect=10.0))

    # In answer mode, transcribe the question so the UI can show "question +
    # answer". With ANSWER_FROM_TEXT the answer is generated from that
    # transcription; otherwise both run in parallel from the audio and the
    # question is sent between answer tokens as soon as it is ready.
    question_task = None
    question = ""
    if mode == "answer":
        question_task = asyncio.create_task(
            fetch_text(client, url, headers, build_payload(wav_b64, TRANSCRIBE_PROMPT, stream=False, transcription=True))
        )
    # Speaker recognition runs on the CPU next to the transcription (in a thread).
    speaker_task = None
    if mode == "answer" and recognize_speakers and SPEAKERS is not None:
        speaker_task = asyncio.create_task(asyncio.to_thread(identify_for_answer, wav))
    if mode == "answer" and ANSWER_FROM_TEXT:
        try:
            question, usage, elapsed = await question_task
            stats["question_ms"] = elapsed
            stats["question_tokens"] = usage.get("completion_tokens")
        except Exception as e:  # fall back to answering from the audio
            print(f"[question transcription failed] {e}")
        question_task = None
    # Wait at most SPEAKER_GRACE_S after the transcription (after the start of the request when the
    # answer is made from the audio, which waited for nothing).
    speaker = None
    if speaker_task is not None:
        grace_from = time.perf_counter() if mode == "answer" and ANSWER_FROM_TEXT else t_request
        speaker = await await_speaker(speaker_task, grace_from, t_request)

    return await stream_answer(
        client=client, url=url, headers=headers, stats=stats, t_request=t_request,
        question=question, question_task=question_task, wav_b64=wav_b64, prompt=prompt,
        expressive=expressive, relay=relay, web_search=web_search, confirm_search=confirm_search,
        history=history_window(parse_history(history), CONVERSATION_MAX_CHARS) if mode == "answer" else [],
        speaker=speaker, previous_speaker=previous_speaker,
    )


def identify_for_answer(wav: bytes) -> dict | None:
    """Identification of an answer-mode recording (runs in a thread), or None when there is nothing to do: no
    profile to compare with. With the model unavailable it still returns the reason, worth showing in the stats."""
    s = SPEAKERS
    if s is None or (s.available and not s.has_profiles):
        return None
    return s.identify(wav)


async def await_speaker(task: asyncio.Task, grace_from: float, started: float) -> dict | None:
    """The identification if it is ready within SPEAKER_GRACE_S of grace_from; otherwise an unknown speaker with
    the error "timeout" (the thread finishes in the background and its result is dropped)."""
    remaining = SPEAKER_GRACE_S - (time.perf_counter() - grace_from)
    if not task.done() and remaining > 0:
        await asyncio.wait({task}, timeout=remaining)
    if not task.done():
        task.add_done_callback(lambda t: t.cancelled() or t.exception())  # nobody awaits it: don't log "never retrieved"
        return {"id": None, "name": None, "score": None, "ms": ms_since(started), "skipped": None, "error": "timeout"}
    if task.exception() is not None:
        return {"id": None, "name": None, "score": None, "ms": ms_since(started), "skipped": None,
                "error": str(task.exception())}
    return task.result()


async def relay_continuation(
    *, client: httpx.AsyncClient, url: str, headers: dict, stats: dict,
    question: str, opener: str, expressive: bool, search: bool, today: date | None = None,
    prefetched: list | None = None, history: list[dict] | None = None, speaker_name: str | None = None,
):
    """Stream CONTINUE_MODEL's continuation of the spoken opener. speaker_name: the recognised speaker,
    given to the model as context (only the opener greets).

    Yields text deltas. When search is offered, the model gets the web_search
    tool: content is still forwarded as it arrives, and if the model calls the
    tool, a SearchEvent(query) is yielded, the search runs through LiteLLM, its
    results go back as a tool message, and the next request's answer streams.
    At most WEB_SEARCH_MAX_CALLS searches; the request after the limit has no
    tools. A request with tools that the server rejects is retried without.

    prefetched: the search the user confirmed, already running:
    [{"id", "name", "arguments", "query", "task"}] (task None past
    WEB_SEARCH_MAX_CALLS). Its results are added as the tool's answer and the
    continuation is requested without the tool."""
    system = f"{ANSWER_TEXT_PROMPT} {EXPRESSIVE_PROMPT}" if expressive else ANSWER_TEXT_PROMPT
    system = speakers.apply_speaker(system, speaker_name, False, SPEAKER_GREET_PROMPT, SPEAKER_CONTEXT_PROMPT)
    system = f"{system} {CONTINUE_PROMPT}"
    if search:
        # The opener goes in the system prompt, not as an earlier assistant turn
        # followed by "Continue": in that layout the 26B keeps writing text and
        # announces a search ("Un instant, je vais vérifier…") instead of calling
        # the tool (searched 4/12 times vs 12/12 with this layout and the hint).
        system = (
            f"{system} {WEB_SEARCH_PROMPT} {french_date_sentence(today or date.today())} "
            f"L'introduction déjà dite à voix haute est : « {opener} » Écris seulement la suite."
        )
        stats.update(search_queries=[], search_results=[], search_ms=0.0)
        messages = [
            {"role": "system", "content": system},
            *turn_messages(history),
            {"role": "user", "content": question + WEB_SEARCH_HINT},
        ]
    else:
        messages = [
            {"role": "system", "content": system},
            *turn_messages(history),
            {"role": "user", "content": question},
            {"role": "assistant", "content": opener},
            {"role": "user", "content": "Continue ta réponse là où elle s'arrête."},
        ]
    tools_ok, searches = search, 0
    if search and prefetched:
        messages.append({
            "role": "assistant",
            "content": None,
            "tool_calls": [
                {"id": c["id"], "type": "function",
                 "function": {"name": c["name"] or "web_search", "arguments": c["arguments"]}}
                for c in prefetched
            ],
        })
        for c in prefetched:
            if c["task"] is None:
                result = "Limite de recherches atteinte : réponds maintenant avec ce que tu sais."
            else:
                result, kept, error, ms = await c["task"]
                searches += 1
                stats["search_ms"] = round(stats["search_ms"] + ms, 1)
                stats["search_queries"].append(c["query"])
                stats["search_results"].append(kept)
                if error:
                    stats["web_search_error"] = error
            messages.append({"role": "tool", "tool_call_id": c["id"], "content": result})
        tools_ok = False  # one search round, answered from its results
    t0 = time.perf_counter()
    for _ in range(WEB_SEARCH_MAX_CALLS + 3):  # searches + final answer + one retry
        offer = tools_ok and searches < WEB_SEARCH_MAX_CALLS
        p = {
            "model": CONTINUE_MODEL,
            "stream": True,
            "max_tokens": 3000,  # thinking + a possibly long answer
            "messages": messages,
        }
        if offer:
            p["tools"] = [WEB_SEARCH_FUNCTION]
        if CONTINUE_REASONING_EFFORT:
            p["reasoning_effort"] = CONTINUE_REASONING_EFFORT
        content, calls, rejected = "", {}, None
        async with client.stream("POST", url, json=p, headers=headers) as r:
            if r.status_code != 200:
                print(f"[continuation {r.status_code}] {(await r.aread())[:300]!r}")
                if not offer:
                    return
                rejected = r.status_code
            else:
                async for line in r.aiter_lines():
                    if not line.startswith("data:"):
                        continue
                    data = line[5:].strip()
                    if data == "[DONE]":
                        break
                    try:
                        choices = json.loads(data).get("choices") or []
                    except ValueError:
                        continue
                    if not choices:
                        continue
                    delta = choices[0].get("delta") or {}
                    accumulate_tool_calls(calls, delta.get("tool_calls"))
                    # gpt-oss tends to add markdown (**Chapitre 1**) despite the prompt.
                    if text := (delta.get("content") or "").replace("*", "").replace("#", ""):
                        stats.setdefault("continue_first_token_ms", ms_since(t0))
                        content += text
                        yield text
        if rejected:  # the model server refused the tool: answer without it
            tools_ok = False
            stats["web_search_error"] = f"tools rejected: HTTP {rejected}"
            continue
        if not (offer and calls):
            break
        ordered = [(f"call_{i}" if not c["id"] else c["id"], c) for i, c in sorted(calls.items())]
        messages.append({
            "role": "assistant",
            "content": content or None,
            "tool_calls": [
                {"id": cid, "type": "function",
                 "function": {"name": c["name"] or "web_search", "arguments": c["arguments"]}}
                for cid, c in ordered
            ],
        })
        for cid, c in ordered:
            if searches >= WEB_SEARCH_MAX_CALLS:
                result = "Limite de recherches atteinte : réponds maintenant avec ce que tu sais."
            else:
                searches += 1
                query = tool_call_query(c["arguments"], question)
                yield SearchEvent(query)
                ts = time.perf_counter()
                result, kept, error = await run_web_search(client, query)
                stats["search_ms"] = round(stats["search_ms"] + ms_since(ts), 1)
                stats["search_queries"].append(query)
                stats["search_results"].append(kept)
                if error:
                    stats["web_search_error"] = error
            messages.append({"role": "tool", "tool_call_id": cid, "content": result})
    stats["continue_ms"] = ms_since(t0)


async def stream_answer(
    *, client: httpx.AsyncClient, url: str, headers: dict, stats: dict, t_request: float,
    question: str, question_task, wav_b64: str | None, prompt: str, expressive: bool, relay: bool,
    web_search: bool = True, confirm_search: str = "", history: list[dict] | None = None,
    speaker: dict | None = None, previous_speaker: str = "",
):
    """speaker: the identification result of speakers.SpeakerIdentifier.identify (None when recognition did
    not run); a known speaker is greeted by name unless they are previous_speaker, the speaker of the
    previous answer.

    Stream the reply as SSE: the question event, answer tokens (from the
    question text when there is one, else from the audio), then stats.
    question_task: a transcription still running in parallel, or None.
    web_search: the request's option; search is used only in relay mode, when
    WEB_SEARCH_TOOL is set.
    confirm_search: the token of a confirmation question asked in the previous
    answer (SSE "event: confirm"); this request's question is then the reply."""
    known = speaker if speaker and speaker.get("id") else None
    speaker_name = known["name"] if known else None
    greet = bool(known) and known["id"] != previous_speaker
    search_speaker_name = speaker_name  # a « oui » is too short to be identified: keep who asked
    if speaker is not None:
        stats.update(
            speaker_id=speaker.get("id"), speaker_name=speaker.get("name"), speaker_score=speaker.get("score"),
            speaker_ms=speaker.get("ms"), speaker_skipped=speaker.get("skipped"), speaker_error=speaker.get("error"),
        )
    relay = relay and bool(question) and bool(CONTINUE_MODEL)
    stats["relay"] = relay
    search = web_search_offered(relay, web_search)
    stats["web_search"] = search
    prefetched = []  # the confirmed search, already running
    fixed_text = None  # said instead of Gemma's opener, in reply to a confirmation
    pending_query = ""  # Gemma asks the user to confirm this search; no continuation
    answer_question = question  # the question the continuation answers
    if search and (pending := take_pending_search(confirm_search)):
        t_decide = time.perf_counter()
        reply = await classify_reply(client, url, headers, question)
        stats["search_decision_ms"] = ms_since(t_decide)
        stats["confirm_reply"] = reply
        if reply == "oui":
            query = pending["query"]
            answer_question = pending["question"]
            search_speaker_name = search_speaker_name or pending.get("speaker_name")
            fixed_text = SEARCH_ACCEPTED_TEXT
            prefetched.append({
                "id": "call_0", "name": "web_search",
                "arguments": json.dumps({"query": query}, ensure_ascii=False),
                "query": query, "task": asyncio.create_task(timed_search(client, query)),
            })
        elif reply == "non":
            fixed_text = SEARCH_DECLINED_TEXT  # and stop there
        # "autre": another question, handled as a new one below
    if search and fixed_text is None:
        t_decide = time.perf_counter()
        pending_query, decide_error = await decide_search(client, url, headers, question, history=history)
        stats["search_decision_ms"] = round(stats.get("search_decision_ms", 0) + ms_since(t_decide), 1)
        if decide_error:
            stats["web_search_error"] = decide_error
        if pending_query:
            stats["search_pending"] = pending_query
    if question:
        base = (OPENER_SEARCH_PROMPT if pending_query else OPENER_PROMPT) if relay else ANSWER_TEXT_PROMPT
        system = f"{base} {EXPRESSIVE_PROMPT}" if expressive else base
        system = speakers.apply_speaker(system, speaker_name, greet, SPEAKER_GREET_PROMPT, SPEAKER_CONTEXT_PROMPT)
        payload = build_text_payload(system, question, stream=True, history=history)
        if relay:
            payload["max_tokens"] = 100  # the opener is one or two sentences
        stats["answer_from"] = "text"
    else:
        if stats.get("mode") == "answer":
            prompt = speakers.apply_speaker(prompt, speaker_name, greet, SPEAKER_GREET_PROMPT, SPEAKER_CONTEXT_PROMPT)
        payload = build_payload(wav_b64, prompt, stream=True, transcription=stats.get("mode") == "transcribe",
                                history=history)
        stats["answer_from"] = "audio"
    payload["stream_options"] = {"include_usage": True}  # token counts in the last chunk
    req = client.build_request("POST", url, json=payload, headers=headers)
    t_send = time.perf_counter()
    upstream = None
    try:
        if fixed_text is None:
            upstream = await client.send(req, stream=True)
    except httpx.HTTPError as e:
        if question_task:
            question_task.cancel()
        await client.aclose()
        return JSONResponse({"error": f"LiteLLM unreachable: {e}"}, status_code=502)

    if upstream is not None and upstream.status_code != 200:
        body = (await upstream.aread()).decode(errors="replace")
        await upstream.aclose()
        if question_task:
            question_task.cancel()
        await client.aclose()
        try:
            message = json.loads(body)["error"]["message"]
        except (ValueError, KeyError, TypeError):
            message = body
        print(f"[LiteLLM {upstream.status_code}] {message}")
        return JSONResponse(
            {"error": f"LiteLLM {upstream.status_code}: {message}"}, status_code=502
        )

    async def question_event():
        """Await the parallel transcription; return its SSE event (or "")."""
        try:
            question, usage, elapsed = await question_task
        except Exception as e:  # the answer is still useful without it
            print(f"[question transcription failed] {e}")
            return ""
        stats["question_ms"] = elapsed
        stats["question_tokens"] = usage.get("completion_tokens")
        return f"event: question\ndata: {one_line(question)}\n\n" if question else ""

    def relay_cut(before: str, after: str) -> int | None:
        """End of the first sentence ending past RELAY_MAX_WORDS words that the
        latest delta completes (a sentence end followed by whitespace), or None.
        Caps an opener that runs on instead of staying generic."""
        for m in re.finditer(r"[.!?…](?=\s)", after):
            if m.end() >= len(before) and len(after[: m.end()].split()) >= RELAY_MAX_WORDS:
                return m.end()
        return None

    async def token_stream():
        question_sent = question_task is None
        t_first = t_last = None
        usage = {}
        answer = ""  # Gemma's text sent so far
        cut = False
        if question:  # two-step: the question is already known
            yield f"event: question\ndata: {one_line(question)}\n\n"
        if speaker is not None:
            who = {k: speaker.get(k) for k in ("id", "name", "score", "ms", "skipped", "error")}
            yield f"event: speaker\ndata: {json.dumps(who, ensure_ascii=False)}\n\n"
        for c in prefetched:  # the confirmed search, before the first words
            yield f"event: search\ndata: {one_line(c['query'])}\n\n"
        if fixed_text is not None:
            # A trailing space marks the sentence as complete, so the UI speaks it
            # at once instead of waiting for the first word of the continuation.
            answer = fixed_text + " "
            yield f"data: {one_line(answer)}\n\n"
        try:
            try:
                async for line in (upstream.aiter_lines() if upstream is not None else aiter_empty()):
                    # Send the question as soon as it is ready, between answer tokens.
                    if not question_sent and question_task.done():
                        question_sent = True
                        if event := await question_event():
                            yield event
                    if not line.startswith("data:"):
                        continue
                    data = line[5:].strip()
                    if data == "[DONE]":
                        break
                    try:
                        chunk = json.loads(data)
                    except ValueError:
                        continue
                    usage = chunk.get("usage") or usage
                    choices = chunk.get("choices") or []
                    delta = choices[0].get("delta", {}).get("content") if choices else None
                    if delta:
                        t_last = time.perf_counter()
                        t_first = t_first or t_last
                        if relay and (end := relay_cut(answer, answer + delta)) is not None:
                            delta = (answer + delta)[len(answer):end]
                            cut = True
                        answer += delta
                        if delta:
                            # The UI's SSE parser is line-based; keep each token on one line.
                            yield f"data: {one_line(delta)}\n\n"
                        if cut:
                            break
                if not question_sent:
                    if event := await question_event():
                        yield event
            finally:
                if question_task and not question_task.done():
                    question_task.cancel()
                if upstream is not None:
                    await upstream.aclose()

            if pending_query and answer.strip():
                # Wait for the user's spoken reply instead of answering.
                token = add_pending_search(question, pending_query, known["id"] if known else None, speaker_name)
                payload = json.dumps({"token": token, "query": pending_query}, ensure_ascii=False)
                yield f"event: confirm\ndata: {payload}\n\n"
            elif relay and answer.strip() and stats.get("confirm_reply") != "non":
                stats["opener_chars"] = len(answer)
                stats["opener_cut"] = cut
                # Hold back anything that may be the start of the end marker,
                # and drop the marker itself.
                pending, first = "", True
                async for delta in relay_continuation(
                    client=client, url=url, headers=headers, stats=stats,
                    question=answer_question, opener=answer, expressive=expressive,
                    search=bool(prefetched), prefetched=prefetched, history=history,
                    speaker_name=search_speaker_name if prefetched else speaker_name,
                ):
                    if isinstance(delta, SearchEvent):
                        # Shown on the message by the UI, never spoken.
                        yield f"event: search\ndata: {one_line(delta)}\n\n"
                        continue
                    pending = (pending + delta).replace(CONTINUE_END, "")
                    keep = next(
                        (k for k in range(len(CONTINUE_END) - 1, 0, -1)
                         if pending.endswith(CONTINUE_END[:k])),
                        0,
                    )
                    out, pending = pending[: len(pending) - keep], pending[len(pending) - keep:]
                    if first:
                        out = out.lstrip()
                        if not out:
                            continue
                        out, first = ("" if answer.endswith(" ") else " ") + out, False
                    if out:
                        yield f"data: {one_line(out)}\n\n"
                tail = pending.replace(CONTINUE_END, "").strip() if pending else ""
                if tail and not CONTINUE_END.startswith(tail):
                    sep = " " if first and not answer.endswith(" ") else ""
                    yield f"data: {one_line(sep + tail)}\n\n"
                stats["continued"] = not first
        finally:
            await client.aclose()

        tokens = usage.get("completion_tokens")
        stats["prompt_tokens"] = usage.get("prompt_tokens")
        stats["completion_tokens"] = tokens
        if t_first:
            stats["first_token_ms"] = round((t_first - t_send) * 1000, 1)
            stats["generate_ms"] = round((t_last - t_send) * 1000, 1)
            if tokens and tokens > 1 and t_last > t_first:
                # Decode speed after the first token (excludes prompt/audio processing).
                stats["tokens_per_s"] = round((tokens - 1) / (t_last - t_first), 1)
        stats["server_ms"] = ms_since(t_request)
        print(
            f"[answer] question={question!r} confirm_token={'yes' if confirm_search else 'no'} "
            f"reply={stats.get('confirm_reply')} pending={stats.get('search_pending')!r} "
            f"searches={stats.get('search_queries')} error={stats.get('web_search_error')} "
            f"relay={relay} opener={answer[:80]!r} continued={stats.get('continued')}",
            flush=True,
        )
        yield f"event: stats\ndata: {json.dumps(stats)}\n\n"
        yield "data: [DONE]\n\n"

    return StreamingResponse(token_stream(), media_type="text/event-stream")


def speakers_error(status: int, code: str, message: str, **extra) -> JSONResponse:
    return JSONResponse({"error": code, "message": message, **extra}, status_code=status)


def profile_error_response(e: speakers.ProfileError) -> JSONResponse:
    status = {"not_found": 404, "duplicate_name": 409, "model_mismatch": 409}.get(e.code, 400)
    return speakers_error(status, e.code, str(e))


def speakers_unavailable() -> JSONResponse | None:
    reason = SPEAKERS.unavailable_reason if SPEAKERS is not None else "indisponible"
    return speakers_error(503, "unavailable", reason) if reason else None


@app.get("/speakers")
async def list_speakers():
    """The enrolled voices (id and first name only: voice prints never leave the server)."""
    def snapshot():
        unavailable = SPEAKERS.unavailable_reason
        store = SPEAKERS.store
        return {
            "available": unavailable is None,
            "status": unavailable or (store.ignored_reason if store else None),
            "speakers": [{"id": p["id"], "name": p["name"]} for p in (store.profiles if store else [])],
        }

    return await asyncio.to_thread(snapshot)


@app.post("/speakers")
async def enroll_speaker(
    name: str = Form(...), audio1: UploadFile = File(...), audio2: UploadFile = File(...), audio3: UploadFile = File(...),
):
    """Enrols a voice from three recordings of the person. 400 {"error": "too_short", "recordings": [2]} lists
    (from 1) the recordings with less than 2 s of speech; nothing is saved then."""
    if (down := await asyncio.to_thread(speakers_unavailable)) is not None:
        return down
    try:
        clean = speakers.clean_name(name)
        wavs = [await asyncio.to_thread(webm_to_wav_bytes, await a.read()) for a in (audio1, audio2, audio3)]
        profile, too_short = await asyncio.to_thread(SPEAKERS.enroll, clean, wavs)
    except speakers.ProfileError as e:
        return profile_error_response(e)
    except subprocess.CalledProcessError:
        return speakers_error(400, "bad_audio", "Enregistrement illisible.")
    if too_short:
        return speakers_error(
            400, "too_short", "Enregistrement trop court (2 s de voix au minimum).", recordings=too_short)
    return {"id": profile["id"], "name": profile["name"]}


class RenameSpeakerRequest(BaseModel):
    name: str


@app.patch("/speakers/{speaker_id}")
async def rename_speaker(speaker_id: str, req: RenameSpeakerRequest):
    if (down := await asyncio.to_thread(speakers_unavailable)) is not None:
        return down
    try:
        profile = await asyncio.to_thread(SPEAKERS.store.rename, speaker_id, req.name)
    except speakers.ProfileError as e:
        return profile_error_response(e)
    return {"id": profile["id"], "name": profile["name"]}


@app.delete("/speakers/{speaker_id}")
async def delete_speaker(speaker_id: str):
    if (down := await asyncio.to_thread(speakers_unavailable)) is not None:
        return down
    try:
        await asyncio.to_thread(SPEAKERS.store.delete, speaker_id)
    except speakers.ProfileError as e:
        return profile_error_response(e)
    return {"deleted": speaker_id}


class SpeakRequest(BaseModel):
    text: str
    voice: str | None = None


def voice_studio_headers() -> dict:
    return {"Authorization": f"Bearer {VOICE_STUDIO_API_KEY}"} if VOICE_STUDIO_API_KEY else {}


def voice_studio_error(r: httpx.Response) -> JSONResponse:
    try:
        body = r.json()
        error = body.get("error")
        message = (error.get("message") if isinstance(error, dict) else error) or body.get("detail")
    except (ValueError, AttributeError):
        message = None
    message = message or r.text
    print(f"[Voice Studio {r.status_code}] {message}")
    return JSONResponse({"error": f"Voice Studio {r.status_code}: {message}"}, status_code=502)


@app.get("/voices")
async def voices():
    """List Voice Studio's voices (saved profiles first, then OpenAI aliases)."""
    try:
        async with httpx.AsyncClient(timeout=httpx.Timeout(15.0, connect=5.0)) as client:
            r = await client.get(
                f"{VOICE_STUDIO_URL}/v1/audio/voices", headers=voice_studio_headers()
            )
    except httpx.HTTPError as e:
        return JSONResponse({"error": f"Voice Studio unreachable: {e}"}, status_code=502)
    if r.status_code != 200:
        return voice_studio_error(r)
    items = [
        {
            "id": v.get("id") or v.get("voice_id"),
            "name": v.get("name") or v.get("id") or v.get("voice_id"),
            "type": v.get("type", ""),
            "language": v.get("language") or "",
        }
        for v in r.json().get("voices", [])
        if v.get("id") or v.get("voice_id")
    ]
    items.sort(key=lambda v: (v["type"] != "profile", v["name"].lower()))
    items, default = filter_voices(items, VOICE_STUDIO_VOICES, VOICE_STUDIO_VOICE)
    ALLOWED_VOICES.clear()
    if VOICE_STUDIO_VOICES:
        ALLOWED_VOICES.update(ids={v["id"] for v in items}, default=default)
    return {"voices": items, "default": default}


# Allowed voices (VOICE_STUDIO_VOICES) as found by the last /voices call:
# {"ids": set of ids, "default": id}. Empty = not loaded yet.
ALLOWED_VOICES: dict = {}


def filter_voices(items: list[dict], wanted: list[str], default: str) -> tuple[list[dict], str]:
    """Keep only the wanted voices (matched by id, or by name ignoring case),
    in the wanted order. The default stays if allowed, else the first one.
    No wanted list, or none of them found: every voice, unchanged default."""
    if not wanted:
        return items, default
    kept = []
    for w in wanted:
        match = next(
            (v for v in items if v["id"] == w or v["name"].lower() == w.lower()), None
        )
        if match and match not in kept:
            kept.append(match)
    if not kept:
        print(f"[voices] none of VOICE_STUDIO_VOICES={wanted} exists in Voice Studio; listing all")
        return items, default
    ids = [v["id"] for v in kept]
    return kept, default if default in ids else ids[0]


async def allowed_voice(voice: str | None) -> str:
    """The voice /speak may use: the requested one if allowed, else the
    default. Loads the allowed ids once from Voice Studio if needed."""
    if not VOICE_STUDIO_VOICES:
        return voice or VOICE_STUDIO_VOICE
    if not ALLOWED_VOICES:
        await voices()
    if not ALLOWED_VOICES:  # Voice Studio down: keep the configured default
        return VOICE_STUDIO_VOICE
    return voice if voice in ALLOWED_VOICES["ids"] else ALLOWED_VOICES["default"]


SOUND_TAG_RE = re.compile(
    r"\[\s*(laughter|sigh|confirmation-[a-z]+|question-[a-z]+|surprise-[a-z]+|"
    r"dissatisfaction-[a-z]+)\s*\]",
    re.IGNORECASE,
)


def normalize_sound_tags(text: str) -> str:
    """OmniVoice only renders lowercase tags ([surprise-oh]); models sometimes
    write [Surprise-oh], which is then read aloud. Lowercase known tags and
    drop any other bracketed word so it is never spoken."""
    def fix(m: re.Match) -> str:
        known = SOUND_TAG_RE.fullmatch(m.group(0))
        return f"[{known.group(1).lower()}]" if known else ""

    return re.sub(r"\[[^\]\n]{1,30}\]", fix, text)


@app.post("/speak")
async def speak(req: SpeakRequest, request: Request):
    """Synthesize text with Voice Studio and return WAV audio.

    Asks for streamed raw PCM rather than a WAV file: Voice Studio sends the
    whole PCM stream as soon as it is generated, while its plain WAV/PCM
    responses take about 1 s more to arrive for a few seconds of speech.
    If the browser gives up (the UI's stop button), the Voice Studio request
    is dropped too, so it stops generating audio nobody will hear.
    """
    text = normalize_sound_tags(req.text).strip()
    if not text:
        return JSONResponse({"error": "Empty text"}, status_code=400)
    payload = {
        "model": VOICE_STUDIO_MODEL,
        "voice": await allowed_voice(req.voice),
        "input": text,
        "response_format": "pcm",  # raw 24 kHz 16-bit little-endian mono
        "stream_format": "audio",
    }
    if VOICE_STUDIO_LANGUAGE:
        payload["language"] = VOICE_STUDIO_LANGUAGE
    if VOICE_STUDIO_NUM_STEP:
        payload["num_step"] = int(VOICE_STUDIO_NUM_STEP)
    if VOICE_STUDIO_SEED:
        payload["seed"] = int(VOICE_STUDIO_SEED)
    deadline = time.perf_counter() + VOICE_STUDIO_BUSY_WAIT_S

    async def synthesize() -> httpx.Response:
        async with httpx.AsyncClient(timeout=httpx.Timeout(120.0, connect=10.0)) as client:
            while True:
                r = await client.post(
                    f"{VOICE_STUDIO_URL}/v1/audio/speech",
                    json=payload,
                    headers=voice_studio_headers(),
                )
                # GPU worker busy (another app, or a previous answer): wait and retry.
                if r.status_code != 429 or time.perf_counter() > deadline:
                    return r
                await asyncio.sleep(0.2)

    task = asyncio.create_task(synthesize())
    try:
        while not task.done():
            await asyncio.wait({task}, timeout=0.1)
            if not task.done() and await request.is_disconnected():
                task.cancel()  # closes the connection to Voice Studio
                return Response(status_code=499)
        r = task.result()
    except httpx.HTTPError as e:
        return JSONResponse({"error": f"Voice Studio unreachable: {e}"}, status_code=502)
    finally:
        task.cancel()
    if r.status_code != 200:
        return voice_studio_error(r)
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(VOICE_STUDIO_PCM_RATE)
        w.writeframes(r.content)
    return Response(buf.getvalue(), media_type="audio/wav")


# Load every model at startup: 0, false, no or empty turns it off.
WARM_UP_ON_START = os.getenv("WARM_UP_ON_START", "1").strip().lower() not in ("0", "false", "no", "")


def silent_wav(seconds: float = 0.5) -> bytes:
    """Silence as a 16 kHz mono 16-bit WAV, the format sent to Gemma."""
    buf = io.BytesIO()
    with wave.open(buf, "wb") as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(16000)
        w.writeframes(b"\x00\x00" * int(16000 * seconds))
    return buf.getvalue()


async def warm_up():
    """Load every model the app uses with tiny requests, results discarded: the relay
    model (CONTINUE_MODEL), then Gemma with text and audio (last, since every question
    starts with it and it shares GPU 0 with the relay model), and alongside, the web
    search and each allowed voice. Failures are only logged."""
    t0 = time.perf_counter()
    url = f"{LITELLM_BASE_URL}/chat/completions"
    headers = {"Authorization": f"Bearer {LITELLM_API_KEY}"}

    async def step(name, fn):
        ts = time.perf_counter()
        try:
            r = await fn()
            ok = getattr(r, "status_code", 200) == 200
            print(f"[warm-up] {name}: {'ok' if ok else f'HTTP {r.status_code}'} in {ms_since(ts):.0f} ms", flush=True)
        except Exception as e:  # noqa: BLE001 - a warm-up never fails the server
            print(f"[warm-up] {name}: failed ({e})", flush=True)

    def chat(model: str, content, extra: dict | None = None):
        p = {"model": model, "max_tokens": 5, "stream": False, "messages": [{"role": "user", "content": content}]}
        p.update(extra or {})
        return lambda: client.post(url, json=p, headers=headers)

    async def models():
        if CONTINUE_MODEL:
            effort = {"reasoning_effort": CONTINUE_REASONING_EFFORT} if CONTINUE_REASONING_EFFORT else None
            await step(f"relay model {CONTINUE_MODEL}", chat(CONTINUE_MODEL, "Dis bonjour.", effort))
        await step(f"gemma text {LITELLM_MODEL}", chat(LITELLM_MODEL, "Dis bonjour."))
        audio = build_payload(base64.b64encode(silent_wav()).decode(), TRANSCRIBE_PROMPT, stream=False, transcription=True)
        audio["max_tokens"] = 5
        await step(f"gemma audio {LITELLM_MODEL}", lambda: client.post(url, json=audio, headers=headers))

    async def speaker_model():
        """The speaker model and the profile file (CPU, in a thread)."""
        ts = time.perf_counter()
        await asyncio.to_thread(SPEAKERS.preload)
        reason = SPEAKERS.unavailable_reason
        print(f"[warm-up] speaker model: {'ok' if reason is None else f'failed ({reason})'} in {ms_since(ts):.0f} ms", flush=True)

    async def search_and_voices():
        await speaker_model()
        if WEB_SEARCH_TOOL:
            await step(f"web search {WEB_SEARCH_TOOL}", lambda: run_web_search(client, "météo Montréal"))
        listed = await voices()  # also fills ALLOWED_VOICES
        ids = [VOICE_STUDIO_VOICE]
        if isinstance(listed, dict) and VOICE_STUDIO_VOICES:
            ids = [v["id"] for v in listed["voices"]]
        for v in ids:
            payload = {"model": VOICE_STUDIO_MODEL, "voice": v, "input": "Bonjour.",
                       "response_format": "pcm", "stream_format": "audio"}
            if VOICE_STUDIO_LANGUAGE:
                payload["language"] = VOICE_STUDIO_LANGUAGE
            await step(f"voice {v}", lambda p=payload: client.post(
                f"{VOICE_STUDIO_URL}/v1/audio/speech", json=p, headers=voice_studio_headers()))

    async with httpx.AsyncClient(timeout=httpx.Timeout(300.0, connect=10.0)) as client:
        await asyncio.gather(models(), search_and_voices())
    print(f"[warm-up] done in {ms_since(t0) / 1000:.1f} s", flush=True)


def server_settings(env=None) -> tuple[str, int, bool]:
    """Listen host, port and auto-reload from SERVER_HOST, SERVER_PORT and SERVER_RELOAD.
    Defaults are the development ones (0.0.0.0, 8080, reload on). The Windows service
    sets GEMMA4_SERVICE=1, which forces reload off whatever .env says. An invalid
    SERVER_PORT raises ValueError naming the setting and the value."""
    env = os.environ if env is None else env
    host = env.get("SERVER_HOST", "").strip() or "0.0.0.0"
    raw_port = env.get("SERVER_PORT", "").strip() or "8080"
    try:
        port = int(raw_port)
        if not 1 <= port <= 65535:
            raise ValueError
    except ValueError:
        raise ValueError(f"SERVER_PORT must be a whole number between 1 and 65535, got {raw_port!r}") from None
    reload = env.get("SERVER_RELOAD", "1").strip().lower() not in ("0", "false", "no", "")
    if env.get("GEMMA4_SERVICE", "").strip().lower() not in ("", "0", "false", "no"):
        reload = False
    return host, port, reload


def main():
    import sys

    import uvicorn

    try:
        host, port, reload = server_settings()
    except ValueError as e:
        sys.exit(str(e))
    if reload:
        # Also restart when .env changes: settings are only read at startup.
        uvicorn.run("server:app", host=host, port=port, reload=True, reload_includes=[".env"])
    else:
        # One process, so a service manager supervises the server itself.
        uvicorn.run(app, host=host, port=port)


if __name__ == "__main__":
    main()
