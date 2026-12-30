// posix_memalign for sources that call it: newlib has memalign only.
#pragma once
#include <malloc.h>
#include <stddef.h>
static inline int posix_memalign(void **out, size_t align, size_t size) { return (*out = memalign(align, size)) ? 0 : 12; } // ENOMEM
