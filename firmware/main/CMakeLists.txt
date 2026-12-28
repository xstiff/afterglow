idf_component_register(SRCS "main.cpp" INCLUDE_DIRS ".."
  PRIV_REQUIRES esp_wifi esp_netif esp_event nvs_flash esp_http_server json esp_driver_rmt esp_timer lwip
    app_update esp_https_ota esp_http_client esp_app_format mbedtls)

# The panel is built into the firmware, compressed.
set(panel "${CMAKE_CURRENT_LIST_DIR}/../../panel")
foreach(file index.html leds.mjs addons.mjs icon.svg)
  set(packed "${CMAKE_CURRENT_BINARY_DIR}/${file}.gz")
  add_custom_command(OUTPUT "${packed}" COMMAND sh -c "gzip -9nc '${panel}/${file}' > '${packed}'" DEPENDS "${panel}/${file}" VERBATIM)
  target_add_binary_data(${COMPONENT_LIB} "${packed}" BINARY)
endforeach()
