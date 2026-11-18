"""Allowed voices (VOICE_STUDIO_VOICES): /voices filtering and /speak's voice."""
import pytest

import server

VOICES = [
    {"id": "3e46a72a", "name": "Male-standard", "type": "profile", "language": "Auto"},
    {"id": "b55cfbdd", "name": "female-standard", "type": "profile", "language": "Auto"},
    {"id": "demo0001", "name": "Demo Voice", "type": "profile", "language": "English"},
    {"id": "alloy", "name": "alloy", "type": "openai_alias", "language": ""},
]


@pytest.fixture
def anyio_backend():
    return "asyncio"


def test_no_list_keeps_every_voice():
    items, default = server.filter_voices(VOICES, [], "alloy")
    assert items == VOICES and default == "alloy"


def test_keeps_wanted_voices_in_wanted_order():
    items, default = server.filter_voices(VOICES, ["female-standard", "Male-standard"], "3e46a72a")
    assert [v["name"] for v in items] == ["female-standard", "Male-standard"]
    assert default == "3e46a72a"


def test_match_by_id_and_name_case_insensitive():
    items, _ = server.filter_voices(VOICES, ["MALE-STANDARD", "b55cfbdd"], "x")
    assert [v["id"] for v in items] == ["3e46a72a", "b55cfbdd"]


def test_default_outside_list_becomes_first_allowed():
    _, default = server.filter_voices(VOICES, ["female-standard", "Male-standard"], "alloy")
    assert default == "b55cfbdd"


def test_none_found_falls_back_to_all():
    items, default = server.filter_voices(VOICES, ["nope"], "alloy")
    assert items == VOICES and default == "alloy"


@pytest.mark.anyio
async def test_speak_voice_is_restricted(monkeypatch):
    monkeypatch.setattr(server, "VOICE_STUDIO_VOICES", ["female-standard", "Male-standard"])
    monkeypatch.setattr(server, "ALLOWED_VOICES", {"ids": {"3e46a72a", "b55cfbdd"}, "default": "3e46a72a"})
    assert await server.allowed_voice("b55cfbdd") == "b55cfbdd"
    assert await server.allowed_voice("alloy") == "3e46a72a"
    assert await server.allowed_voice(None) == "3e46a72a"


@pytest.mark.anyio
async def test_speak_voice_unrestricted_without_list(monkeypatch):
    monkeypatch.setattr(server, "VOICE_STUDIO_VOICES", [])
    monkeypatch.setattr(server, "VOICE_STUDIO_VOICE", "default")
    assert await server.allowed_voice("alloy") == "alloy"
    assert await server.allowed_voice(None) == "default"
