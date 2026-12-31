package com.jerrycraft.skinagent.skin;

import java.io.ByteArrayOutputStream;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.zip.DataFormatException;
import java.util.zip.Inflater;

/**
 * PNG inspection without ImageIO or any image library.
 *
 * <p>Supports the formats Minecraft skins actually use: non-interlaced, 8-bit
 * RGB, RGBA or indexed-colour (PLTE + optional tRNS) PNGs.  Palette PNGs are
 * common in skin packs and official skins.  The model heuristic mirrors the game's texture layout:
 * 64x32 is always classic (the slim model did not exist then); for 64x64 the
 * fourth pixel column of the right arm (x=54, y=20..31) is unused padding in
 * the slim layout, so an entirely transparent column means SLIM.</p>
 */
public final class PngSkinInspector {
    private static final byte[] SIGNATURE = {
            (byte) 0x89, 0x50, 0x4e, 0x47, 0x0d, 0x0a, 0x1a, 0x0a
    };
    private static final int MAX_DECODE_BYTES = 64 * 1024 * 1024;

    private PngSkinInspector() {
    }

    public static SkinModel detectModel(byte[] png) {
        PngImage image = decode(png);
        if (image.width == 64 && image.height == 32) {
            return SkinModel.CLASSIC;
        }
        if (image.width != 64 || image.height != 64) {
            throw new SkinFormatException("unsupported skin dimensions "
                    + image.width + "x" + image.height + " (expected 64x64 or 64x32)");
        }
        for (int y = 20; y < 32; y++) {
            if (image.alphaAt(54, y) != 0) {
                return SkinModel.CLASSIC;
            }
        }
        return SkinModel.SLIM;
    }

    /** Returns the model only when the PNG can be decoded; otherwise throws. */
    public static boolean isValidSkinPng(byte[] png) {
        decode(png);
        return true;
    }

    public static PngImage decode(byte[] png) {
        if (png == null || png.length < SIGNATURE.length + 25) {
            throw new SkinFormatException("not a PNG: input is too short");
        }
        for (int i = 0; i < SIGNATURE.length; i++) {
            if (png[i] != SIGNATURE[i]) {
                throw new SkinFormatException("not a PNG: bad signature");
            }
        }

        int width = -1;
        int height = -1;
        int colorType = -1;
        byte[] palette = null;
        byte[] paletteAlpha = new byte[0];
        boolean sawIhdr = false;
        boolean sawIend = false;
        ByteArrayOutputStream idat = new ByteArrayOutputStream();
        int position = 8;
        while (position + 12 <= png.length) {
            long lengthLong = readUnsignedInt(png, position);
            position += 4;
            if (lengthLong > Integer.MAX_VALUE) {
                throw new SkinFormatException("PNG chunk is unreasonably large");
            }
            int length = (int) lengthLong;
            if (position + 4 + length + 4 > png.length) {
                throw new SkinFormatException("truncated PNG chunk");
            }
            String type = new String(png, position, 4, StandardCharsets.ISO_8859_1);
            position += 4;
            int dataStart = position;
            position += length;
            position += 4; // CRC (not verified: this is not a security boundary)

            if ("IHDR".equals(type)) {
                if (length != 13) {
                    throw new SkinFormatException("invalid IHDR length");
                }
                width = readInt(png, dataStart);
                height = readInt(png, dataStart + 4);
                int bitDepth = png[dataStart + 8] & 0xff;
                colorType = png[dataStart + 9] & 0xff;
                int compression = png[dataStart + 10] & 0xff;
                int filter = png[dataStart + 11] & 0xff;
                int interlace = png[dataStart + 12] & 0xff;
                if (width <= 0 || height <= 0) {
                    throw new SkinFormatException("invalid PNG dimensions");
                }
                if (bitDepth != 8) {
                    throw new SkinFormatException("unsupported PNG bit depth " + bitDepth + " (only 8-bit is supported)");
                }
                if (colorType != 6 && colorType != 2 && colorType != 3) {
                    throw new SkinFormatException("unsupported PNG colour type " + colorType
                            + " (only RGB=2, indexed=3 and RGBA=6 are supported)");
                }
                if (compression != 0 || filter != 0 || interlace != 0) {
                    throw new SkinFormatException("unsupported PNG compression/filter/interlace method");
                }
                long pixels = (long) width * (long) height;
                if (pixels > 16L * 1024L * 1024L) {
                    throw new SkinFormatException("PNG is too large to inspect");
                }
                sawIhdr = true;
            } else if ("PLTE".equals(type)) {
                if (length == 0 || length % 3 != 0 || length > 768) {
                    throw new SkinFormatException("invalid PNG palette chunk");
                }
                palette = Arrays.copyOfRange(png, dataStart, dataStart + length);
            } else if ("tRNS".equals(type)) {
                if (colorType == 3) {
                    paletteAlpha = Arrays.copyOfRange(png, dataStart, dataStart + length);
                }
            } else if ("IDAT".equals(type)) {
                if (!sawIhdr) {
                    throw new SkinFormatException("IDAT before IHDR");
                }
                if (idat.size() + (long) length > MAX_DECODE_BYTES) {
                    throw new SkinFormatException("compressed PNG data is too large");
                }
                idat.write(png, dataStart, length);
            } else if ("IEND".equals(type)) {
                sawIend = true;
                break;
            }
        }
        if (!sawIhdr) {
            throw new SkinFormatException("PNG has no IHDR chunk");
        }
        if (!sawIend) {
            throw new SkinFormatException("PNG has no IEND chunk");
        }
        if (idat.size() == 0) {
            throw new SkinFormatException("PNG has no image data");
        }
        if (colorType == 3) {
            if (palette == null) {
                throw new SkinFormatException("indexed PNG has no palette (PLTE)");
            }
            int entries = palette.length / 3;
            if (paletteAlpha.length > entries) {
                paletteAlpha = Arrays.copyOf(paletteAlpha, entries);
            }
        }

        int bpp = colorType == 6 ? 4 : (colorType == 2 ? 3 : 1);
        long expectedLong = (long) height * (1L + (long) width * bpp);
        if (expectedLong > MAX_DECODE_BYTES) {
            throw new SkinFormatException("decoded PNG is too large");
        }
        int expected = (int) expectedLong;
        byte[] raw = new byte[expected];
        Inflater inflater = new Inflater();
        try {
            inflater.setInput(idat.toByteArray());
            int produced = 0;
            while (produced < expected) {
                int count = inflater.inflate(raw, produced, expected - produced);
                if (count == 0) {
                    if (inflater.finished() || inflater.needsInput() || inflater.needsDictionary()) {
                        break;
                    }
                }
                produced += count;
            }
            if (produced != expected) {
                throw new SkinFormatException("PNG image data has unexpected decompressed size "
                        + produced + " (expected " + expected + ")");
            }
        } catch (DataFormatException e) {
            throw new SkinFormatException("invalid PNG deflate stream: " + e.getMessage());
        } finally {
            inflater.end();
        }

        int stride = width * bpp;
        byte[] current = new byte[stride];
        byte[] previous = new byte[stride];
        byte[] rgba = new byte[width * height * 4];
        int rawOffset = 0;
        int pixelOffset = 0;
        for (int y = 0; y < height; y++) {
            int filterType = raw[rawOffset] & 0xff;
            rawOffset++;
            for (int x = 0; x < stride; x++) {
                int rawByte = raw[rawOffset + x] & 0xff;
                int left = x >= bpp ? current[x - bpp] & 0xff : 0;
                int up = previous[x] & 0xff;
                int upLeft = x >= bpp ? previous[x - bpp] & 0xff : 0;
                int value;
                switch (filterType) {
                    case 0:
                        value = rawByte;
                        break;
                    case 1:
                        value = rawByte + left;
                        break;
                    case 2:
                        value = rawByte + up;
                        break;
                    case 3:
                        value = rawByte + ((left + up) >>> 1);
                        break;
                    case 4:
                        value = rawByte + paeth(left, up, upLeft);
                        break;
                    default:
                        throw new SkinFormatException("unsupported PNG scanline filter " + filterType);
                }
                current[x] = (byte) value;
            }
            rawOffset += stride;
            for (int x = 0; x < width; x++) {
                int base = x * bpp;
                if (colorType == 3) {
                    int paletteIndex = current[base] & 0xff;
                    if (paletteIndex >= palette.length / 3) {
                        throw new SkinFormatException("PNG palette index out of range: " + paletteIndex);
                    }
                    rgba[pixelOffset++] = palette[paletteIndex * 3];
                    rgba[pixelOffset++] = palette[paletteIndex * 3 + 1];
                    rgba[pixelOffset++] = palette[paletteIndex * 3 + 2];
                    rgba[pixelOffset++] = paletteIndex < paletteAlpha.length
                            ? paletteAlpha[paletteIndex] : (byte) 0xff;
                } else {
                    rgba[pixelOffset++] = current[base];
                    rgba[pixelOffset++] = current[base + 1];
                    rgba[pixelOffset++] = current[base + 2];
                    rgba[pixelOffset++] = bpp == 4 ? current[base + 3] : (byte) 0xff;
                }
            }
            byte[] swap = previous;
            previous = current;
            current = swap;
        }
        return new PngImage(width, height, rgba);
    }

    private static int paeth(int a, int b, int c) {
        int p = a + b - c;
        int pa = Math.abs(p - a);
        int pb = Math.abs(p - b);
        int pc = Math.abs(p - c);
        if (pa <= pb && pa <= pc) {
            return a;
        }
        return pb <= pc ? b : c;
    }

    private static int readInt(byte[] data, int offset) {
        return ((data[offset] & 0xff) << 24)
                | ((data[offset + 1] & 0xff) << 16)
                | ((data[offset + 2] & 0xff) << 8)
                | (data[offset + 3] & 0xff);
    }

    private static long readUnsignedInt(byte[] data, int offset) {
        return ((long) readInt(data, offset)) & 0xffffffffL;
    }

    /** Decoded RGBA pixels. */
    public static final class PngImage {
        private final int width;
        private final int height;
        private final byte[] rgba;

        PngImage(int width, int height, byte[] rgba) {
            this.width = width;
            this.height = height;
            this.rgba = rgba;
        }

        public int width() {
            return width;
        }

        public int height() {
            return height;
        }

        public int alphaAt(int x, int y) {
            check(x, y);
            return rgba[(y * width + x) * 4 + 3] & 0xff;
        }

        public int redAt(int x, int y) {
            check(x, y);
            return rgba[(y * width + x) * 4] & 0xff;
        }

        private void check(int x, int y) {
            if (x < 0 || y < 0 || x >= width || y >= height) {
                throw new IndexOutOfBoundsException(x + "," + y + " outside " + width + "x" + height);
            }
        }
    }
}
