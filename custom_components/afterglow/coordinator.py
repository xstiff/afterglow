"""Talks to the Afterglow board."""

from __future__ import annotations

import asyncio
import base64
from collections.abc import Callable
from datetime import timedelta
import logging
from typing import Any

import aiohttp

from homeassistant.config_entries import ConfigEntry
from homeassistant.const import CONF_HOST
from homeassistant.core import HomeAssistant, callback
from homeassistant.exceptions import HomeAssistantError
from homeassistant.helpers.aiohttp_client import async_get_clientsession
from homeassistant.helpers.update_coordinator import DataUpdateCoordinator, UpdateFailed

_LOGGER = logging.getLogger(__name__)
TIMEOUT = aiohttp.ClientTimeout(total=5)
PREVIEW_SECONDS = 0.1

type AfterglowEntry = ConfigEntry[Afterglow]


class OldFirmware(Exception):
    """The board answers, but cannot be controlled from here yet."""


async def read_info(hass: HomeAssistant, host: str) -> dict[str, Any]:
    """Return what the board says about itself."""
    async with async_get_clientsession(hass).get(f"http://{host}/api/info", timeout=TIMEOUT) as r:
        r.raise_for_status()
        info = await r.json()
    if not isinstance(info, dict) or "maxLeds" not in info:
        raise ValueError("not an Afterglow board")
    if "modes" not in info:
        raise OldFirmware
    return info


class Afterglow(DataUpdateCoordinator[dict[str, Any]]):
    """Keeps the state of one board, and its preview while someone looks at it."""

    def __init__(self, hass: HomeAssistant, entry: AfterglowEntry) -> None:
        super().__init__(hass, _LOGGER, config_entry=entry, name="Afterglow", update_interval=timedelta(seconds=3))
        self.host: str = entry.data[CONF_HOST]
        self.session = async_get_clientsession(hass)
        self._viewers: list[Callable[[dict[str, Any]], None]] = []
        self._preview: asyncio.Task[None] | None = None

    async def _async_update_data(self) -> dict[str, Any]:
        try:
            return await read_info(self.hass, self.host)
        except OldFirmware as err:
            raise UpdateFailed("The Afterglow firmware is too old") from err
        except (aiohttp.ClientError, TimeoutError, ValueError) as err:
            raise UpdateFailed(f"No answer from {self.host}: {err}") from err

    async def change(self, **change: Any) -> None:
        """Change the mode, the light or both."""
        try:
            async with self.session.post(
                f"http://{self.host}/api/mode",
                json=change,
                headers={"Origin": f"http://{self.host}"},  # the board only listens to its own page and to this
                timeout=TIMEOUT,
            ) as r:
                r.raise_for_status()
        except (aiohttp.ClientError, TimeoutError) as err:
            raise HomeAssistantError(f"Afterglow did not accept the change: {err}") from err
        await self.async_request_refresh()

    @callback
    def watch(self, viewer: Callable[[dict[str, Any]], None]) -> Callable[[], None]:
        """Send the preview to a viewer until the returned function is called."""
        self._viewers.append(viewer)
        if self._preview:
            self._preview.cancel()  # start again, so the new viewer gets the layout too
        self._preview = self.config_entry.async_create_background_task(self.hass, self._send_preview(), "afterglow preview")

        @callback
        def stop() -> None:
            if viewer in self._viewers:
                self._viewers.remove(viewer)
            if not self._viewers and self._preview:
                self._preview.cancel()
                self._preview = None

        return stop

    async def _send_preview(self) -> None:
        layout_of = leds = None
        while True:
            try:
                changed = (self.data or {}).get("settings")
                if changed != layout_of:
                    async with self.session.get(f"http://{self.host}/api/settings", timeout=TIMEOUT) as r:
                        layout = await r.json()
                    layout_of = changed
                    self._send({"layout": layout})
                async with self.session.get(f"http://{self.host}/api/leds", timeout=TIMEOUT) as r:
                    r.raise_for_status()
                    now = await r.read()
                if now != leds:
                    leds = now
                    self._send({"leds": base64.b64encode(now).decode()})
            except (aiohttp.ClientError, TimeoutError, ValueError):
                if leds is not None:
                    leds = None
                    self._send({"leds": ""})
                await asyncio.sleep(3)
            await asyncio.sleep(PREVIEW_SECONDS)

    @callback
    def _send(self, message: dict[str, Any]) -> None:
        for viewer in list(self._viewers):
            viewer(message)
