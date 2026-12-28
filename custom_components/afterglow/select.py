"""Chooses what lights the strip."""

from homeassistant.components.select import SelectEntity
from homeassistant.core import HomeAssistant
from homeassistant.helpers.entity_platform import AddConfigEntryEntitiesCallback

from .coordinator import AfterglowEntry
from .entity import AfterglowEntity

PARALLEL_UPDATES = 1


async def async_setup_entry(hass: HomeAssistant, entry: AfterglowEntry, async_add_entities: AddConfigEntryEntitiesCallback) -> None:
    """Add the mode."""
    async_add_entities([Mode(entry.runtime_data, "mode")])


class Mode(AfterglowEntity, SelectEntity):
    """TV, an add-on, light or off."""

    @property
    def options(self) -> list[str]:
        """Return the modes, which depend on the add-ons in the panel."""
        return self.coordinator.data["modes"]

    @property
    def current_option(self) -> str:
        """Return the mode that is on."""
        return self.coordinator.data["mode"]

    async def async_select_option(self, option: str) -> None:
        """Change the mode."""
        await self.coordinator.change(mode=option)
