"""Afterglow: lights behind the TV."""

from __future__ import annotations

from pathlib import Path
from typing import Any

import voluptuous as vol

from homeassistant.components import websocket_api
from homeassistant.components.frontend import add_extra_js_url
from homeassistant.components.http import StaticPathConfig
from homeassistant.config_entries import ConfigEntryState
from homeassistant.const import Platform
from homeassistant.core import HomeAssistant, callback
from homeassistant.helpers import config_validation as cv, entity_registry as er
from homeassistant.helpers.typing import ConfigType
from homeassistant.loader import async_get_integration

from .coordinator import Afterglow, AfterglowEntry

DOMAIN = "afterglow"
PLATFORMS = [Platform.LIGHT, Platform.SELECT, Platform.SENSOR]
CONFIG_SCHEMA = cv.config_entry_only_config_schema(DOMAIN)


async def async_setup(hass: HomeAssistant, config: ConfigType) -> bool:
    """Offer the dashboard card and its live preview."""
    version = (await async_get_integration(hass, DOMAIN)).version
    # The version is part of the path, so browsers load both files again after an update.
    path = f"/afterglow/{version}"
    await hass.http.async_register_static_paths([StaticPathConfig(path, str(Path(__file__).parent / "card"), True)])
    add_extra_js_url(hass, f"{path}/afterglow-card.js")
    websocket_api.async_register_command(hass, preview)
    return True


async def async_setup_entry(hass: HomeAssistant, entry: AfterglowEntry) -> bool:
    """Connect to a board."""
    entry.runtime_data = Afterglow(hass, entry)
    await entry.runtime_data.async_config_entry_first_refresh()
    await hass.config_entries.async_forward_entry_setups(entry, PLATFORMS)
    return True


async def async_unload_entry(hass: HomeAssistant, entry: AfterglowEntry) -> bool:
    """Disconnect from a board."""
    return await hass.config_entries.async_unload_platforms(entry, PLATFORMS)


@websocket_api.websocket_command({vol.Required("type"): "afterglow/preview", vol.Required("entity_id"): cv.entity_id})
@callback
def preview(hass: HomeAssistant, connection: websocket_api.ActiveConnection, msg: dict[str, Any]) -> None:
    """Send what the LEDs show to a card, for as long as it is on screen."""
    entity = er.async_get(hass).async_get(msg["entity_id"])
    entry = hass.config_entries.async_get_entry(entity.config_entry_id) if entity and entity.config_entry_id else None
    if not entry or entry.domain != DOMAIN or entry.state is not ConfigEntryState.LOADED:
        connection.send_error(msg["id"], websocket_api.ERR_NOT_FOUND, "Afterglow is not connected")
        return
    connection.send_result(msg["id"])
    connection.subscriptions[msg["id"]] = entry.runtime_data.watch(
        lambda message: connection.send_message(websocket_api.event_message(msg["id"], message))
    )
