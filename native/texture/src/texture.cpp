#include "waddamburo/texture.h"

#include "astcenc.h"
#include "bc7decomp.h"
#include "bc7enc.h"
#include "lunasvg.h"

#include <cstring>
#include <memory>
#include <mutex>
#include <new>

namespace {

std::once_flag initialized;

bool valid(const void *pixels, uint32_t width, uint32_t height, const void *out)
{
    return pixels != nullptr && out != nullptr && width > 0 && height > 0
        && width % 4 == 0 && height % 4 == 0 && width <= 16384 && height <= 16384;
}

/* The fastest preset: over 50 dB on the art it is for, a quarter of a second for 2048x2048 on a slow phone. */
template <typename Work>
waddamburo_texture_result astc_image(uint8_t *rgba, uint32_t width, uint32_t height, Work work)
{
    astcenc_config config;
    astcenc_context *context = nullptr;
    if (astcenc_config_init(ASTCENC_PRF_LDR, 4, 4, 1, ASTCENC_PRE_FASTEST, 0, &config) != ASTCENC_SUCCESS
        || astcenc_context_alloc(&config, 1, &context, nullptr) != ASTCENC_SUCCESS)
        return WADDAMBURO_TEXTURE_ERROR_FAILED;
    void *slice = rgba;
    astcenc_image image { width, height, 1, ASTCENC_TYPE_U8, &slice };
    const astcenc_swizzle as_is { ASTCENC_SWZ_R, ASTCENC_SWZ_G, ASTCENC_SWZ_B, ASTCENC_SWZ_A };
    const astcenc_error error = work(context, &image, &as_is);
    astcenc_context_free(context);
    return error == ASTCENC_SUCCESS ? WADDAMBURO_TEXTURE_OK : WADDAMBURO_TEXTURE_ERROR_FAILED;
}

}

extern "C" uint32_t WADDAMBURO_TEXTURE_CALL waddamburo_texture_get_abi_version(void)
{
    return WADDAMBURO_TEXTURE_ABI_VERSION_1_2;
}

extern "C" waddamburo_texture_result WADDAMBURO_TEXTURE_CALL waddamburo_texture_encode_bc7(
    const uint8_t *rgba, uint32_t width, uint32_t height, uint32_t partitions, uint8_t *blocks)
{
    if (!valid(rgba, width, height, blocks) || partitions > BC7ENC_MAX_PARTITIONS)
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    std::call_once(initialized, bc7enc_compress_block_init);
    bc7enc_compress_block_params params;
    bc7enc_compress_block_params_init(&params);
    params.m_max_partitions = partitions;
    params.m_uber_level = 0;
    params.m_try_least_squares = true;
    const uint32_t columns = width / 4;
    for (uint32_t by = 0; by < height / 4; by++)
        for (uint32_t bx = 0; bx < columns; bx++)
        {
            uint8_t block[64];
            for (uint32_t y = 0; y < 4; y++)
                for (uint32_t x = 0; x < 16; x++)
                    block[y * 16 + x] = rgba[((by * 4 + y) * width + bx * 4) * 4 + x];
            bc7enc_compress_block(blocks + (by * columns + bx) * 16, block, &params);
        }
    return WADDAMBURO_TEXTURE_OK;
}

extern "C" waddamburo_texture_result WADDAMBURO_TEXTURE_CALL waddamburo_texture_decode_bc7(
    const uint8_t *blocks, uint32_t width, uint32_t height, uint8_t *rgba)
{
    if (!valid(blocks, width, height, rgba))
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    const uint32_t columns = width / 4;
    for (uint32_t by = 0; by < height / 4; by++)
        for (uint32_t bx = 0; bx < columns; bx++)
        {
            bc7decomp::color_rgba block[16];
            bc7decomp::unpack_bc7(blocks + (by * columns + bx) * 16, block);
            for (uint32_t y = 0; y < 4; y++)
                for (uint32_t x = 0; x < 4; x++)
                {
                    uint8_t *pixel = rgba + ((by * 4 + y) * width + bx * 4 + x) * 4;
                    const bc7decomp::color_rgba &value = block[y * 4 + x];
                    pixel[0] = value.r;
                    pixel[1] = value.g;
                    pixel[2] = value.b;
                    pixel[3] = value.a;
                }
        }
    return WADDAMBURO_TEXTURE_OK;
}

extern "C" waddamburo_texture_result WADDAMBURO_TEXTURE_CALL waddamburo_texture_bc7_to_astc(
    const uint8_t *bc7, uint32_t width, uint32_t height, uint8_t *astc, uint8_t *opacity)
{
    if (!valid(bc7, width, height, astc) || opacity == nullptr)
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    const size_t bytes = static_cast<size_t>(width) * height * 4;
    std::unique_ptr<uint8_t[]> rgba(new (std::nothrow) uint8_t[bytes]);
    if (rgba == nullptr)
        return WADDAMBURO_TEXTURE_ERROR_FAILED;
    waddamburo_texture_decode_bc7(bc7, width, height, rgba.get());

    const uint32_t columns = width / 4;
    std::memset(opacity, 0, (static_cast<size_t>(columns) * (height / 4) + 3) / 4);
    for (uint32_t by = 0; by < height / 4; by++)
        for (uint32_t bx = 0; bx < columns; bx++)
        {
            uint32_t all = 255, any = 0;
            for (uint32_t y = 0; y < 4; y++)
                for (uint32_t x = 0; x < 4; x++)
                {
                    const uint32_t alpha = rgba[(static_cast<size_t>(by * 4 + y) * width + bx * 4 + x) * 4 + 3];
                    all &= alpha;
                    any |= alpha;
                }
            const size_t block = static_cast<size_t>(by) * columns + bx;
            opacity[block / 4] = static_cast<uint8_t>(opacity[block / 4] | ((any == 0 ? 1u : all == 255 ? 2u : 0u) << (block % 4 * 2)));
        }

    return astc_image(rgba.get(), width, height, [&](astcenc_context *context, astcenc_image *image, const astcenc_swizzle *as_is) {
        return astcenc_compress_image(context, image, as_is, astc, static_cast<size_t>(width) * height, 0);
    });
}

extern "C" waddamburo_texture_result WADDAMBURO_TEXTURE_CALL waddamburo_texture_decode_astc(
    const uint8_t *blocks, uint32_t width, uint32_t height, uint8_t *rgba)
{
    if (!valid(blocks, width, height, rgba))
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    return astc_image(rgba, width, height, [&](astcenc_context *context, astcenc_image *image, const astcenc_swizzle *as_is) {
        return astcenc_decompress_image(context, blocks, static_cast<size_t>(width) * height, image, as_is, 0);
    });
}

extern "C" waddamburo_texture_result WADDAMBURO_TEXTURE_CALL waddamburo_texture_svg_size(
    const uint8_t *svg, uint32_t length, float *width, float *height)
{
    if (svg == nullptr || width == nullptr || height == nullptr)
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    auto document = lunasvg::Document::loadFromData(reinterpret_cast<const char *>(svg), length);
    if (!document || !(document->width() > 0) || !(document->height() > 0))
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    *width = document->width();
    *height = document->height();
    return WADDAMBURO_TEXTURE_OK;
}

extern "C" waddamburo_texture_result WADDAMBURO_TEXTURE_CALL waddamburo_texture_svg_render(
    const uint8_t *svg, uint32_t length, uint32_t width, uint32_t height, uint8_t *rgba)
{
    if (svg == nullptr || rgba == nullptr || width == 0 || height == 0 || width > 16384 || height > 16384)
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    auto document = lunasvg::Document::loadFromData(reinterpret_cast<const char *>(svg), length);
    if (!document || !(document->width() > 0) || !(document->height() > 0))
        return WADDAMBURO_TEXTURE_ERROR_INVALID_ARGUMENT;
    // Drawn straight into the caller's buffer (premultiplied ARGB32), then converted in place.
    std::memset(rgba, 0, static_cast<size_t>(width) * height * 4);
    lunasvg::Bitmap bitmap(rgba, static_cast<int>(width), static_cast<int>(height), static_cast<int>(width) * 4);
    document->render(bitmap, lunasvg::Matrix(width / document->width(), 0, 0, height / document->height(), 0, 0));
    bitmap.convertToRGBA();
    return WADDAMBURO_TEXTURE_OK;
}
