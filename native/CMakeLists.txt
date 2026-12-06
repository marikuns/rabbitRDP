cmake_minimum_required(VERSION 3.20)
project(superrdp_shim LANGUAGES C)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)

add_library(superrdp_shim SHARED srdp_shim.c srdp_platform.c)

if(WIN32)
    find_package(freerdp-client CONFIG REQUIRED)
    find_package(FreeRDP CONFIG REQUIRED)
    find_package(WinPR CONFIG REQUIRED)
    target_compile_definitions(superrdp_shim PRIVATE SRDP_HAS_MULTITRANSPORT_UDP)
    target_link_libraries(superrdp_shim PRIVATE
        freerdp-client
        freerdp
        winpr
        bcrypt
    )
else()
    # FreeRDP installs pkg-config files (freerdp3, freerdp-client3, winpr3);
    # the CMake config packages use different names on each platform.
    find_package(PkgConfig REQUIRED)
    pkg_check_modules(SRDP_FREERDP_CLIENT REQUIRED IMPORTED_TARGET freerdp-client3)
    pkg_check_modules(SRDP_FREERDP REQUIRED IMPORTED_TARGET freerdp3)
    pkg_check_modules(SRDP_WINPR REQUIRED IMPORTED_TARGET winpr3)
    find_package(Threads REQUIRED)

    # FreeRDP_SupportMultitransportUdp appeared in newer 3.x releases; older
    # distributions only have SupportMultitransport. Detect it instead of
    # relying on a version number.
    include(CheckCSourceCompiles)
    set(CMAKE_REQUIRED_INCLUDES
        ${SRDP_FREERDP_CLIENT_INCLUDE_DIRS}
        ${SRDP_FREERDP_INCLUDE_DIRS}
        ${SRDP_WINPR_INCLUDE_DIRS})
    check_c_source_compiles("
        #include <freerdp/settings.h>
        int main(void) { return (int)FreeRDP_SupportMultitransportUdp; }
    " SRDP_HAS_MULTITRANSPORT_UDP)
    unset(CMAKE_REQUIRED_INCLUDES)
    if(SRDP_HAS_MULTITRANSPORT_UDP)
        target_compile_definitions(superrdp_shim PRIVATE SRDP_HAS_MULTITRANSPORT_UDP)
    endif()
    target_link_libraries(superrdp_shim PRIVATE
        PkgConfig::SRDP_FREERDP_CLIENT
        PkgConfig::SRDP_FREERDP
        PkgConfig::SRDP_WINPR
        Threads::Threads
        ${CMAKE_DL_LIBS}
        m
    )
endif()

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
if(APPLE)
    # the shim loads FreeRDP/OpenSSL/FFmpeg from the same runtimes/<rid>/native folder
    set_target_properties(superrdp_shim PROPERTIES INSTALL_RPATH "@loader_path")
elseif(UNIX)
    set_target_properties(superrdp_shim PROPERTIES INSTALL_RPATH "$ORIGIN")
endif()

install(TARGETS superrdp_shim
    RUNTIME DESTINATION bin
    LIBRARY DESTINATION lib
    ARCHIVE DESTINATION lib
)

# copy runtime dlls next to the shim for easy deployment
if(WIN32)
    add_custom_command(TARGET superrdp_shim POST_BUILD
        COMMAND ${CMAKE_COMMAND} -E copy_if_different
            $<TARGET_RUNTIME_DLLS:superrdp_shim> $<TARGET_FILE_DIR:superrdp_shim>
        COMMAND_EXPAND_LISTS
    )
endif()
