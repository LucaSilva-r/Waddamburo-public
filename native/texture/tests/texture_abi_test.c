#include "waddamburo/texture.h"

#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>

#define CHECK(condition) do { if (!(condition)) { fprintf(stderr, "check failed: %s\n", #condition); return 1; } } while (0)

int main(void)
{
    uint8_t rgba[8 * 4 * 4];
    uint8_t blocks[8 * 4];
    uint8_t decoded[8 * 4 * 4];
    for (int i = 0; i < 8 * 4; i++)
    {
        rgba[i * 4] = (uint8_t)(i * 8);
        rgba[i * 4 + 1] = (uint8_t)(255 - i * 8);
        rgba[i * 4 + 2] = 128;
        rgba[i * 4 + 3] = (uint8_t)(i < 16 ? 255 : 128);
    }
    CHECK(waddamburo_texture_get_abi_version() == WADDAMBURO_TEXTURE_ABI_VERSION_1_2);
    CHECK(waddamburo_texture_encode_bc7(rgba, 6, 4, 16, blocks) == WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT);
    CHECK(waddamburo_texture_encode_bc7(NULL, 8, 4, 16, blocks) == WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT);
    CHECK(waddamburo_texture_encode_bc7(rgba, 8, 4, 16, blocks) == WADDAMBURO_TEXTURE_OK);
    CHECK(waddamburo_texture_decode_bc7(blocks, 8, 4, decoded) == WADDAMBURO_TEXTURE_OK);
    /* Lossy: the round trip stays close on average. */
    long error = 0;
    for (int i = 0; i < 8 * 4 * 4; i++)
        error += abs(decoded[i] - rgba[i]);
    CHECK(error / (8 * 4 * 4) <= 4);
    /* The first block row is opaque, the second (alpha 128) mixed; a uniform block is ASTC's "void extent". */
    uint8_t flat[8 * 8 * 4], astc[8 * 8], opacity[1];
    for (int i = 0; i < 8 * 8; i++)
        for (int c = 0; c < 4; c++)
            flat[i * 4 + c] = (uint8_t)(i < 32 ? 255 : i % 8 < 4 ? 0 : 128);
    uint8_t bc7[8 * 8];
    CHECK(waddamburo_texture_encode_bc7(flat, 8, 8, 16, bc7) == WADDAMBURO_TEXTURE_OK);
    CHECK(waddamburo_texture_bc7_to_astc(bc7, 8, 6, astc, opacity) == WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT);
    CHECK(waddamburo_texture_bc7_to_astc(bc7, 8, 8, astc, opacity) == WADDAMBURO_TEXTURE_OK);
    CHECK(opacity[0] == (2 | 2 << 2 | 1 << 4));
    uint8_t back[8 * 8 * 4];
    CHECK(waddamburo_texture_decode_astc(astc, 8, 8, back) == WADDAMBURO_TEXTURE_OK);
    for (int i = 0; i < 8 * 8 * 4; i++)
        CHECK(abs(back[i] - flat[i]) <= 4);
    CHECK(astc[0] == 0xFC && (astc[1] & 1) == 1 && astc[14] == 0xFF && astc[15] == 0xFF);
    return 0;
}
