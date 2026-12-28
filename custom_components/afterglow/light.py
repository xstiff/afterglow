"""The strip as a normal light, with patterns."""

from typing import Any

from homeassistant.components.light import ATTR_BRIGHTNESS, ATTR_EFFECT, ATTR_RGB_COLOR, ColorMode, LightEntity, LightEntityFeature
from homeassistant.core import HomeAssistant
from homeassistant.helpers.entity_platform import AddConfigEntryEntitiesCallback

from .coordinator import AfterglowEntry
from .entity import AfterglowEntity

PARALLEL_UPDATES = 1


async def async_setup_entry(hass: HomeAssistant, entry: AfterglowEntry, async_add_entities: AddConfigEntryEntitiesCallback) -> None:
    """Add the light."""
    async_add_entities([StripLight(entry.runtime_data, "light")])


class StripLight(AfterglowEntity, LightEntity):
    """On while the mode is light."""

    _attr_name = None  # it is the device itself
    _attr_color_mode = ColorMode.RGB
    _attr_supported_color_modes = {ColorMode.RGB}
    _attr_supported_features = LightEntityFeature.EFFECT

    @property
    def is_on(self) -> bool:
        """Return whether the strip is used as a light."""
        return self.coordinator.data["mode"] == "light"

    @property
    def brightness(self) -> int:
        """Return the brightness from 0 to 255."""
        return round(self.coordinator.data["light"]["brightness"] * 2.55)

    @property
    def rgb_color(self) -> tuple[int, int, int]:
        """Return the colour."""
        red, green, blue = (round(v) for v in self.coordinator.data["light"]["color"])
        return red, green, blue

    @property
    def effect_list(self) -> list[str]:
        """Return the patterns the board has."""
        return self.coordinator.data["effects"]

    @property
    def effect(self) -> str:
        """Return the pattern."""
        return self.coordinator.data["light"]["effect"]

    async def async_turn_on(self, **kwargs: Any) -> None:
        """Use the strip as a light."""
        light: dict[str, Any] = {}
        if ATTR_BRIGHTNESS in kwargs:
            light["brightness"] = max(1, round(kwargs[ATTR_BRIGHTNESS] / 2.55))
        if ATTR_RGB_COLOR in kwargs:
            light["color"] = list(kwargs[ATTR_RGB_COLOR])
        if ATTR_EFFECT in kwargs:
            light["effect"] = kwargs[ATTR_EFFECT]
        await self.coordinator.change(mode="light", **({"light": light} if light else {}))

    async def async_turn_off(self, **kwargs: Any) -> None:
        """Turn the light off, but leave the TV or an add-on alone."""
        if self.is_on:
            await self.coordinator.change(mode="off")
