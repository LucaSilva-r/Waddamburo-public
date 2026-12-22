#include "waddamburo/text.h"

#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>

#define CHECK(condition) do { if (!(condition)) { fprintf(stderr, "check failed: %s\n", #condition); return 1; } } while (0)

/* An ellipsis makes the text up to three glyphs longer than it was given: the sanitizer build catches a buffer sized for
 * the original (it corrupted the heap in Drumhead's song select). */
static int ellipsis_test(const char *font)
{
    waddamburo_text_error error = {sizeof(error), 0, 0, 0, {0}};
    waddamburo_text_layer layer = {0.0f, 0.0f, 0.0f, 0.0f, 0xffffffffU, 0xffffffffU, 0.0f, 0.0f, 0.0f, 0U, 0U};
    waddamburo_text_style style = {.struct_size = sizeof(style), .font_px = 24.0f, .fit = WADDAMBURO_TEXT_FIT_ELLIPSIS,
        .layer_count = 1U, .layers = &layer};
    const char *text = "A title of twenty-five ch";
    waddamburo_text_context *context = waddamburo_text_context_create(font, &error);
    uint8_t *pixels = (uint8_t *)malloc(400U * 40U * 4U);
    int cut = 0;
    CHECK(context != NULL && pixels != NULL);
    for (uint32_t width = 40U; width <= 400U; width += 3U) {
        waddamburo_text_measure measure = {sizeof(measure), 0.0f, 0.0f, 0U, 0.0f, 0U, NULL, 0U, 0U};
        CHECK(waddamburo_text_context_measure_styled(context, text, &style, 1.0f, width, 40U, &measure, &error) == WADDAMBURO_TEXT_OK);
        CHECK(waddamburo_text_context_render_styled_rgba8(context, text, &style, 1.0f, width, 40U, pixels,
                  (uint64_t)width * 40U * 4U, &error) == WADDAMBURO_TEXT_OK);
        cut += measure.truncated != 0U;
    }
    CHECK(cut > 0);
    free(pixels);
    waddamburo_text_context_destroy(context);
    return 0;
}

int main(int argc, char **argv)
{
    waddamburo_text_error error = {sizeof(error), 0, 0, 0, {0}};
    uint8_t pixel[4] = {0};
    waddamburo_text_layer layer = {0.0f, 0.0f, 0.0f, 0.0f, 0xffffffffU, 0xffffffffU, 0.0f, 0.0f, 0.0f, 0U, 0U};
    waddamburo_text_style style = {.struct_size = sizeof(style), .font_px = 24.0f, .layer_count = 1U, .layers = &layer};
    CHECK(waddamburo_text_get_abi_version() == WADDAMBURO_TEXT_ABI_VERSION_1_16);
    CHECK(waddamburo_text_context_create(NULL, &error) == NULL);
    CHECK(error.code == WADDAMBURO_TEXT_ERROR_INVALID_ARGUMENT);
    CHECK(waddamburo_text_render_vertical_rgba8(NULL, "title", 1U, 1U, pixel, 4U, &error) ==
          WADDAMBURO_TEXT_ERROR_INVALID_ARGUMENT);
    CHECK(error.code == WADDAMBURO_TEXT_ERROR_INVALID_ARGUMENT);
    CHECK(waddamburo_text_render_song_title_rgba8(
              NULL, "title", NULL, WADDAMBURO_TEXT_PROFILE_SONG_COMPACT,
              0U, 1U, 56U, 400U, pixel, 4U, &error) ==
          WADDAMBURO_TEXT_ERROR_INVALID_ARGUMENT);
    CHECK(waddamburo_text_context_render_styled_rgba8(NULL, "text", &style, 1.0f, 1U, 1U, pixel, 4U, &error) ==
          WADDAMBURO_TEXT_ERROR_INVALID_ARGUMENT);
    {
        waddamburo_text_measure measure = {sizeof(measure), 0.0f, 0.0f, 0U, 0.0f, 0U, NULL, 0U, 0U};
        CHECK(waddamburo_text_context_measure_styled(NULL, "text", &style, 1.0f, 1U, 1U, &measure, &error) ==
              WADDAMBURO_TEXT_ERROR_INVALID_ARGUMENT);
    }
    return argc > 1 ? ellipsis_test(argv[1]) : 0;
}
