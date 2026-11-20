"""Speaker recognition in the web app (openspec change add-speaker-recognition, tasks 5.1 and 5.2): the name in the
answer requests, the SSE `speaker` event, the identification next to the transcription, and /speakers."""
import asyncio
import json
import os
import pathlib
import subprocess
import sys
import time

import httpx
import pytest
from fastapi.testclient import TestClient

import server
import speakers
from test_relay_search_loop import URL, FakeLiteLLM, content_chunks
from test_speakers import FakeEmbedder, SHORT, speech

QUESTION = "Quelle est la capitale du Canada ?"
GREET_MARK = "Address them by their first name"
CONTEXT_MARK = "Don't use their name"
REPO = pathlib.Path(__file__).resolve().parent.parent
REAL_ASYNC_CLIENT = httpx.AsyncClient  # server.httpx is this module: keep the genuine class before any patching


@pytest.fixture
def anyio_backend():
    return "asyncio"


@pytest.fixture(autouse=True)
def settings(monkeypatch):
    monkeypatch.setattr(server, "LITELLM_BASE_URL", "http://litellm.test/v1")
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")
    monkeypatch.setattr(server, "CONTINUE_MODEL", "reasoning-local")
    monkeypatch.setattr(server, "LITELLM_MODEL", "gemma-audio")


def who(name="Marie", id_="id-marie", score=0.91):
    return {"id": id_, "name": name, "score": score, "ms": 34.0, "skipped": None, "error": None}


UNKNOWN = {"id": None, "name": None, "score": 0.31, "ms": 28.0, "skipped": None, "error": None}


async def run(fake, *, question=QUESTION, relay=False, web_search=False, confirm_search="", speaker=None, previous="",
              wav_b64="UklGRg==", mode="answer"):
    client = httpx.AsyncClient(transport=httpx.MockTransport(fake))
    stats = {"mode": mode}
    resp = await server.stream_answer(
        client=client, url=URL, headers={}, stats=stats, t_request=0.0,
        question=question, question_task=None, wav_b64=wav_b64, prompt="Réponds.", expressive=False,
        relay=relay, web_search=web_search, confirm_search=confirm_search, history=[],
        speaker=speaker, previous_speaker=previous,
    )
    body = ""
    async for part in resp.body_iterator:
        body += part if isinstance(part, str) else part.decode()
    return body, stats


def system_of(body: dict) -> str:
    return body["messages"][0]["content"]


# ---- the event and the stats ---------------------------------------------------------

@pytest.mark.anyio
async def test_speaker_event_follows_the_question_and_stats_carry_the_result():
    body, stats = await run(FakeLiteLLM([]), speaker=who())
    assert body.index("event: question") < body.index("event: speaker") < body.index("event: stats")
    data = next(line for line in body.splitlines() if line.startswith("data: {") and '"id"' in line and "id-marie" in line)
    assert json.loads(data[6:]) == {"id": "id-marie", "name": "Marie", "score": 0.91, "ms": 34.0, "skipped": None, "error": None}
    assert (stats["speaker_name"], stats["speaker_score"], stats["speaker_ms"]) == ("Marie", 0.91, 34.0)
    assert stats["speaker_skipped"] is None and stats["speaker_error"] is None


@pytest.mark.anyio
async def test_no_recognition_means_no_event_and_no_stats():
    body, stats = await run(FakeLiteLLM([]), speaker=None)
    assert "event: speaker" not in body and not any(k.startswith("speaker_") for k in stats)


@pytest.mark.anyio
async def test_unknown_voice_is_reported_but_never_named():
    fake = FakeLiteLLM([])
    body, stats = await run(fake, speaker=UNKNOWN)
    assert "event: speaker" in body and stats["speaker_name"] is None and stats["speaker_score"] == 0.31
    assert "The person speaking" not in system_of(fake.opener_bodies[0])


# ---- the name in the requests --------------------------------------------------------

@pytest.mark.anyio
async def test_direct_answer_greets_a_new_speaker_and_only_gives_context_to_the_same_one():
    fake = FakeLiteLLM([])
    await run(fake, speaker=who(), previous="")
    system = system_of(fake.opener_bodies[0])
    assert GREET_MARK in system and "named Marie" in system and CONTEXT_MARK not in system

    again = FakeLiteLLM([])
    await run(again, speaker=who(), previous="id-marie")
    system = system_of(again.opener_bodies[0])
    assert CONTEXT_MARK in system and "named Marie" in system and GREET_MARK not in system

    changed = FakeLiteLLM([])
    await run(changed, speaker=who(), previous="id-francois")
    assert GREET_MARK in system_of(changed.opener_bodies[0])


@pytest.mark.anyio
async def test_relay_opener_greets_and_the_continuation_only_gets_context():
    fake = FakeLiteLLM([(200, content_chunks("Ottawa."))])
    await run(fake, relay=True, speaker=who())
    opener = system_of(fake.opener_bodies[0])
    assert GREET_MARK in opener and "named Marie" in opener
    continuation = system_of(fake.chat_bodies[0])
    assert CONTEXT_MARK in continuation and "named Marie" in continuation and GREET_MARK not in continuation


@pytest.mark.anyio
async def test_name_comes_after_the_expressive_prompt():
    fake = FakeLiteLLM([])
    client = httpx.AsyncClient(transport=httpx.MockTransport(fake))
    resp = await server.stream_answer(
        client=client, url=URL, headers={}, stats={"mode": "answer"}, t_request=0.0, question=QUESTION,
        question_task=None, wav_b64="x", prompt="p", expressive=True, relay=False, speaker=who())
    async for _ in resp.body_iterator:
        pass
    system = system_of(fake.opener_bodies[0])
    assert system.index("named Marie") > system.index("[laughter]")


@pytest.mark.anyio
async def test_answer_from_the_audio_gets_the_greeting_in_its_prompt():
    fake = FakeLiteLLM([])
    await run(fake, question="", speaker=who())
    (body,) = fake.opener_bodies
    prompt = next(p["text"] for p in body["messages"][-1]["content"] if p["type"] == "text")
    assert GREET_MARK in prompt and "named Marie" in prompt


@pytest.mark.anyio
async def test_transcribe_mode_never_gets_a_name():
    fake = FakeLiteLLM([])
    await run(fake, question="", speaker=who(), mode="transcribe")
    (body,) = fake.opener_bodies
    prompt = next(p["text"] for p in body["messages"][-1]["content"] if p["type"] == "text")
    assert "Marie" not in prompt


@pytest.mark.anyio
async def test_search_decision_and_reply_classification_never_get_the_name():
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision="météo Montréal 19 novembre 2026")
    body, _ = await run(fake, relay=True, web_search=True, speaker=who())
    assert "event: confirm" in body
    assert fake.gemma_bodies and all("Marie" not in json.dumps(b) for b in fake.gemma_bodies)

    token = server.add_pending_search("Quel temps ?", "météo")
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision="NON", reply_word="AUTRE")
    await run(fake, question="Hmm, je ne sais pas trop, peut-être plus tard.", relay=True, web_search=True,
              confirm_search=token, speaker=who())
    assert fake.gemma_bodies and all("Marie" not in json.dumps(b) for b in fake.gemma_bodies)


@pytest.mark.anyio
async def test_without_a_known_speaker_the_requests_are_exactly_as_before():
    a, b = FakeLiteLLM([(200, content_chunks("Ottawa."))]), FakeLiteLLM([(200, content_chunks("Ottawa."))])
    await run(a, relay=True, speaker=UNKNOWN)
    await run(b, relay=True, speaker=None)
    assert a.opener_bodies == b.opener_bodies and a.chat_bodies == b.chat_bodies


# ---- the speaker of a confirmed search -----------------------------------------------

@pytest.mark.anyio
async def test_pending_search_keeps_who_asked_and_a_short_yes_uses_the_name_as_context():
    server.PENDING_SEARCHES.clear()
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision="météo Montréal 19 novembre 2026")
    body, _ = await run(fake, relay=True, web_search=True, speaker=who())
    token = json.loads(next(line for line in body.splitlines() if line.startswith("data: {") and '"token"' in line)[6:])["token"]
    pending = server.PENDING_SEARCHES[token]
    assert pending["speaker_name"] == "Marie" and pending["speaker_id"] == "id-marie"

    yes = FakeLiteLLM([(200, content_chunks("Il neige."))])
    short = {"id": None, "name": None, "score": None, "ms": 1.0, "skipped": "short", "error": None}
    await run(yes, question="oui", relay=True, web_search=True, confirm_search=token, speaker=short)
    continuation = system_of(yes.chat_bodies[0])
    assert "named Marie" in continuation and CONTEXT_MARK in continuation and GREET_MARK not in continuation


@pytest.mark.anyio
async def test_search_continuation_uses_the_current_speaker_when_the_yes_was_identified():
    token = server.add_pending_search("Quel temps ?", "météo", "id-marie", "Marie")
    yes = FakeLiteLLM([(200, content_chunks("Il neige."))])
    await run(yes, question="oui", relay=True, web_search=True, confirm_search=token,
              speaker=who("François", "id-francois"))
    continuation = system_of(yes.chat_bodies[0])
    assert "named François" in continuation and "named Marie" not in continuation


@pytest.mark.anyio
async def test_a_pending_search_without_a_speaker_adds_no_name():
    token = server.add_pending_search("Quel temps ?", "météo")
    yes = FakeLiteLLM([(200, content_chunks("Il neige."))])
    await run(yes, question="oui", relay=True, web_search=True, confirm_search=token, speaker=UNKNOWN)
    assert "The person speaking" not in system_of(yes.chat_bodies[0])


# ---- waiting for the identification --------------------------------------------------

@pytest.mark.anyio
async def test_await_speaker_returns_a_ready_result_and_times_out_a_slow_one():
    async def ready():
        return who()

    task = asyncio.create_task(ready())
    await asyncio.sleep(0)
    assert (await server.await_speaker(task, time.perf_counter(), time.perf_counter()))["name"] == "Marie"

    async def slow():
        await asyncio.sleep(0.5)
        return who()

    task = asyncio.create_task(slow())
    t0 = time.perf_counter()
    result = await server.await_speaker(task, t0, t0)
    assert time.perf_counter() - t0 < 0.25
    assert result["error"] == "timeout" and result["id"] is None
    task.cancel()


@pytest.mark.anyio
async def test_await_speaker_reports_a_failure():
    async def broken():
        raise RuntimeError("onnx exploded")

    task = asyncio.create_task(broken())
    await asyncio.sleep(0)
    result = await server.await_speaker(task, time.perf_counter(), time.perf_counter())
    assert result["error"] == "onnx exploded" and result["id"] is None


def test_identify_for_answer_skips_when_there_is_nothing_to_compare_with(tmp_path, monkeypatch):
    fake = FakeEmbedder()
    empty = speakers.SpeakerIdentifier.of(fake, speakers.ProfileStore(tmp_path / "s.json", "m.onnx", 3), 0.5, 1000)
    monkeypatch.setattr(server, "SPEAKERS", empty)
    assert server.identify_for_answer(speech(2)) is None and fake.calls == 0
    monkeypatch.setattr(server, "SPEAKERS", speakers.SpeakerIdentifier.of(None, None, 0.5, 1000, "modèle introuvable"))
    assert server.identify_for_answer(speech(2))["error"] == "modèle introuvable"
    monkeypatch.setattr(server, "SPEAKERS", None)
    assert server.identify_for_answer(speech(2)) is None


# ---- /transcribe and /speakers through the app ---------------------------------------

def identifier(tmp_path, vector=(0, 1, 0), delay=0.0, **kw):
    fake = FakeEmbedder(vector=list(vector), **kw)
    if delay:
        inner = fake.embed

        def slow(w):
            time.sleep(delay)
            return inner(w)
        fake.embed = slow
    store = speakers.ProfileStore(tmp_path / "s.json", "m.onnx", 3)
    store.add("François", [1, 0, 0])
    store.add("Marie", [0, 1, 0])
    return speakers.SpeakerIdentifier.of(fake, store, 0.5, 1000), fake


@pytest.fixture
def client(monkeypatch, tmp_path):
    """The app with ffmpeg and LiteLLM faked: a recording is its own WAV, and the question is FakeLiteLLM's decision text."""
    monkeypatch.setattr(server, "webm_to_wav_bytes", lambda data: data)
    monkeypatch.setattr(server, "SPEAKERS", identifier(tmp_path)[0])
    return TestClient(server.app)


def use_fake_litellm(monkeypatch, fake):
    monkeypatch.setattr(server.httpx, "AsyncClient",
                        lambda **kw: REAL_ASYNC_CLIENT(transport=httpx.MockTransport(fake), **kw))


def post_transcribe(client, wav, **form):
    return client.post("/transcribe", files={"audio": ("a.webm", wav, "audio/webm")},
                       data={"mode": "answer", "relay": "false", **{k: str(v) for k, v in form.items()}})


def test_transcribe_names_the_speaker_after_the_question(client, monkeypatch):
    fake = FakeLiteLLM([], decision=QUESTION)  # the "transcription" of the recording
    use_fake_litellm(monkeypatch, fake)
    r = post_transcribe(client, speech(2, 100), recognize_speakers="true")
    body = r.text
    assert body.index("event: question") < body.index("event: speaker")
    assert '"name": "Marie"' in body  # the fake embedder's voice is Marie's
    system = system_of(fake.opener_bodies[0])
    assert GREET_MARK in system and "named Marie" in system


def test_transcribe_greets_only_when_the_speaker_changes(client, monkeypatch):
    marie = next(p["id"] for p in server.SPEAKERS.store.profiles if p["name"] == "Marie")
    fake = FakeLiteLLM([], decision=QUESTION)
    use_fake_litellm(monkeypatch, fake)
    post_transcribe(client, speech(2, 100), recognize_speakers="true", previous_speaker=marie)
    system = system_of(fake.opener_bodies[0])
    assert CONTEXT_MARK in system and GREET_MARK not in system


def test_transcribe_without_the_option_or_in_transcribe_mode_runs_no_recognition(client, monkeypatch):
    for form in ({"recognize_speakers": "false"}, {}, {"recognize_speakers": "true", "mode": "transcribe"}):
        fake = FakeLiteLLM([], decision=QUESTION)
        use_fake_litellm(monkeypatch, fake)
        form = {"mode": "answer", **form}
        r = client.post("/transcribe", files={"audio": ("a.webm", speech(2, 100), "audio/webm")}, data=form)
        assert "event: speaker" not in r.text
    assert server.SPEAKERS.store is not None and server.SPEAKERS._loaded[0].calls == 0


def test_transcribe_short_recording_is_reported_as_short(client, monkeypatch):
    use_fake_litellm(monkeypatch, FakeLiteLLM([], decision=QUESTION))
    r = post_transcribe(client, SHORT + speech(0.3, 100), recognize_speakers="true")
    assert '"skipped": "short"' in r.text


def test_transcribe_slow_identification_does_not_delay_the_answer(monkeypatch, tmp_path):
    ident, _ = identifier(tmp_path, delay=0.8)
    monkeypatch.setattr(server, "SPEAKERS", ident)
    monkeypatch.setattr(server, "webm_to_wav_bytes", lambda data: data)
    fake = FakeLiteLLM([], decision=QUESTION)
    use_fake_litellm(monkeypatch, fake)
    r = post_transcribe(TestClient(server.app), speech(2, 100), recognize_speakers="true")
    assert '"error": "timeout"' in r.text and "The person speaking" not in system_of(fake.opener_bodies[0])
    # The server's own time for the request (the test client also waits for the worker thread at the end).
    stats = json.loads(next(line for line in r.text.splitlines() if line.startswith("data: {") and '"server_ms"' in line)[6:])
    assert stats["server_ms"] < 400, stats["server_ms"]
    assert stats["speaker_error"] == "timeout" and stats["speaker_name"] is None


def test_speakers_list_never_returns_voice_prints(client):
    r = client.get("/speakers")
    assert r.status_code == 200
    body = r.json()
    assert body["available"] is True and [s["name"] for s in body["speakers"]] == ["François", "Marie"]
    assert all(set(s) == {"id", "name"} for s in body["speakers"]) and "embedding" not in r.text


def enroll(client, name="Luc", durations=(3, 3, 3), f0=100):
    files = {f"audio{i + 1}": (f"a{i}.webm", speech(d, f0), "audio/webm") for i, d in enumerate(durations)}
    return client.post("/speakers", data={"name": name}, files=files)


def test_enrol_rename_and_delete(client):
    r = enroll(client)
    assert r.status_code == 200 and r.json()["name"] == "Luc"
    luc = r.json()["id"]
    assert [s["name"] for s in client.get("/speakers").json()["speakers"]] == ["François", "Marie", "Luc"]
    assert client.patch(f"/speakers/{luc}", json={"name": "Lucien"}).json()["name"] == "Lucien"
    assert client.delete(f"/speakers/{luc}").status_code == 200
    names = [s["name"] for s in client.get("/speakers").json()["speakers"]]
    assert names == ["François", "Marie"]
    assert "Lucien" not in (pathlib.Path(server.SPEAKERS.store.path).read_text(encoding="utf-8"))


def test_enrol_too_short_lists_the_recordings_and_saves_nothing(client):
    r = enroll(client, durations=(3, 1, 3))
    assert r.status_code == 400
    assert r.json()["error"] == "too_short" and r.json()["recordings"] == [2]
    assert len(client.get("/speakers").json()["speakers"]) == 2


def test_enrol_duplicate_and_invalid_names(client):
    r = enroll(client, name="francois")
    assert r.status_code == 409 and r.json()["error"] == "duplicate_name"
    r = enroll(client, name="   ")
    assert r.status_code == 400 and r.json()["error"] == "empty_name"
    r = enroll(client, name="a" * 41)
    assert r.status_code == 400 and r.json()["error"] == "name_too_long"


def test_rename_and_delete_errors(client):
    marie = next(s["id"] for s in client.get("/speakers").json()["speakers"] if s["name"] == "Marie")
    assert client.patch(f"/speakers/{marie}", json={"name": "françois"}).status_code == 409
    assert client.patch("/speakers/nope", json={"name": "X"}).status_code == 404
    assert client.delete("/speakers/nope").status_code == 404


def test_endpoints_say_when_recognition_is_unavailable(monkeypatch):
    monkeypatch.setattr(server, "SPEAKERS", speakers.SpeakerIdentifier.of(None, None, 0.5, 1000, "modèle introuvable"))
    client = TestClient(server.app)
    r = client.get("/speakers")
    assert r.json() == {"available": False, "status": "modèle introuvable", "speakers": []}
    assert enroll(client).status_code == 503
    assert client.patch("/speakers/x", json={"name": "Y"}).status_code == 503
    assert client.delete("/speakers/x").status_code == 503


# ---- settings ------------------------------------------------------------------------

def import_server_with(**env):
    full = {**os.environ, **env, "WARM_UP_ON_START": "0"}
    return subprocess.run([sys.executable, "-I", "-c", "import sys; sys.path.insert(0, '.'); import server"],
                          cwd=REPO, env=full, capture_output=True, text=True)


@pytest.mark.parametrize("name,value", [
    ("SPEAKER_THRESHOLD", "1.5"), ("SPEAKER_THRESHOLD", "-0.1"), ("SPEAKER_THRESHOLD", "haut"),
    ("SPEAKER_MIN_AUDIO_MS", "-1"), ("SPEAKER_MIN_AUDIO_MS", "une seconde"),
])
def test_invalid_speaker_settings_are_refused_by_name(name, value):
    r = import_server_with(**{name: value})
    assert r.returncode != 0 and name in r.stderr


def test_default_speaker_settings():
    assert server.SPEAKER_THRESHOLD == 0.5 and server.SPEAKER_MIN_AUDIO_MS == 1000
    assert "{name}" in server.SPEAKER_GREET_PROMPT and "{name}" in server.SPEAKER_CONTEXT_PROMPT
    assert server.SPEAKER_MODEL.endswith("wespeaker_en_voxceleb_resnet34_LM.onnx")
    assert server.SPEAKER_GRACE_S == 0.05


def test_the_loader_reports_a_missing_model_without_raising(monkeypatch, tmp_path):
    monkeypatch.setattr(server, "SPEAKER_MODEL", str(tmp_path / "absent.onnx"))
    embedder, store, reason = server.load_speaker_components()
    assert embedder is None and store is None and "modèle introuvable" in reason
