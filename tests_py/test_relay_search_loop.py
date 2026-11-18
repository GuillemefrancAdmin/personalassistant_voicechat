"""Relay continuation with web search, against a fake LiteLLM
(openspec change add-relay-web-search, task group 4)."""
import json
import pathlib

import httpx
import pytest

import server

FIXTURES = pathlib.Path(__file__).parent / "fixtures"
REC = json.loads((FIXTURES / "recorded_streams.json").read_text(encoding="utf-8"))
URL = "http://litellm.test/v1/chat/completions"
SEARCH_RESULTS = [
    {"title": "Météo Montréal", "url": "https://meteo.gc.ca/montreal", "snippet": "Neige légère, -3 °C.", "date": "2026-11-18"},
]


@pytest.fixture
def anyio_backend():
    return "asyncio"


@pytest.fixture(autouse=True)
def search_settings(monkeypatch):
    monkeypatch.setattr(server, "LITELLM_BASE_URL", "http://litellm.test/v1")
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")
    monkeypatch.setattr(server, "WEB_SEARCH_MAX_CALLS", 2)
    monkeypatch.setattr(server, "CONTINUE_MODEL", "reasoning-local")
    monkeypatch.setattr(server, "LITELLM_MODEL", "gemma-audio")


def sse(chunks: list[str]) -> bytes:
    return ("".join(f"data: {c}\n\n" for c in chunks) + "data: [DONE]\n\n").encode()


def content_chunks(*texts: str) -> list[str]:
    out = [json.dumps({"choices": [{"index": 0, "delta": {"content": t}}]}) for t in texts]
    return out + [json.dumps({"choices": [{"index": 0, "delta": {}, "finish_reason": "stop"}]})]


def tool_chunks(*queries: str) -> list[str]:
    out = []
    for i, q in enumerate(queries):
        out.append(json.dumps({"choices": [{"index": 0, "delta": {"tool_calls": [
            {"index": i, "id": f"id{i}", "type": "function", "function": {"name": "web_search", "arguments": ""}}]}}]}))
        out.append(json.dumps({"choices": [{"index": 0, "delta": {"tool_calls": [
            {"index": i, "function": {"arguments": json.dumps({"query": q})}}]}}]}))
    return out + [json.dumps({"choices": [{"index": 0, "delta": {}, "finish_reason": "tool_calls"}]})]


class FakeLiteLLM:
    """Replays one scripted response per continuation request (status, chunks),
    answers Gemma's requests (search decision, reply classification, opener)
    and search requests, and records them."""

    def __init__(self, continuation_script, opener="Belle question, voyons cela ensemble.",
                 decision="NON", reply_word="AUTRE", decision_status=200):
        self.script = list(continuation_script)
        self.opener = opener
        self.decision, self.reply_word, self.decision_status = decision, reply_word, decision_status
        self.chat_bodies, self.search_bodies, self.opener_bodies, self.gemma_bodies = [], [], [], []

    def __call__(self, request: httpx.Request) -> httpx.Response:
        body = json.loads(request.content)
        if request.url.path.endswith("/search/web-search"):
            self.search_bodies.append(body)
            return httpx.Response(200, json={"results": SEARCH_RESULTS})
        if body["model"] == server.LITELLM_MODEL and not body["stream"]:
            self.gemma_bodies.append(body)
            if body["messages"][0]["content"] == server.SEARCH_REPLY_PROMPT:
                text = self.reply_word
            else:
                if self.decision_status != 200:
                    return httpx.Response(self.decision_status, json={"error": {"message": "down"}})
                text = self.decision
            return httpx.Response(200, json={"choices": [{"message": {"content": text}}]})
        if body["model"] == server.LITELLM_MODEL:
            self.opener_bodies.append(body)
            return httpx.Response(200, content=sse(content_chunks(self.opener)))
        self.chat_bodies.append(body)
        status, chunks = self.script.pop(0)
        if status != 200:
            return httpx.Response(status, json={"error": {"message": "tools not supported"}})
        return httpx.Response(200, content=sse(chunks))


async def run_continuation(fake, search=True):
    stats = {}
    out = []
    async with httpx.AsyncClient(transport=httpx.MockTransport(fake)) as client:
        async for item in server.relay_continuation(
            client=client, url=URL, headers={}, stats=stats,
            question="Quelle est la météo à Montréal aujourd'hui ?", opener="Ah, la météo.",
            expressive=False, search=search,
        ):
            out.append(item)
    return out, stats


# --- 4.1 tool loop ------------------------------------------------------------

@pytest.mark.anyio
async def test_no_tool_call_streams_unchanged():
    fake = FakeLiteLLM([(200, REC["content_stream"])])
    out, stats = await run_continuation(fake)
    assert not any(isinstance(x, server.SearchEvent) for x in out)
    assert "portance" in "".join(out)
    assert len(fake.chat_bodies) == 1 and fake.chat_bodies[0]["tools"] == [server.WEB_SEARCH_FUNCTION]
    assert "Nous sommes le" in fake.chat_bodies[0]["messages"][0]["content"]
    assert stats["search_queries"] == [] and fake.search_bodies == []


@pytest.mark.anyio
async def test_tool_call_then_answer():
    fake = FakeLiteLLM([(200, REC["tool_call_stream"]), (200, content_chunks("Il neige ", "à Montréal."))])
    out, stats = await run_continuation(fake)
    assert out[0] == server.SearchEvent("météo Montréal 18 novembre 2026")
    assert isinstance(out[0], server.SearchEvent)
    assert "".join(x for x in out[1:]) == "Il neige à Montréal."
    assert fake.search_bodies == [{"query": "météo Montréal 18 novembre 2026", "max_results": server.WEB_SEARCH_MAX_RESULTS}]
    follow_up = fake.chat_bodies[1]["messages"]
    assert follow_up[-2]["role"] == "assistant" and follow_up[-2]["tool_calls"][0]["function"]["name"] == "web_search"
    assert follow_up[-1]["role"] == "tool" and "Neige légère" in follow_up[-1]["content"]
    assert follow_up[-1]["tool_call_id"] == follow_up[-2]["tool_calls"][0]["id"]
    assert stats["search_queries"] == ["météo Montréal 18 novembre 2026"]
    assert stats["search_results"] == [1] and "web_search_error" not in stats


@pytest.mark.anyio
async def test_search_not_offered_sends_no_tools():
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))])
    out, stats = await run_continuation(fake, search=False)
    assert "tools" not in fake.chat_bodies[0]
    assert "Nous sommes le" not in fake.chat_bodies[0]["messages"][0]["content"]
    assert "search_queries" not in stats and out == ["Réponse."]


# --- 4.2 limits and retry --------------------------------------------------------

@pytest.mark.anyio
async def test_limit_reached_across_turns():
    fake = FakeLiteLLM([
        (200, tool_chunks("q1")), (200, tool_chunks("q2")), (200, content_chunks("Final.")),
    ])
    out, stats = await run_continuation(fake)
    assert [str(x) for x in out if isinstance(x, server.SearchEvent)] == ["q1", "q2"]
    assert "tools" in fake.chat_bodies[0] and "tools" in fake.chat_bodies[1]
    assert "tools" not in fake.chat_bodies[2]  # final answer asked without tools
    assert len(fake.search_bodies) == 2 and out[-1] == "Final."


@pytest.mark.anyio
async def test_third_call_in_one_response_is_refused():
    fake = FakeLiteLLM([(200, tool_chunks("a", "b", "c")), (200, content_chunks("Fin."))])
    out, stats = await run_continuation(fake)
    assert [q["query"] for q in fake.search_bodies] == ["a", "b"]
    tool_msgs = [m for m in fake.chat_bodies[1]["messages"] if m["role"] == "tool"]
    assert len(tool_msgs) == 3 and "Limite de recherches atteinte" in tool_msgs[2]["content"]
    assert "tools" not in fake.chat_bodies[1]


@pytest.mark.anyio
async def test_tools_rejected_retries_without_tools():
    fake = FakeLiteLLM([(400, None), (200, content_chunks("Sans recherche."))])
    out, stats = await run_continuation(fake)
    assert "tools" in fake.chat_bodies[0] and "tools" not in fake.chat_bodies[1]
    assert out == ["Sans recherche."]
    assert stats["web_search_error"] == "tools rejected: HTTP 400"


@pytest.mark.anyio
async def test_search_failure_still_answers(monkeypatch):
    class Failing(FakeLiteLLM):
        def __call__(self, request):
            if request.url.path.endswith("/search/web-search"):
                return httpx.Response(503, text="searxng down")
            return super().__call__(request)

    fake = Failing([(200, tool_chunks("q")), (200, content_chunks("Je n'ai pas pu vérifier."))])
    out, stats = await run_continuation(fake)
    assert out[-1] == "Je n'ai pas pu vérifier."
    assert stats["web_search_error"].startswith("HTTP 503")
    assert "n'a pas fonctionné" in fake.chat_bodies[1]["messages"][-1]["content"]


# --- 4.3 SSE event and stats through stream_answer -------------------------------

QUESTION = "Quelle est la météo à Montréal aujourd'hui ?"
QUERY = "météo Montréal 18 novembre 2026"


async def collect_sse(fake, web_search=True, relay=True, question=QUESTION, confirm_search=""):
    client = httpx.AsyncClient(transport=httpx.MockTransport(fake))
    stats = {"mode": "answer"}
    resp = await server.stream_answer(
        client=client, url=URL, headers={}, stats=stats, t_request=0.0,
        question=question, question_task=None, wav_b64=None, prompt="", expressive=False,
        relay=relay, web_search=web_search, confirm_search=confirm_search,
    )
    body = ""
    async for part in resp.body_iterator:
        body += part if isinstance(part, str) else part.decode()
    stats_line = next(l for l in body.split("\n\n") if l.startswith("event: stats"))
    return body, json.loads(stats_line.split("data: ", 1)[1])


def confirm_event(body: str) -> dict:
    line = next(e for e in body.split("\n\n") if e.startswith("event: confirm"))
    return json.loads(line.split("data: ", 1)[1])


@pytest.mark.anyio
async def test_sse_web_search_option_off():
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision=QUERY)
    body, stats = await collect_sse(fake, web_search=False)
    assert stats["web_search"] is False and "event: search" not in body and "event: confirm" not in body
    assert "tools" not in fake.chat_bodies[0] and fake.gemma_bodies == []


@pytest.mark.anyio
async def test_sse_no_relay_no_search():
    fake = FakeLiteLLM([], decision=QUERY)
    body, stats = await collect_sse(fake, relay=False)
    assert stats["web_search"] is False and fake.chat_bodies == [] and fake.gemma_bodies == []


# --- message layout (announce-instead-of-call fix) -----------------------------

@pytest.mark.anyio
async def test_search_layout_puts_opener_in_system_and_hint_on_question():
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))])
    await run_continuation(fake, search=True)
    msgs = fake.chat_bodies[0]["messages"]
    assert [m["role"] for m in msgs] == ["system", "user"]  # no assistant opener turn
    assert "« Ah, la météo. »" in msgs[0]["content"]
    assert "never announce or promise a search" in msgs[0]["content"]
    assert msgs[1]["content"].endswith(server.WEB_SEARCH_HINT)


@pytest.mark.anyio
async def test_layout_without_search_is_unchanged():
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))])
    await run_continuation(fake, search=False)
    msgs = fake.chat_bodies[0]["messages"]
    assert [m["role"] for m in msgs] == ["system", "user", "assistant", "user"]
    assert msgs[2]["content"] == "Ah, la météo."
    assert server.WEB_SEARCH_HINT not in msgs[1]["content"]


# --- revision 2: Gemma decides, the user confirms by voice ----------------------

@pytest.mark.anyio
async def test_search_needed_asks_for_confirmation_and_stops():
    fake = FakeLiteLLM([], opener="Je n'ai pas la météo sous la main. Voulez-vous que je cherche sur le web ?",
                       decision=QUERY)
    body, stats = await collect_sse(fake)
    decision = fake.gemma_bodies[0]
    assert "{date}" not in decision["messages"][0]["content"] and "Today is " in decision["messages"][0]["content"]
    assert decision["messages"][1]["content"] == QUESTION and decision["temperature"] == 0
    assert fake.opener_bodies[0]["messages"][0]["content"].startswith(server.OPENER_SEARCH_PROMPT)
    assert fake.chat_bodies == [] and fake.search_bodies == []  # no 26B, no search yet
    event = confirm_event(body)
    assert event["query"] == QUERY and event["token"] in server.PENDING_SEARCHES
    assert body.index("Voulez-vous") < body.index("event: confirm")
    assert stats["search_pending"] == QUERY and stats["search_decision_ms"] >= 0
    assert "continued" not in stats


@pytest.mark.anyio
async def test_confirmed_reply_runs_search_and_answers_original_question():
    first = FakeLiteLLM([], decision=QUERY)
    token = confirm_event((await collect_sse(first))[0])["token"]
    fake = FakeLiteLLM([(200, content_chunks("Il neige.", "[FIN]"))], decision=QUERY)
    body, stats = await collect_sse(fake, question="Oui, vas-y.", confirm_search=token)
    events = [e for e in body.split("\n\n") if e]
    assert events[0] == "event: question\ndata: Oui, vas-y."
    assert events[1] == f"event: search\ndata: {QUERY}"
    assert events[2] == f"data: {server.SEARCH_ACCEPTED_TEXT} "  # complete sentence: spoken at once
    assert "data: Il neige." in events  # no double space
    assert fake.gemma_bodies == [] and fake.opener_bodies == []  # "oui" recognised directly
    (continuation,) = fake.chat_bodies
    assert "tools" not in continuation
    assert continuation["messages"][1]["content"].startswith(QUESTION)
    assert continuation["messages"][-1]["role"] == "tool" and "Neige légère" in continuation["messages"][-1]["content"]
    assert fake.search_bodies == [{"query": QUERY, "max_results": server.WEB_SEARCH_MAX_RESULTS}]
    assert stats["confirm_reply"] == "oui" and stats["search_queries"] == [QUERY]
    assert token not in server.PENDING_SEARCHES  # used once


@pytest.mark.anyio
async def test_declined_reply_says_ok_and_stops():
    token = server.add_pending_search(QUESTION, QUERY)
    fake = FakeLiteLLM([])
    body, stats = await collect_sse(fake, question="Non merci.", confirm_search=token)
    answer = [e for e in body.split("\n\n") if e.startswith("data: ") and e != "data: [DONE]"]
    assert answer == [f"data: {server.SEARCH_DECLINED_TEXT} "]
    assert fake.chat_bodies == [] and fake.search_bodies == [] and fake.opener_bodies == []
    assert stats["confirm_reply"] == "non" and "event: confirm" not in body


@pytest.mark.anyio
async def test_other_reply_is_handled_as_a_new_question():
    token = server.add_pending_search(QUESTION, QUERY)
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision="NON", reply_word="AUTRE")
    body, stats = await collect_sse(fake, question="Pourquoi le ciel est bleu ?", confirm_search=token)
    assert fake.gemma_bodies[0]["messages"][0]["content"] == server.SEARCH_REPLY_PROMPT
    assert fake.opener_bodies[0]["messages"][0]["content"].startswith(server.OPENER_PROMPT)
    assert "tools" not in fake.chat_bodies[0] and fake.search_bodies == []
    assert fake.chat_bodies[0]["messages"][1]["content"] == "Pourquoi le ciel est bleu ?"
    assert stats["confirm_reply"] == "autre" and "Réponse." in body


@pytest.mark.anyio
async def test_unknown_or_expired_token_is_ignored():
    token = server.add_pending_search(QUESTION, QUERY)
    server.PENDING_SEARCHES[token]["expires"] = 0
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision="NON")
    body, stats = await collect_sse(fake, question="Oui.", confirm_search=token)
    assert "confirm_reply" not in stats and server.SEARCH_ACCEPTED_TEXT not in body
    assert fake.opener_bodies[0]["messages"][0]["content"].startswith(server.OPENER_PROMPT)


@pytest.mark.anyio
async def test_no_search_decision_keeps_normal_opener_without_tool():
    fake = FakeLiteLLM([(200, content_chunks("La portance."))], decision="NON.")
    body, stats = await collect_sse(fake, question="Comment volent les avions ?")
    assert fake.opener_bodies[0]["messages"][0]["content"].startswith(server.OPENER_PROMPT)
    assert "tools" not in fake.chat_bodies[0]
    assert "event: search" not in body and "event: confirm" not in body
    assert "search_pending" not in stats and "search_decision_ms" in stats


@pytest.mark.anyio
async def test_decision_error_falls_back_to_normal_flow():
    fake = FakeLiteLLM([(200, content_chunks("Réponse."))], decision_status=500)
    body, stats = await collect_sse(fake)
    assert stats["web_search_error"].startswith("decision failed")
    assert fake.opener_bodies[0]["messages"][0]["content"].startswith(server.OPENER_PROMPT)
    assert "Réponse." in body and "event: confirm" not in body


@pytest.mark.parametrize("reply,expected", [
    ("Oui.", "oui"), ("Ouais, s'il te plaît.", "oui"), ("D’accord.", "oui"), ("OK", "oui"),
    ("Vas-y, cherche.", "oui"), ("Non merci.", "non"), ("Pas besoin.", "non"), ("Laisse faire.", "non"),
    ("Pourquoi le ciel est bleu ?", None), ("Oui mais avant dis-moi pourquoi le ciel est bleu", None),
])
def test_quick_reply(reply, expected):
    assert server.quick_reply(reply) == expected


def test_french_date():
    from datetime import date
    assert server.french_date(date(2026, 11, 18)) == "18 novembre 2026"
    assert server.french_date(date(2026, 12, 1)) == "1er décembre 2026"
