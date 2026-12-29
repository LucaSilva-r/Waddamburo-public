# BC7 texture encoding for the upscaled-texture cache: bc7enc / bc7decomp from bc7enc_rdo (MIT or
# public domain, vendored unchanged in third_party/bc7enc) behind a small project C ABI.
add_library(waddamburo_bc7enc OBJECT
  third_party/bc7enc/bc7enc.cpp
  third_party/bc7enc/bc7decomp.cpp)
# Third-party code keeps its own warnings: the project's -Werror policy applies to our sources only.
set_target_properties(waddamburo_bc7enc PROPERTIES
  POSITION_INDEPENDENT_CODE ON CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN ON)
target_compile_features(waddamburo_bc7enc PRIVATE cxx_std_17)
target_include_directories(waddamburo_bc7enc PUBLIC third_party/bc7enc)
# Always optimized: unoptimized, BC7 encoding is far too slow even for development runs.
# (MSVC Debug keeps its defaults: /O2 conflicts with its /RTC1 checks.)
if(NOT MSVC)
  target_compile_options(waddamburo_bc7enc PRIVATE -w -O3)
endif()

# BC7 to ASTC for phones: Arm's astcenc 5.7.1 (Apache-2.0, vendored unchanged in third_party/astcenc without its
# command line, SVE and RISC-V parts), which picks NEON or SSE from the compiler's target.
file(GLOB waddamburo_astcenc_sources CONFIGURE_DEPENDS third_party/astcenc/*.cpp)
add_library(waddamburo_astcenc OBJECT ${waddamburo_astcenc_sources})
set_target_properties(waddamburo_astcenc PROPERTIES
  POSITION_INDEPENDENT_CODE ON CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN ON)
target_compile_features(waddamburo_astcenc PRIVATE cxx_std_17)
if(NOT MSVC)
  target_compile_options(waddamburo_astcenc PRIVATE -w -O3 -ffp-contract=off)
endif()

# SVG textures of skins: lunasvg + its bundled plutovg (MIT, vendored unchanged in third_party/lunasvg), static inside
# this library on every platform (one SVG renderer everywhere). No system or file fonts: the skins draw no SVG text.
file(GLOB waddamburo_lunasvg_sources CONFIGURE_DEPENDS third_party/lunasvg/source/*.cpp third_party/lunasvg/plutovg/source/*.c)
add_library(waddamburo_lunasvg OBJECT ${waddamburo_lunasvg_sources})
set_target_properties(waddamburo_lunasvg PROPERTIES
  POSITION_INDEPENDENT_CODE ON C_VISIBILITY_PRESET hidden CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN ON)
target_compile_features(waddamburo_lunasvg PRIVATE cxx_std_17)
target_include_directories(waddamburo_lunasvg PUBLIC third_party/lunasvg/include
  PRIVATE third_party/lunasvg/source third_party/lunasvg/plutovg/include)
target_compile_definitions(waddamburo_lunasvg PUBLIC LUNASVG_BUILD_STATIC
  PRIVATE LUNASVG_BUILD PLUTOVG_BUILD PLUTOVG_BUILD_STATIC LUNASVG_DISABLE_LOAD_SYSTEM_FONTS PLUTOVG_DISABLE_FONT_FACE_CACHE_LOAD)
if(NOT MSVC)
  target_compile_options(waddamburo_lunasvg PRIVATE -w -O2)
endif()

add_library(waddamburo_texture SHARED src/texture.cpp $<TARGET_OBJECTS:waddamburo_bc7enc> $<TARGET_OBJECTS:waddamburo_astcenc> $<TARGET_OBJECTS:waddamburo_lunasvg>)
add_library(Waddamburo::Texture ALIAS waddamburo_texture)
waddamburo_configure_native_target(waddamburo_texture)
if(UNIX)
  target_link_libraries(waddamburo_texture PRIVATE m)
endif()
if(MINGW)
  set_target_properties(waddamburo_texture PROPERTIES PREFIX "")
  target_link_options(waddamburo_texture PRIVATE -static)
endif()
target_compile_definitions(waddamburo_texture PRIVATE WADDAMBURO_TEXTURE_BUILDING_LIBRARY=1)
target_include_directories(waddamburo_texture PUBLIC $<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>)
target_include_directories(waddamburo_texture SYSTEM PRIVATE third_party/astcenc third_party/bc7enc third_party/lunasvg/include)
target_compile_definitions(waddamburo_texture PRIVATE LUNASVG_BUILD_STATIC)
set_target_properties(waddamburo_texture PROPERTIES
  C_VISIBILITY_PRESET hidden CXX_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN true)

if(BUILD_TESTING)
  add_executable(waddamburo_texture_abi_test tests/texture_abi_test.c)
  waddamburo_configure_native_target(waddamburo_texture_abi_test)
  target_link_libraries(waddamburo_texture_abi_test PRIVATE Waddamburo::Texture)
  add_test(NAME texture_abi COMMAND waddamburo_texture_abi_test)
endif()
