cmake_minimum_required(VERSION 3.20)
project(superrdp_shim LANGUAGES C)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)

find_package(freerdp-client CONFIG REQUIRED)
find_package(FreeRDP CONFIG REQUIRED)
find_package(WinPR CONFIG REQUIRED)

add_library(superrdp_shim SHARED srdp_shim.c)
target_link_libraries(superrdp_shim PRIVATE
    freerdp-client
    freerdp
    winpr
    bcrypt
)
target_include_directories(superrdp_shim PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}
    ${SRDP_DEPS_DIR}/freerdp/include/freerdp3
    ${SRDP_DEPS_DIR}/freerdp/include/winpr3
)
target_compile_definitions(superrdp_shim PRIVATE SRDP_EXPORTS)
if(MSVC)
    # the shim contains UTF-8 string literals (native message box text)
    target_compile_options(superrdp_shim PRIVATE /utf-8)
endif()
set_target_properties(superrdp_shim PROPERTIES OUTPUT_NAME "superrdp_shim")

# copy runtime dlls next to the shim for easy deployment
add_custom_command(TARGET superrdp_shim POST_BUILD
    COMMAND ${CMAKE_COMMAND} -E copy_if_different
        $<TARGET_RUNTIME_DLLS:superrdp_shim> $<TARGET_FILE_DIR:superrdp_shim>
    COMMAND_EXPAND_LISTS
)
