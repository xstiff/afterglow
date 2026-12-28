"""What all Afterglow entities share."""

from homeassistant.helpers.device_registry import CONNECTION_NETWORK_MAC, DeviceInfo
from homeassistant.helpers.update_coordinator import CoordinatorEntity

from .coordinator import Afterglow


class AfterglowEntity(CoordinatorEntity[Afterglow]):
    """An entity of the board."""

    _attr_has_entity_name = True

    def __init__(self, coordinator: Afterglow, key: str) -> None:
        super().__init__(coordinator)
        board = coordinator.data["id"]
        self._attr_unique_id = f"{board}-{key}"
        self._attr_translation_key = key
        self._attr_device_info = DeviceInfo(
            identifiers={("afterglow", board)},
            connections={(CONNECTION_NETWORK_MAC, board)},
            name="Afterglow",
            manufacturer="Afterglow",
            model="ESP32-S3",
            sw_version=coordinator.data["version"],
            configuration_url=f"http://{coordinator.host}",
        )
