"""Says what the lights are doing."""

from homeassistant.components.sensor import SensorDeviceClass, SensorEntity, SensorStateClass
from homeassistant.const import UnitOfEnergy, UnitOfPower
from homeassistant.core import HomeAssistant
from homeassistant.helpers.entity_platform import AddConfigEntryEntitiesCallback

from .coordinator import AfterglowEntry
from .entity import AfterglowEntity


async def async_setup_entry(hass: HomeAssistant, entry: AfterglowEntry, async_add_entities: AddConfigEntryEntitiesCallback) -> None:
    """Add the status and the power use."""
    board = entry.runtime_data
    async_add_entities([Status(board, "status"), Power(board, "power"), Energy(board, "energy")])


class Status(AfterglowEntity, SensorEntity):
    """The mode only says what was chosen. This says whether it is really happening."""

    _attr_device_class = SensorDeviceClass.ENUM
    _attr_options = ["tv", "addon", "light", "off", "panel", "waiting"]

    @property
    def native_value(self) -> str:
        """Return where the light comes from."""
        source = self.coordinator.data["source"]
        # With an add-on chosen, the strip follows the TV until the add-on sends something.
        return source if source in self._attr_options else "waiting"


class Power(AfterglowEntity, SensorEntity):
    """What the LEDs draw, worked out by the board from the strip type and the brightness of every LED."""

    _attr_device_class = SensorDeviceClass.POWER
    _attr_state_class = SensorStateClass.MEASUREMENT
    _attr_native_unit_of_measurement = UnitOfPower.WATT
    _attr_suggested_display_precision = 1

    @property
    def native_value(self) -> float:
        """Return the average of the last second."""
        return self.coordinator.data["watts"]


class Energy(AfterglowEntity, SensorEntity):
    """What the LEDs used, for the Energy dashboard. The board counts from zero after every restart, which is fine here."""

    _attr_device_class = SensorDeviceClass.ENERGY
    _attr_state_class = SensorStateClass.TOTAL_INCREASING
    _attr_native_unit_of_measurement = UnitOfEnergy.WATT_HOUR
    _attr_suggested_unit_of_measurement = UnitOfEnergy.KILO_WATT_HOUR
    _attr_suggested_display_precision = 3

    @property
    def native_value(self) -> float:
        """Return the energy since the board started."""
        return self.coordinator.data["wh"]
