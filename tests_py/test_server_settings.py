"""server_settings(): listen host, port and reload from the environment."""
import pytest

import server


def test_defaults_are_the_development_ones():
    assert server.server_settings({}) == ("0.0.0.0", 8080, True)


def test_custom_host_and_port():
    assert server.server_settings({"SERVER_HOST": "127.0.0.1", "SERVER_PORT": "8081"}) == ("127.0.0.1", 8081, True)


@pytest.mark.parametrize("value", ["0", "false", "No", "", "  "])
def test_reload_off_values(value):
    assert server.server_settings({"SERVER_RELOAD": value})[2] is False


@pytest.mark.parametrize("value", ["1", "true", "yes"])
def test_reload_on_values(value):
    assert server.server_settings({"SERVER_RELOAD": value})[2] is True


def test_service_marker_forces_reload_off():
    assert server.server_settings({"SERVER_RELOAD": "1", "GEMMA4_SERVICE": "1"})[2] is False


@pytest.mark.parametrize("value", ["abc", "0", "65536", "-1", "80.5"])
def test_invalid_port_names_the_setting_and_value(value):
    with pytest.raises(ValueError, match="SERVER_PORT") as e:
        server.server_settings({"SERVER_PORT": value})
    assert repr(value) in str(e.value)
