# The extracted sources are shared across presets. Apply the baseline only when
# the nested project compiles the MinGW x64 renderer.
function(replace_once file original replacement)
  file(READ "${SOURCE_DIR}/${file}" source)
  string(FIND "${source}" "${replacement}" patched)
  if(NOT patched EQUAL -1)
    return()
  endif()
  string(FIND "${source}" "${original}" found)
  if(found EQUAL -1)
    message(FATAL_ERROR "Windows baseline patch no longer matches ${file}")
  endif()
  string(REPLACE "${original}" "${replacement}" source "${source}")
  file(WRITE "${SOURCE_DIR}/${file}" "${source}")
endfunction()

replace_once("cmake/bx/bx.cmake"
  "target_compile_options(bx PUBLIC $<$<NOT:$<CXX_COMPILER_ID:MSVC>>:-msse4.2>)"
  "if(MINGW AND CMAKE_SYSTEM_PROCESSOR STREQUAL \"x86_64\")
    target_compile_options(bx PUBLIC -march=x86-64)
    target_compile_definitions(bx PUBLIC WADDAMBURO_BX_PORTABLE_SIMD=1)
  else()
    target_compile_options(bx PUBLIC $<$<NOT:$<CXX_COMPILER_ID:MSVC>>:-msse4.2>)
  endif()")
replace_once("bx/include/bx/simd_t.h"
  "#if BX_CPU_X86 && (defined(__SSE2__)"
  "#if !defined(WADDAMBURO_BX_PORTABLE_SIMD) && BX_CPU_X86 && (defined(__SSE2__)")
