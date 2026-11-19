"""Conversation mode in the web app: the earlier turns in every answer request
(openspec change add-conversation-mode, task 4.1)."""
import json

import httpx
import pytest

import server
from test_relay_search_loop import URL, FakeLiteLLM, content_chunks

QUESTION = "Et une fourmi ?"
TURNS = [
    {"user": "Combien de pattes a une araignée ?", "assistant": "Huit."},
    {"user": "Et un insecte ?", "assistant": "Six, comme tous les insectes."},
]
TURN_MESSAGES = [
    {"role": "user", "content": "Combien de pattes a une araignée ?"},
    {"role": "assistant", "content": "Huit."},
    {"role": "user", "content": "Et un insecte ?"},
    {"role": "assistant", "content": "Six, comme tous les insectes."},
]


@pytest.fixture
def anyio_backend():
    return "asyncio"


@pytest.fixture(autouse=True)
def settings(monkeypatch):
    monkeypatch.setattr(server, "LITELLM_BASE_URL", "http://litellm.test/v1")
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")
    monkeypatch.setattr(server, "CONTINUE_MODEL", "reasoning-local")
    monkeypatch.setattr(server, "LITELLM_MODEL", "gemma-audio")


async def run(fake, *, question=QUESTION, relay=False, web_search=False, history=TURNS, confirm_search=""):
    client = httpx.AsyncClient(transport=httpx.MockTransport(fake))
    stats = {"mode": "answer"}
    resp = await server.stream_answer(
        client=client, url=URL, headers={}, stats=stats, t_request=0.0,
        question=question, question_task=None, wav_b64="UklGRg==", prompt="Réponds.", expressive=False,
        relay=relay, web_search=web_search, confirm_search=confirm_search, history=history,
    )
    body = ""
    async for part in resp.body_iterator:
        body += part if isinstance(part, str) else part.decode()
    return body, stats


# --- helpers -------------------------------------------------------------------

def test_parse_history_valid_and_malformed():
    assert server.parse_history(json.dumps(TURNS)) == TURNS
    assert server.parse_history("") == []
    assert server.parse_history("{not json") == []
    assert server.parse_history(json.dumps({"user": "x"})) == []
    # Entries of the wrong shape are dropped, the others kept.
    assert server.parse_history(json.dumps([{"user": "a", "assistant": "b"}, {"user": 1}, "x"])) == [
        {"user": "a", "assistant": "b"}]


def test_history_window():
    turns = [{"user": "q" * 500, "assistant": "a" * 500} for _ in range(20)]  # 20,000 characters
    window = server.history_window(turns, 8000)
    assert len(window) == 8 and window == turns[12:]
    assert server.history_window(TURNS, 50) == TURNS[1:]  # the second turn is 44 characters
    assert server.history_window(TURNS, 0) == []
    assert server.history_window([{"user": "q", "assistant": "a" * 9000}], 8000) == []


def test_decision_text():
    assert server.decision_text(QUESTION, []) == QUESTION
    turns = [{"user": "Bonjour.", "assistant": "Bonjour !"}, *TURNS[:1],
             {"user": "Oui.", "assistant": "D'accord. " + "x" * 400}]
    text = server.decision_text("Et demain ?", turns)
    assert text.startswith("Conversation récente :\nQ : Combien de pattes a une araignée ?\nR : Huit.\nQ : Oui.")
    assert "Bonjour" not in text and "x" * 300 not in text
    assert text.endswith("\n\nNouvelle question : Et demain ?")


# --- requests --------------------------------------------------------------------

@pytest.mark.anyio
async def test_direct_answer_carries_the_turns():
    fake = FakeLiteLLM([])
    await run(fake)
    (body,) = fake.opener_bodies  # Gemma's streamed answer
    assert body["messages"][0]["role"] == "system"
    assert body["messages"][1:] == [*TURN_MESSAGES, {"role": "user", "content": QUESTION}]


@pytest.mark.anyio
async def test_relay_opener_and_continuation_carry_the_turns():
    fake = FakeLiteLLM([(200, content_chunks("Elle en a six."))])
    await run(fake, relay=True)
    assert fake.opener_bodies[0]["messages"][1:] == [*TURN_MESSAGES, {"role": "user", "content": QUESTION}]
    msgs = fake.chat_bodies[0]["messages"]
    assert msgs[0]["role"] == "system"
    assert msgs[1:5] == TURN_MESSAGES
    assert msgs[5:] == [
        {"role": "user", "content": QUESTION},
        {"role": "assistant", "content": "Belle question, voyons cela ensemble."},
        {"role": "user", "content": "Continue ta réponse là où elle s'arrête."},
    ]


@pytest.mark.anyio
async def test_answer_from_the_audio_carries_the_turns():
    fake = FakeLiteLLM([])
    await run(fake, question="")
    msgs = fake.opener_bodies[0]["messages"]
    assert msgs[:4] == TURN_MESSAGES
    assert msgs[4]["content"][0]["type"] == "input_audio"


@pytest.mark.anyio
async def test_answer_after_a_confirmed_search_carries_the_turns():
    token = server.add_pending_search("Quelle est la météo ?", "météo Montréal")
    fake = FakeLiteLLM([(200, content_chunks("Il neige."))])
    await run(fake, question="Oui.", relay=True, web_search=True, confirm_search=token)
    msgs = fake.chat_bodies[0]["messages"]
    assert msgs[0]["role"] == "system" and msgs[1:5] == TURN_MESSAGES
    assert msgs[5]["content"].startswith("Quelle est la météo ?")
    assert msgs[6]["role"] == "assistant" and msgs[6]["tool_calls"]
    assert msgs[7]["role"] == "tool"


@pytest.mark.anyio
async def test_search_decision_gets_folded_context_and_classification_none():
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision="NON")
    await run(fake, question="Et demain ?", relay=True, web_search=True)
    (decision,) = fake.gemma_bodies
    assert len(decision["messages"]) == 2  # no chat turns before the classifier
    assert decision["messages"][1]["content"].startswith("Conversation récente :")
    assert decision["messages"][1]["content"].endswith("Nouvelle question : Et demain ?")

    token = server.add_pending_search("Quelle est la météo ?", "météo Montréal")
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision="NON", reply_word="AUTRE")
    await run(fake, question="Hmm, je ne sais pas trop, peut-être plus tard.", relay=True, web_search=True,
              confirm_search=token)
    classification = next(b for b in fake.gemma_bodies if b["messages"][0]["content"] == server.SEARCH_REPLY_PROMPT)
    assert classification["messages"][1]["content"] == "Hmm, je ne sais pas trop, peut-être plus tard."


@pytest.mark.anyio
async def test_no_history_gives_todays_requests():
    fake = FakeLiteLLM([(200, content_chunks("Elle en a six."))])
    await run(fake, relay=True, history=[])
    assert len(fake.opener_bodies[0]["messages"]) == 2
    assert len(fake.chat_bodies[0]["messages"]) == 4
