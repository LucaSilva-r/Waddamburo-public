include(ExternalProject)

# Pinned Shader Slang compiler (slangc + libslang-compiler) for desktop skin shader authoring.
# Mobile and console targets never ship Slang; skins precompile shaders to bgfx .bin files.
set(WADDAMBURO_SLANG_VERSION "2026.23")
set(_slang_base_url "https://github.com/shader-slang/slang/releases/download/v${WADDAMBURO_SLANG_VERSION}")

if(WIN32)
  if(CMAKE_SYSTEM_PROCESSOR MATCHES "ARM64|aarch64")
    set(_slang_archive "slang-${WADDAMBURO_SLANG_VERSION}-windows-aarch64.zip")
  else()
    set(_slang_archive "slang-${WADDAMBURO_SLANG_VERSION}-windows-x86_64.zip")
  endif()
elseif(APPLE)
  if(CMAKE_SYSTEM_PROCESSOR MATCHES "arm64|aarch64")
    set(_slang_archive "slang-${WADDAMBURO_SLANG_VERSION}-macos-aarch64.tar.gz")
  else()
    set(_slang_archive "slang-${WADDAMBURO_SLANG_VERSION}-macos-x86_64.tar.gz")
  endif()
else()
  if(CMAKE_SYSTEM_PROCESSOR MATCHES "aarch64|arm64")
    set(_slang_archive "slang-${WADDAMBURO_SLANG_VERSION}-linux-aarch64.tar.gz")
  else()
    set(_slang_archive "slang-${WADDAMBURO_SLANG_VERSION}-linux-x86_64.tar.gz")
  endif()
endif()

set(_slang_hash_arg)
if(_slang_archive STREQUAL "slang-2026.23-linux-x86_64.tar.gz")
  set(_slang_hash_arg URL_HASH "SHA256=04b9bb43ec35431dac1d2edf3579885cdc2275be10b5d4e5f9581274f9243331")
endif()

set(_slang_dir "${CMAKE_SOURCE_DIR}/../out/tools/slang")
set(_stage "${CMAKE_BINARY_DIR}/stage/${CMAKE_BUILD_TYPE}")

ExternalProject_Add(waddamburo_slang_fetch
  URL "${_slang_base_url}/${_slang_archive}"
  ${_slang_hash_arg}
  DOWNLOAD_DIR "${CMAKE_SOURCE_DIR}/../out/downloads"
  DOWNLOAD_EXTRACT_TIMESTAMP TRUE
  SOURCE_DIR "${_slang_dir}"
  CONFIGURE_COMMAND ""
  BUILD_COMMAND ""
  INSTALL_COMMAND "")

# Stage only slangc + the compiler shared library (omit the 150 MB LLVM CPU backend).
if(WIN32)
  ExternalProject_Add_Step(waddamburo_slang_fetch stage
    DEPENDEES install
    COMMAND "${CMAKE_COMMAND}" -E make_directory "${_stage}/bin"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/bin/slangc.exe" "${_stage}/bin/slangc.exe"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/bin/slang-compiler.dll" "${_stage}/bin/slang-compiler.dll"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/bin/slang.dll" "${_stage}/bin/slang.dll")
elseif(APPLE)
  ExternalProject_Add_Step(waddamburo_slang_fetch stage
    DEPENDEES install
    COMMAND "${CMAKE_COMMAND}" -E make_directory "${_stage}/bin" "${_stage}/lib"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/bin/slangc" "${_stage}/bin/slangc"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/lib/libslang-compiler.dylib" "${_stage}/lib/libslang-compiler.dylib"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/lib/libslang.dylib" "${_stage}/lib/libslang.dylib")
else()
  ExternalProject_Add_Step(waddamburo_slang_fetch stage
    DEPENDEES install
    COMMAND "${CMAKE_COMMAND}" -E make_directory "${_stage}/bin" "${_stage}/lib"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/bin/slangc" "${_stage}/bin/slangc"
    COMMAND "${CMAKE_COMMAND}" -E copy_if_different "${_slang_dir}/lib/libslang-compiler.so.0.${WADDAMBURO_SLANG_VERSION}" "${_stage}/lib/libslang-compiler.so.0.${WADDAMBURO_SLANG_VERSION}"
    COMMAND "${CMAKE_COMMAND}" -E create_symlink "libslang-compiler.so.0.${WADDAMBURO_SLANG_VERSION}" "${_stage}/lib/libslang-compiler.so"
    COMMAND "${CMAKE_COMMAND}" -E create_symlink "libslang-compiler.so.0.${WADDAMBURO_SLANG_VERSION}" "${_stage}/lib/libslang.so")
endif()
