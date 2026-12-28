"""Adds a board, by address or found on the network."""

from __future__ import annotations

from typing import Any

import aiohttp
import voluptuous as vol

from homeassistant.config_entries import ConfigFlow, ConfigFlowResult
from homeassistant.const import CONF_HOST
from homeassistant.helpers.device_registry import format_mac
from homeassistant.helpers.service_info.dhcp import DhcpServiceInfo

from .coordinator import OldFirmware, read_info


class AfterglowConfigFlow(ConfigFlow, domain="afterglow"):
    """Asks for the address and checks it."""

    _host = ""

    async def _check(self, host: str) -> tuple[dict[str, Any] | None, str]:
        try:
            return await read_info(self.hass, host), ""
        except OldFirmware:
            return None, "old_firmware"
        except (aiohttp.ClientError, TimeoutError, ValueError):
            return None, "cannot_connect"

    async def _form(self, step: str, user_input: dict[str, Any] | None, before: str) -> ConfigFlowResult:
        errors = {}
        if user_input is not None:
            host = user_input[CONF_HOST].strip().removeprefix("http://").rstrip("/")
            info, problem = await self._check(host)
            if info:
                await self.async_set_unique_id(format_mac(info["id"]))
                if step == "reconfigure":
                    self._abort_if_unique_id_mismatch(reason="other_board")
                    return self.async_update_reload_and_abort(self._get_reconfigure_entry(), data_updates={CONF_HOST: host})
                self._abort_if_unique_id_configured(updates={CONF_HOST: host})
                return self.async_create_entry(title="Afterglow", data={CONF_HOST: host})
            errors["base"] = problem
            before = host
        return self.async_show_form(step_id=step, data_schema=vol.Schema({vol.Required(CONF_HOST, default=before): str}), errors=errors)

    async def async_step_user(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        """Ask for the address."""
        return await self._form("user", user_input, "")

    async def async_step_reconfigure(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        """Change the address."""
        return await self._form("reconfigure", user_input, self._get_reconfigure_entry().data[CONF_HOST])

    async def async_step_dhcp(self, discovery_info: DhcpServiceInfo) -> ConfigFlowResult:
        """Handle a board that was seen on the network, also when its address changed."""
        await self.async_set_unique_id(format_mac(discovery_info.macaddress))
        self._abort_if_unique_id_configured(updates={CONF_HOST: discovery_info.ip})
        info, problem = await self._check(discovery_info.ip)
        if not info:
            return self.async_abort(reason=problem)
        self._host = discovery_info.ip
        self.context["title_placeholders"] = {"name": "Afterglow"}
        return await self.async_step_confirm()

    async def async_step_confirm(self, user_input: dict[str, Any] | None = None) -> ConfigFlowResult:
        """Ask before adding a board that was found."""
        if user_input is not None:
            return self.async_create_entry(title="Afterglow", data={CONF_HOST: self._host})
        self._set_confirm_only()
        return self.async_show_form(step_id="confirm", description_placeholders={"host": self._host})
