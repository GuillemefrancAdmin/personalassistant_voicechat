"""Web search plumbing: settings, LiteLLM search call, results text, tool-call
stream parsing, date sentence (openspec change add-relay-web-search)."""
import json
import pathlib
from datetime import date

import httpx
import pytest

import server

FIXTURES = pathlib.Path(__file__).parent / "fixtures"


@pytest.fixture
def anyio_backend():
    return "asyncio"


# --- 3.2 settings -----------------------------------------------------------

def test_search_not_offered_when_tool_empty(monkeypatch):
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "")
    assert server.web_search_offered(relay=True, requested=True) is False


def test_search_offered_only_with_relay_and_option(monkeypatch):
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")
    assert server.web_search_offered(relay=True, requested=True) is True
    assert server.web_search_offered(relay=False, requested=True) is False
    assert server.web_search_offered(relay=True, requested=False) is False


def test_default_limits():
    assert server.WEB_SEARCH_MAX_RESULTS == 5 or server.WEB_SEARCH_MAX_RESULTS > 0
    assert server.WEB_SEARCH_MAX_CALLS >= 1


# --- 3.3 search call and results text ----------------------------------------

def _client(handler):
    return httpx.AsyncClient(transport=httpx.MockTransport(handler))


RESULTS = [
    {"title": "Météo Montréal - MétéoMédia", "url": "https://www.meteomedia.com/fr/montreal", "snippet": "Neige légère, -3 °C.", "date": "2026-11-18T06:00:00"},
    {"title": "Broken redirect", "url": "http:///go/v1/abc", "snippet": "no host"},
    {"title": "Météo Montréal - MétéoMédia", "url": "https://www.meteomedia.com/dup", "snippet": "same title"},
    {"title": "Environnement Canada", "url": "https://meteo.gc.ca/montreal", "snippet": "Avertissement de neige."},
] + [{"title": f"Site {i}", "url": f"https://site{i}.example/x", "snippet": "s"} for i in range(10)]


@pytest.mark.anyio
async def test_search_success(monkeypatch):
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")
    seen = {}

    def handler(request):
        seen["url"] = str(request.url)
        seen["body"] = json.loads(request.content)
        seen["auth"] = request.headers.get("authorization")
        return httpx.Response(200, json={"results": RESULTS, "object": "search"})

    async with _client(handler) as c:
        text, kept, error = await server.run_web_search(c, "météo Montréal")
    assert seen["url"].endswith("/search/web-search")
    assert seen["body"] == {"query": "météo Montréal", "max_results": server.WEB_SEARCH_MAX_RESULTS}
    assert seen["auth"] == f"Bearer {server.LITELLM_API_KEY}"
    assert error is None
    assert kept == server.WEB_SEARCH_MAX_RESULTS  # 47-style lists are cut by the app
    assert "« météo Montréal »" in text
    assert "(2026-11-18) [meteomedia.com]" in text
    assert "Broken redirect" not in text and "same title" not in text


@pytest.mark.anyio
async def test_search_error_status(monkeypatch):
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")
    async with _client(lambda r: httpx.Response(500, text="boom")) as c:
        text, kept, error = await server.run_web_search(c, "q")
    assert kept == 0 and error.startswith("HTTP 500")
    assert "n'a pas fonctionné" in text and "Réponds avec ce que tu sais" in text


@pytest.mark.anyio
async def test_search_timeout(monkeypatch):
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")

    def handler(request):
        raise httpx.ReadTimeout("slow", request=request)

    async with _client(handler) as c:
        text, kept, error = await server.run_web_search(c, "q")
    assert (kept, error) == (0, "timeout")
    assert "délai dépassé" in text


@pytest.mark.anyio
async def test_search_no_results(monkeypatch):
    monkeypatch.setattr(server, "WEB_SEARCH_TOOL", "web-search")
    async with _client(lambda r: httpx.Response(200, json={"results": [{"title": "x", "url": "http:///go/1"}]})) as c:
        text, kept, error = await server.run_web_search(c, "rien")
    assert (kept, error) == (0, "no results")
    assert "n'a rien trouvé pour « rien »" in text


def test_results_text_is_capped(monkeypatch):
    monkeypatch.setattr(server, "WEB_SEARCH_MAX_RESULTS", 50)
    many = [{"title": f"T{i}", "url": f"https://s{i}.ex/", "snippet": "x" * 400} for i in range(40)]
    text, kept = server.format_search_results("q", many)
    assert len(text) < server.WEB_SEARCH_RESULTS_MAX_CHARS + 200
    assert 0 < kept < 40


# --- 3.4 streamed tool calls ------------------------------------------------

def _deltas(chunks):
    for raw in chunks:
        choices = json.loads(raw).get("choices") or []
        if choices:
            yield choices[0].get("delta") or {}


def test_accumulate_recorded_tool_call_stream():
    rec = json.loads((FIXTURES / "recorded_streams.json").read_text(encoding="utf-8"))
    calls = {}
    for d in _deltas(rec["tool_call_stream"]):
        server.accumulate_tool_calls(calls, d.get("tool_calls"))
    assert list(calls) == [0]
    assert calls[0]["name"] == "web_search"
    assert calls[0]["id"]
    assert server.tool_call_query(calls[0]["arguments"], "fallback") == "météo Montréal 18 novembre 2026"


def test_recorded_content_stream_has_no_tool_calls():
    rec = json.loads((FIXTURES / "recorded_streams.json").read_text(encoding="utf-8"))
    calls = {}
    for d in _deltas(rec["content_stream"]):
        server.accumulate_tool_calls(calls, d.get("tool_calls"))
    assert calls == {}


def test_two_tool_calls_in_one_response():
    calls = {}
    server.accumulate_tool_calls(calls, [{"index": 0, "id": "a", "function": {"name": "web_search", "arguments": '{"query":'}}])
    server.accumulate_tool_calls(calls, [{"index": 1, "id": "b", "function": {"name": "web_search", "arguments": '{"query":"deux"}'}}])
    server.accumulate_tool_calls(calls, [{"index": 0, "function": {"arguments": '"un"}'}}])
    assert server.tool_call_query(calls[0]["arguments"], "") == "un"
    assert server.tool_call_query(calls[1]["arguments"], "") == "deux"
    assert (calls[0]["id"], calls[1]["id"]) == ("a", "b")


def test_malformed_arguments_fall_back():
    assert server.tool_call_query('{"query": "prix essence', "question") == '"query": "prix essence'
    assert server.tool_call_query("", "la question") == "la question"
    assert server.tool_call_query('{"query": ""}', "la question") == '"query": ""'


# --- 3.5 date sentence --------------------------------------------------------

def test_french_date_sentence():
    assert server.french_date_sentence(date(2026, 11, 18)) == "Nous sommes le mercredi 18 novembre 2026."
    assert server.french_date_sentence(date(2027, 8, 1)) == "Nous sommes le dimanche 1er août 2027."
