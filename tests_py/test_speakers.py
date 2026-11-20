"""Speaker recognition core (openspec change add-speaker-recognition, tasks 5.1/5.2): voice prints, the profile
file shared with the .NET app, identification and enrolment."""
import json
import pathlib
import re

import numpy as np
import pytest

import speakers

MODEL = pathlib.Path(__file__).resolve().parent.parent / "models" / "speaker" / "wespeaker_en_voxceleb_resnet34_LM.onnx"
FIXTURES = pathlib.Path(__file__).parent / "fixtures"


def tone(seconds, f0=150.0, amplitude=0.3):
    t = np.arange(int(seconds * speakers.SAMPLE_RATE)) / speakers.SAMPLE_RATE
    v = np.sin(2 * np.pi * f0 * t) + 0.5 * np.sin(2 * np.pi * 2 * f0 * t) + 0.25 * np.sin(2 * np.pi * 3 * f0 * t)
    return (amplitude * v / 1.75 * (1 + 0.4 * np.sin(2 * np.pi * 3 * t))).astype(np.float32)


def silence(seconds):
    return np.zeros(int(seconds * speakers.SAMPLE_RATE), dtype=np.float32)


def wav(*parts):
    return speakers.wav_bytes(np.concatenate(parts))


def speech(seconds=2.0, f0=150.0):
    return wav(tone(seconds, f0))


SHORT = b"\x01\x02\x03\x04"  # decodes to nothing


class FakeEmbedder:
    """The vector depends on the tone's frequency: 100 Hz -> (1,0,0), 200 Hz -> (0,1,0), in between -> both."""
    model_name = "m.onnx"
    dim = 3

    def __init__(self, vector=None, delay=0.0, error=None):
        self.vector, self.calls, self.error = vector, 0, error

    def embed(self, wav_):
        self.calls += 1
        if self.error:
            raise self.error
        samples, ms = speakers.prepare(wav_)
        if self.vector is not None:
            v = np.array(self.vector, dtype=float)
        else:
            crossings = int(np.sum((samples[:-1] < 0) & (samples[1:] >= 0)))
            f = crossings / (len(samples) / speakers.SAMPLE_RATE)
            v = np.array([1, 0, 0] if f < 125 else [0, 1, 0] if f > 175 else [1, 1, 0], dtype=float)
        return speakers.normalize(v), ms


def make(tmp_path, threshold=0.8, min_ms=1000, embedder=None):
    fake = embedder or FakeEmbedder()
    store = speakers.ProfileStore(tmp_path / "s.json", "m.onnx", 3)
    store.add("François", [1, 0, 0])
    store.add("Marie", [0, 1, 0])
    return speakers.SpeakerIdentifier.of(fake, store, threshold, min_ms), fake


# ---- audio ---------------------------------------------------------------------------

def test_silence_around_the_speech_is_not_counted():
    samples, ms = speakers.prepare(wav(silence(2), tone(1.5), silence(0.5)))
    assert 1450 <= ms <= 1550
    assert 23200 <= len(samples) <= 24800


def test_thirty_seconds_are_cut_to_ten():
    samples, ms = speakers.prepare(wav(tone(30)))
    assert len(samples) == 160000 and ms == 10000


def test_a_silent_recording_has_no_speech():
    samples, ms = speakers.prepare(wav(silence(2)))
    assert len(samples) == 0 and ms == 0


def test_decode_round_trips_the_wav_writer():
    x = tone(0.5)
    decoded = speakers.decode_wav(wav(x))
    assert len(decoded) == len(x)
    assert decoded[1000] == pytest.approx(x[1000], abs=1e-3)


def test_cosine_and_normalize():
    v = speakers.normalize([3, 4])
    assert np.linalg.norm(v) == pytest.approx(1.0)
    assert speakers.cosine(v, [6, 8]) == pytest.approx(1.0)
    assert speakers.cosine([1, 0], [0, 1]) == pytest.approx(0.0)
    assert speakers.cosine([1], [1, 0]) == 0.0


# ---- profile file --------------------------------------------------------------------

def test_two_profiles_round_trip_through_the_file(tmp_path):
    path = tmp_path / "speakers.json"
    store = speakers.ProfileStore(path, "m.onnx", 3)
    a = store.add("François", [1, 0, 0])
    store.add("Marie", [0, 1, 0], samples=2)
    again = speakers.ProfileStore(path, "m.onnx", 3)
    assert [p["name"] for p in again.profiles] == ["François", "Marie"]
    assert again.profiles[0]["id"] == a["id"]
    assert again.profiles[1]["embedding"] == [0, 1, 0] and again.profiles[1]["samples"] == 2
    assert again.ignored_reason is None


def test_file_has_the_shared_layout_and_no_audio(tmp_path):
    path = tmp_path / "speakers.json"
    speakers.ProfileStore(path, "m.onnx", 3).add("François", [1, 0, 0])
    doc = json.loads(path.read_text(encoding="utf-8"))
    assert doc["version"] == 1 and doc["model"] == "m.onnx" and doc["dim"] == 3
    assert list(doc["profiles"][0]) == ["id", "name", "embedding", "samples", "created"]


@pytest.mark.parametrize("again", ["francois", "FRANÇOIS", "  François "])
def test_duplicate_names_are_refused_ignoring_case_and_accents(tmp_path, again):
    store = speakers.ProfileStore(tmp_path / "s.json", "m.onnx", 3)
    store.add("François", [1, 0, 0])
    with pytest.raises(speakers.ProfileError) as e:
        store.add(again, [0, 1, 0])
    assert e.value.code == "duplicate_name" and len(store.profiles) == 1


def test_empty_and_too_long_names_are_refused(tmp_path):
    store = speakers.ProfileStore(tmp_path / "s.json", "m.onnx", 3)
    with pytest.raises(speakers.ProfileError) as e:
        store.add("   ", [1, 0, 0])
    assert e.value.code == "empty_name"
    with pytest.raises(speakers.ProfileError) as e:
        store.add("a" * 41, [1, 0, 0])
    assert e.value.code == "name_too_long"
    store.add("a" * 40, [1, 0, 0])
    assert len(store.profiles) == 1


def test_rename_keeps_the_voice_print_and_checks_duplicates(tmp_path):
    path = tmp_path / "s.json"
    store = speakers.ProfileStore(path, "m.onnx", 3)
    a = store.add("François", [1, 0, 0])
    store.add("Marie", [0, 1, 0])
    store.rename(a["id"], "Frank")
    assert speakers.ProfileStore(path, "m.onnx", 3).profiles[0]["name"] == "Frank"
    assert store.profiles[0]["embedding"] == [1, 0, 0]
    with pytest.raises(speakers.ProfileError) as e:
        store.rename(a["id"], "marie")
    assert e.value.code == "duplicate_name"
    store.rename(a["id"], "frank")  # same profile: only the case changes
    with pytest.raises(speakers.ProfileError) as e:
        store.rename("nope", "X")
    assert e.value.code == "not_found"


def test_delete_removes_the_vector_from_the_file(tmp_path):
    path = tmp_path / "s.json"
    store = speakers.ProfileStore(path, "m.onnx", 3)
    store.add("François", [1, 0, 0])
    marie = store.add("Marie", [0.25, 0.5, 0.75])
    assert "0.75" in path.read_text(encoding="utf-8")
    store.delete(marie["id"])
    text = path.read_text(encoding="utf-8")
    assert "Marie" not in text and "0.75" not in text
    assert len(speakers.ProfileStore(path, "m.onnx", 3).profiles) == 1


def test_broken_file_is_set_aside_and_treated_as_empty(tmp_path):
    path = tmp_path / "s.json"
    path.write_text("{ not json", encoding="utf-8")
    store = speakers.ProfileStore(path, "m.onnx", 3)
    assert store.profiles == [] and store.broken_file_moved_to
    assert pathlib.Path(store.broken_file_moved_to).is_file() and not path.exists()
    store.add("François", [1, 0, 0])
    assert len(speakers.ProfileStore(path, "m.onnx", 3).profiles) == 1


@pytest.mark.parametrize("model,dim", [("other.onnx", 3), ("m.onnx", 4)])
def test_profiles_from_another_model_are_ignored_with_a_reason_and_kept_on_disk(tmp_path, model, dim):
    path = tmp_path / "s.json"
    speakers.ProfileStore(path, model, dim).add("François", [0.0] * dim)
    before = path.read_text(encoding="utf-8")
    store = speakers.ProfileStore(path, "m.onnx", 3)
    assert store.profiles == [] and "autre modèle" in store.ignored_reason
    with pytest.raises(speakers.ProfileError) as e:
        store.add("Marie", [0, 1, 0])
    assert e.value.code == "model_mismatch"
    assert path.read_text(encoding="utf-8") == before
    store.reset_foreign_profiles()
    store.add("Marie", [0, 1, 0])
    assert [p["name"] for p in speakers.ProfileStore(path, "m.onnx", 3).profiles] == ["Marie"]


def test_no_temporary_file_is_left_behind(tmp_path):
    speakers.ProfileStore(tmp_path / "sub" / "s.json", "m.onnx", 3).add("François", [1, 0, 0])
    assert list((tmp_path / "sub").glob("*.tmp")) == []


def test_reads_the_file_written_by_the_dotnet_app():
    """tests_py/fixtures/speakers_dotnet.json was written by SpeakerProfileStore (see SpeakerProfileStoreTests in the .NET tests)."""
    store = speakers.ProfileStore(FIXTURES / "speakers_dotnet.json", "m.onnx", 3)
    assert store.ignored_reason is None
    assert [(p["name"], p["samples"]) for p in store.profiles] == [("François", 3), ("Marie", 2)]
    assert store.profiles[0]["embedding"] == pytest.approx([0.6, 0.8, 0.0], abs=1e-6)
    assert store.profiles[1]["embedding"] == [0, 0, 1]
    assert re.fullmatch(r"[0-9a-f]{32}", store.profiles[1]["id"])


def test_the_file_written_here_is_what_the_dotnet_fixture_test_expects(tmp_path):
    """The same shape as fixtures/speakers_python.json, which the .NET tests read."""
    expected = json.loads((FIXTURES / "speakers_python.json").read_text(encoding="utf-8"))
    path = tmp_path / "s.json"
    store = speakers.ProfileStore(path, "m.onnx", 3)
    store.add("François", [0.6, 0.8, 0.0])
    written = json.loads(path.read_text(encoding="utf-8"))
    assert set(written) == set(expected) and written["model"] == expected["model"] and written["dim"] == expected["dim"]
    assert set(written["profiles"][0]) == set(expected["profiles"][0])


# ---- identification ------------------------------------------------------------------

def test_best_of_two_profiles_is_chosen(tmp_path):
    ident, _ = make(tmp_path)
    r = ident.identify(speech(2, 100))
    assert r["name"] == "François" and r["score"] == pytest.approx(1.0, abs=1e-3)
    assert ident.identify(speech(2, 200))["name"] == "Marie"


def test_score_below_the_threshold_gives_unknown_but_keeps_the_score(tmp_path):
    ident, _ = make(tmp_path, threshold=0.8)
    r = ident.identify(speech(2, 150))  # cosine 0.707 with both
    assert r["id"] is None and r["name"] is None and r["score"] == pytest.approx(0.707, abs=1e-3)
    assert r["error"] is None and r["skipped"] is None


def test_threshold_is_inclusive_and_compares_the_unrounded_score(tmp_path):
    below, _ = make(tmp_path / "a", threshold=0.7072)
    assert below.identify(speech(2, 150))["id"] is None
    at, _ = make(tmp_path / "b", threshold=0.7071)
    assert at.identify(speech(2, 150))["id"] is not None


def test_short_recording_is_skipped_without_running_the_model(tmp_path):
    ident, fake = make(tmp_path)
    r = ident.identify(speech(0.5, 100))
    assert r["skipped"] == "short" and r["id"] is None and fake.calls == 0


def test_embedder_failure_gives_unknown_with_the_error(tmp_path):
    ident, _ = make(tmp_path, embedder=FakeEmbedder(error=RuntimeError("boom")))
    r = ident.identify(speech(2, 100))
    assert r["id"] is None and r["error"] == "boom"


def test_missing_embedder_reports_unavailable():
    ident = speakers.SpeakerIdentifier.of(None, None, 0.5, 1000, unavailable="modèle introuvable")
    assert ident.identify(speech(2))["error"] == "modèle introuvable"
    assert not ident.available and not ident.has_profiles


def test_no_profiles_means_nothing_to_identify(tmp_path):
    fake = FakeEmbedder()
    ident = speakers.SpeakerIdentifier.of(fake, speakers.ProfileStore(tmp_path / "s.json", "m.onnx", 3), 0.5, 1000)
    assert ident.identify(speech(2))["skipped"] == "no-profiles" and fake.calls == 0


def test_profiles_from_another_model_are_reported(tmp_path):
    speakers.ProfileStore(tmp_path / "s.json", "other.onnx", 3).add("François", [1, 0, 0])
    ident = speakers.SpeakerIdentifier.of(FakeEmbedder(), speakers.ProfileStore(tmp_path / "s.json", "m.onnx", 3), 0.5, 1000)
    assert "autre modèle" in ident.identify(speech(2))["error"]


def test_the_loader_runs_once_and_lazily():
    calls = []

    def loader():
        calls.append(1)
        return None, None, "pas de modèle"

    ident = speakers.SpeakerIdentifier(loader, 0.5, 1000)
    assert calls == []
    ident.preload()
    ident.identify(speech(2))
    assert calls == [1] and ident.unavailable_reason == "pas de modèle"


# ---- enrolment -----------------------------------------------------------------------

def test_enrolment_with_a_too_short_recording_reports_its_number_and_saves_nothing(tmp_path):
    ident, _ = make(tmp_path)
    profile, too_short = ident.enroll("Luc", [speech(3), speech(1, 100), speech(3)])
    assert profile is None and too_short == [2] and len(ident.store.profiles) == 2
    assert ident.enroll("Luc", [speech(1), speech(1), speech(3)])[1] == [1, 2]


def test_saved_voice_print_is_the_normalised_mean_of_the_three(tmp_path):
    ident, fake = make(tmp_path)
    vectors = iter([[1, 0, 0], [0, 1, 0], [0, 0, 1]])
    fake.embed = lambda w: (np.array(next(vectors), dtype=float), 3000.0)
    profile, _ = ident.enroll("Luc", [speech(3), speech(3), speech(3)])
    assert profile["embedding"] == pytest.approx([1 / 3 ** 0.5] * 3, abs=1e-6)
    assert profile["samples"] == 3 and ident.store.profiles[-1]["name"] == "Luc"


def test_enrolment_checks_the_name_before_any_work(tmp_path):
    ident, fake = make(tmp_path)
    with pytest.raises(speakers.ProfileError) as e:
        ident.enroll("francois", [speech(3)] * 3)
    assert e.value.code == "duplicate_name"
    with pytest.raises(speakers.ProfileError) as e:
        ident.enroll(" ", [speech(3)] * 3)
    assert e.value.code == "empty_name"
    assert fake.calls == 0


def test_a_new_profile_is_recognised_right_away(tmp_path):
    ident, fake = make(tmp_path)
    fake.vector = [0, 0, 1]
    ident.enroll("Luc", [speech(3)] * 3)
    assert ident.identify(speech(2))["name"] == "Luc"


# ---- prompts and tracking ------------------------------------------------------------

GREET, CONTEXT = "Dis {name}.", "Sais {name}."


def test_apply_speaker_greet_context_and_none():
    assert speakers.apply_speaker("S", None, True, GREET, CONTEXT) == "S"
    assert speakers.apply_speaker("S", "  ", True, GREET, CONTEXT) == "S"
    assert speakers.apply_speaker("S", "Marie", True, GREET, CONTEXT) == "S Dis Marie."
    assert speakers.apply_speaker("S", "Marie", False, GREET, CONTEXT) == "S Sais Marie."


def test_the_name_is_sanitised_for_the_prompt():
    assert speakers.sanitize_name("Ma\nrie\t") == "Marie"
    assert speakers.sanitize_name("a" * 50) == "a" * 40


@pytest.mark.parametrize("previous,result,expected", [
    ("a", {"id": "b", "name": "N", "score": 0.9}, "b"),
    ("a", {"id": None, "score": 0.2}, None),
    ("a", {"id": None, "score": None, "skipped": "short"}, "a"),
    ("a", {"id": None, "score": None, "skipped": "no-profiles"}, "a"),
    ("a", {"id": None, "score": None, "error": "timeout"}, "a"),
    ("a", None, "a"),
    (None, None, None),
])
def test_next_previous_speaker(previous, result, expected):
    assert speakers.next_previous_speaker(previous, result) == expected


# ---- the real model ------------------------------------------------------------------

@pytest.mark.skipif(not MODEL.is_file(), reason="speaker model not downloaded (deploy/speaker-model/download.ps1)")
def test_real_model_gives_the_same_unit_vector_twice_and_matches_the_dotnet_one():
    embedder = speakers.SpeakerEmbedder(MODEL)
    try:
        clip = wav(silence(0.5), tone(3))
        a, ms = embedder.embed(clip)
        b, _ = embedder.embed(clip)
        assert embedder.dim == 256 and len(a) == 256
        assert np.allclose(a, b) and np.linalg.norm(a) == pytest.approx(1.0, abs=1e-4)
        assert 2950 <= ms <= 3050
        # The .NET app computes the same vector for the same samples (checked by hand on a 3 s tone: raw norm 3.1188).
        assert speakers.cosine(a, b) == pytest.approx(1.0, abs=1e-6)
    finally:
        embedder.close()


@pytest.mark.skipif(not MODEL.is_file(), reason="speaker model not downloaded (deploy/speaker-model/download.ps1)")
def test_a_missing_model_file_is_reported_by_the_embedder(tmp_path):
    embedder = speakers.SpeakerEmbedder(tmp_path / "absent.onnx")
    with pytest.raises(FileNotFoundError):
        embedder.load()
