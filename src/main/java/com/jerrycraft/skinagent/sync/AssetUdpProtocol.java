package com.jerrycraft.skinagent.sync;

import java.nio.ByteBuffer;
import java.nio.ByteOrder;

/**
 * Small framed protocol for sharing catalog digests and PNG blobs over a
 * Terracotta/EasyTier UDP port forward.
 *
 * <p>A request fetches one bounded window of chunks.  The client asks for the
 * next window after the current one is complete, so the server stays
 * stateless and a lost datagram only costs one window retransmission.</p>
 */
final class AssetUdpProtocol {
    static final int MAGIC = 0x4A534155; // "JSAU"
    static final int VERSION = 1;
    static final int HEADER_SIZE = 24;
    static final int TYPE_DIGEST_REQUEST = 1;
    static final int TYPE_ASSET_REQUEST = 2;
    static final int TYPE_DATA = 3;
    static final int TYPE_ERROR = 4;
    static final int TYPE_UPLOAD_CHUNK = 5;
    static final int TYPE_UPLOAD_ACK = 6;
    static final int CHUNK_SIZE = 1024;
    static final int WINDOW_SIZE = 12;
    static final int MAX_DATAGRAM = HEADER_SIZE + CHUNK_SIZE;
    static final int MAX_ERROR_LENGTH = 512;
    /** Room for kind, SHA-256, a UTF-8 username and a newline repeated on every upload chunk. */
    static final int MAX_UPLOAD_PREFIX = 384;
    static final int UPLOAD_CHUNK_SIZE = CHUNK_SIZE - MAX_UPLOAD_PREFIX;

    private AssetUdpProtocol() {
    }

    static final class Frame {
        final int type;
        final int id;
        final int seq;
        final int totalChunks;
        final int totalLength;
        final byte[] payload;

        Frame(int type, int id, int seq, int totalChunks, int totalLength,
              byte[] payload) {
            this.type = type;
            this.id = id;
            this.seq = seq;
            this.totalChunks = totalChunks;
            this.totalLength = totalLength;
            this.payload = payload;
        }
    }

    static byte[] encode(int type, int id, int seq, int totalChunks,
                         int totalLength, byte[] payload, int offset, int length) {
        if (length < 0 || length > CHUNK_SIZE) {
            throw new IllegalArgumentException("invalid UDP payload length: " + length);
        }
        ByteBuffer buffer = ByteBuffer.allocate(HEADER_SIZE + length)
                .order(ByteOrder.BIG_ENDIAN);
        buffer.putInt(MAGIC);
        buffer.put((byte) VERSION);
        buffer.put((byte) type);
        buffer.putShort((short) 0);
        buffer.putInt(id);
        buffer.putInt(seq);
        buffer.putInt(totalChunks);
        buffer.putInt(totalLength);
        if (length > 0) {
            buffer.put(payload, offset, length);
        }
        return buffer.array();
    }

    /**
     * @return null for a datagram that is not part of this protocol
     * @throws IllegalArgumentException for a header from this protocol with
     *                                  invalid lengths or negative counters
     */
    static Frame decode(byte[] data, int length) {
        if (data == null || length < HEADER_SIZE || length > MAX_DATAGRAM + 64) {
            return null;
        }
        ByteBuffer buffer = ByteBuffer.wrap(data, 0, length).order(ByteOrder.BIG_ENDIAN);
        if (buffer.getInt() != MAGIC || (buffer.get() & 0xff) != VERSION) {
            return null;
        }
        int type = buffer.get() & 0xff;
        buffer.getShort(); // reserved flags
        int id = buffer.getInt();
        int seq = buffer.getInt();
        int totalChunks = buffer.getInt();
        int totalLength = buffer.getInt();
        int payloadLength = length - HEADER_SIZE;
        if (payloadLength > CHUNK_SIZE) {
            throw new IllegalArgumentException("UDP frame payload is too large");
        }
        if (seq < 0 || totalChunks < 0 || totalLength < 0) {
            throw new IllegalArgumentException("UDP frame has a negative counter");
        }
        if (type != TYPE_DIGEST_REQUEST && type != TYPE_ASSET_REQUEST
                && type != TYPE_DATA && type != TYPE_ERROR
                && type != TYPE_UPLOAD_CHUNK && type != TYPE_UPLOAD_ACK) {
            throw new IllegalArgumentException("unknown UDP frame type: " + type);
        }
        byte[] payload = new byte[payloadLength];
        buffer.get(payload);
        return new Frame(type, id, seq, totalChunks, totalLength, payload);
    }
}
