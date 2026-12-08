#include "waddamburo/texture.h"

#include "bc7decomp.h"
#include "bc7enc.h"
#include "lunasvg.h"

#include <cstring>
#include <mutex>

namespace {

std::once_flag initialized;

bool valid(const void *pixels, uint32_t width, uint32_t height, const void *out)
{
    return pixels != nullptr && out != nullptr && width > 0 && height > 0
        && width % 4 == 0 && height % 4 == 0 && width <= 16384 && height <= 16384;
}

}

extern "C" uint32_t WADDAMBURO_TEXTURE_CALL waddamburo_texture_get_abi_version(void)
{
    return WADDAMBURO_TEXTURE_ABI_VERSION_1_1;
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
