package com.jerrycraft.skinagent.sync;

import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.util.MiniJson;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.util.HashMap;
import java.util.HashSet;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Client for the bounded-window UDP asset protocol used through a
 * Terracotta/EasyTier port forward.  The server is stateless; retries ask for
 * the same chunk window again with the same request id.
 */
public final class AssetUdpClient {
    private static final AtomicInteger NEXT_REQUEST_ID = new AtomicInteger(1);
    private static final int WINDOW_ATTEMPTS = 2;

    private AssetUdpClient() {
    }

    public static Map<String, Object> fetchDigest(InetAddress address, int port, int timeoutMs)
            throws IOException {
        byte[] payload = download(address, port, AssetUdpProtocol.TYPE_DIGEST_REQUEST,
                new byte[0], AssetFetcher.MAX_DIGEST_BYTES, timeoutMs);
        Map<String, Object> digest;
        try {
            digest = MiniJson.parseObject(new String(payload, StandardCharsets.UTF_8));
        } catch (RuntimeException e) {
            throw new IOException("peer sent malformed UDP digest JSON", e);
        }
        if (!"jerrycraft-skin-agent".equals(digest.get("agent"))
                || !(digest.get("v") instanceof Number)
                || ((Number) digest.get("v")).intValue() != 1
                || !"digest".equals(digest.get("type"))) {
            throw new IOException("peer sent an unexpected UDP digest protocol header");
        }
        return digest;
    }

    public static byte[] fetch(InetAddress address, int port, AssetKind kind, String hash,
                               int timeoutMs) throws IOException {
        HashUtil.requireSha256Hex(hash);
        if (kind == null) {
            throw new IllegalArgumentException("asset kind is required");
        }
        byte[] payload = (kind.wireName() + " " + hash).getBytes(StandardCharsets.US_ASCII);
        byte[] data = download(address, port, AssetUdpProtocol.TYPE_ASSET_REQUEST,
                payload, AssetFetcher.MAX_ASSET_BYTES, timeoutMs);
        String actual = HashUtil.sha256Hex(data);
        if (!hash.equals(actual)) {
            throw new IOException("received UDP asset hash mismatch: expected " + hash
                    + " but got " + actual);
        }
        return data;
    }

    /**
     * Pushes an asset through the same UDP forward.  Every chunk repeats the
     * target binding so a lost first datagram cannot leave a half-created
     * server session at the wrong offset.  The receiver acknowledges each
     * chunk and validates SHA-256 plus the PNG format before committing it.
     */
    public static void upload(InetAddress address, int port, AssetKind kind, String username,
                              String expectedHash, byte[] data, int timeoutMs) throws IOException {
        if (address == null || port < 1 || port > 65535) {
            throw new IllegalArgumentException("invalid UDP upload endpoint");
        }
        if (kind == null || username == null || username.isEmpty() || username.length() > 64
                || username.indexOf('\n') >= 0 || username.indexOf('\r') >= 0) {
            throw new IllegalArgumentException("invalid UDP upload binding");
        }
        HashUtil.requireSha256Hex(expectedHash);
        if (data == null || data.length == 0 || data.length > AssetFetcher.MAX_ASSET_BYTES) {
            throw new IOException("invalid UDP upload size");
        }
        String actual = HashUtil.sha256Hex(data);
        if (!expectedHash.equals(actual)) {
            throw new IOException("refusing to upload UDP asset with mismatched hash: expected "
                    + expectedHash + " but got " + actual);
        }
        byte[] prefix = (kind.wireName() + " " + expectedHash + " " + username + "\n")
                .getBytes(StandardCharsets.UTF_8);
        if (prefix.length > AssetUdpProtocol.MAX_UPLOAD_PREFIX) {
            throw new IOException("UDP upload binding is too large");
        }
        int totalChunks = (data.length + AssetUdpProtocol.UPLOAD_CHUNK_SIZE - 1)
                / AssetUdpProtocol.UPLOAD_CHUNK_SIZE;
        int perAttemptTimeout = Math.max(100, timeoutMs);
        int requestId = NEXT_REQUEST_ID.getAndIncrement();
        DatagramSocket socket = new DatagramSocket();
        try {
            socket.connect(address, port);
            socket.setReceiveBufferSize(256 * 1024);
            byte[] receiveBuffer = new byte[AssetUdpProtocol.MAX_DATAGRAM + 64];
            for (int windowStart = 0; windowStart < totalChunks;
                 windowStart += AssetUdpProtocol.WINDOW_SIZE) {
                int expectedEnd = Math.min(totalChunks,
                        windowStart + AssetUdpProtocol.WINDOW_SIZE);
                Set<Integer> acknowledged = new HashSet<Integer>();
                for (int attempt = 0; attempt < 3; attempt++) {
                    for (int seq = windowStart; seq < expectedEnd; seq++) {
                        if (acknowledged.contains(Integer.valueOf(seq))) {
                            continue;
                        }
                        int offset = seq * AssetUdpProtocol.UPLOAD_CHUNK_SIZE;
                        int length = Math.min(AssetUdpProtocol.UPLOAD_CHUNK_SIZE,
                                data.length - offset);
                        byte[] payload = new byte[prefix.length + length];
                        System.arraycopy(prefix, 0, payload, 0, prefix.length);
                        System.arraycopy(data, offset, payload, prefix.length, length);
                        byte[] datagram = AssetUdpProtocol.encode(
                                AssetUdpProtocol.TYPE_UPLOAD_CHUNK, requestId, seq,
                                totalChunks, data.length, payload, 0, payload.length);
                        socket.send(new DatagramPacket(datagram, datagram.length, address, port));
                    }
                    long deadline = System.currentTimeMillis() + perAttemptTimeout;
                    while (acknowledged.size() < expectedEnd - windowStart) {
                        long remaining = deadline - System.currentTimeMillis();
                        if (remaining <= 0) {
                            break;
                        }
                        DatagramPacket inbound = new DatagramPacket(receiveBuffer,
                                receiveBuffer.length);
                        socket.setSoTimeout((int) Math.min(Integer.MAX_VALUE, remaining));
                        try {
                            socket.receive(inbound);
                        } catch (SocketTimeoutException timedOut) {
                            break;
                        }
                        AssetUdpProtocol.Frame frame;
                        try {
                            frame = AssetUdpProtocol.decode(inbound.getData(), inbound.getLength());
                        } catch (IllegalArgumentException malformed) {
                            continue;
                        }
                        if (frame == null || frame.id != requestId) {
                            continue;
                        }
                        if (frame.type == AssetUdpProtocol.TYPE_ERROR) {
                            throw new IOException("peer refused UDP upload: "
                                    + new String(frame.payload, StandardCharsets.UTF_8));
                        }
                        if (frame.type == AssetUdpProtocol.TYPE_UPLOAD_ACK
                                && frame.seq >= windowStart && frame.seq < expectedEnd) {
                            acknowledged.add(Integer.valueOf(frame.seq));
                        }
                    }
                    if (acknowledged.size() == expectedEnd - windowStart) {
                        break;
                    }
                }
                if (acknowledged.size() != expectedEnd - windowStart) {
                    throw new SocketTimeoutException("timed out uploading UDP asset at chunk "
                            + windowStart + " (" + acknowledged.size() + "/"
                            + (expectedEnd - windowStart) + " acknowledged)");
                }
            }
        } finally {
            socket.close();
        }
    }

    private static byte[] download(InetAddress address, int port, int requestType,
                                   byte[] requestPayload, int maxBytes, int timeoutMs)
            throws IOException {
        if (address == null) {
            throw new IllegalArgumentException("peer address is required");
        }
        if (port < 1 || port > 65535) {
            throw new IllegalArgumentException("invalid UDP peer port: " + port);
        }
        int perAttemptTimeout = Math.max(100, timeoutMs);
        DatagramSocket socket = new DatagramSocket();
        try {
            socket.connect(address, port);
            socket.setReceiveBufferSize(256 * 1024);
            ByteArrayOutputStream result = new ByteArrayOutputStream();
            int totalChunks = -1;
            int totalLength = -1;
            int windowStart = 0;
            byte[] receiveBuffer = new byte[AssetUdpProtocol.MAX_DATAGRAM + 64];
            while (totalChunks < 0 || windowStart < totalChunks) {
                int requestId = NEXT_REQUEST_ID.getAndIncrement();
                byte[] request = AssetUdpProtocol.encode(requestType, requestId, windowStart,
                        0, 0, requestPayload, 0, requestPayload.length);
                Map<Integer, byte[]> received = new HashMap<Integer, byte[]>();
                int windowTotalChunks = totalChunks;
                int windowTotalLength = totalLength;
                for (int attempt = 0; attempt < WINDOW_ATTEMPTS; attempt++) {
                    DatagramPacket outbound = new DatagramPacket(request, request.length, address, port);
                    socket.send(outbound);
                    long deadline = System.currentTimeMillis() + perAttemptTimeout;
                    while (true) {
                        long remaining = deadline - System.currentTimeMillis();
                        if (remaining <= 0) {
                            break;
                        }
                        DatagramPacket inbound = new DatagramPacket(receiveBuffer, receiveBuffer.length);
                        socket.setSoTimeout((int) Math.min(Integer.MAX_VALUE, remaining));
                        try {
                            socket.receive(inbound);
                        } catch (SocketTimeoutException timedOut) {
                            break;
                        }
                        AssetUdpProtocol.Frame frame;
                        try {
                            frame = AssetUdpProtocol.decode(inbound.getData(), inbound.getLength());
                        } catch (IllegalArgumentException malformed) {
                            continue;
                        }
                        if (frame == null || frame.id != requestId) {
                            continue;
                        }
                        if (frame.type == AssetUdpProtocol.TYPE_ERROR) {
                            String reason = new String(frame.payload, StandardCharsets.UTF_8);
                            throw new IOException("peer refused UDP request: " + reason);
                        }
                        if (frame.type != AssetUdpProtocol.TYPE_DATA) {
                            continue;
                        }
                        if (frame.totalLength < 1 || frame.totalLength > maxBytes) {
                            throw new IOException("peer announced an invalid UDP transfer length: "
                                    + frame.totalLength);
                        }
                        int announcedChunks = (frame.totalLength + AssetUdpProtocol.CHUNK_SIZE - 1)
                                / AssetUdpProtocol.CHUNK_SIZE;
                        if (frame.totalChunks != announcedChunks) {
                            throw new IOException("peer announced inconsistent UDP chunk count");
                        }
                        if (windowTotalChunks < 0) {
                            windowTotalChunks = frame.totalChunks;
                            windowTotalLength = frame.totalLength;
                        } else if (frame.totalChunks != windowTotalChunks
                                || frame.totalLength != windowTotalLength) {
                            throw new IOException("peer changed UDP transfer size mid-download");
                        }
                        int expectedEnd = Math.min(windowTotalChunks,
                                windowStart + AssetUdpProtocol.WINDOW_SIZE);
                        if (frame.seq < windowStart || frame.seq >= expectedEnd) {
                            continue;
                        }
                        int expectedPayload = frame.seq == windowTotalChunks - 1
                                ? windowTotalLength - frame.seq * AssetUdpProtocol.CHUNK_SIZE
                                : AssetUdpProtocol.CHUNK_SIZE;
                        if (frame.payload.length != expectedPayload) {
                            throw new IOException("peer sent a UDP chunk with the wrong length");
                        }
                        received.put(Integer.valueOf(frame.seq), frame.payload);
                        if (received.size() == expectedEnd - windowStart) {
                            break;
                        }
                    }
                    if (!received.isEmpty() && windowTotalChunks >= 0) {
                        int unsent = windowTotalChunks - windowStart;
                        int expectedCount = Math.min(AssetUdpProtocol.WINDOW_SIZE, unsent);
                        if (received.size() == expectedCount) {
                            break;
                        }
                    }
                }
                if (windowTotalChunks < 0) {
                    throw new SocketTimeoutException("timed out waiting for UDP peer " + address + ":"
                            + port + " at chunk " + windowStart);
                }
                int expectedEnd = Math.min(windowTotalChunks,
                        windowStart + AssetUdpProtocol.WINDOW_SIZE);
                int expectedCount = expectedEnd - windowStart;
                if (received.size() != expectedCount) {
                    throw new SocketTimeoutException("timed out receiving UDP window at chunk "
                            + windowStart + " (" + received.size() + "/" + expectedCount + " chunks)");
                }
                for (int seq = windowStart; seq < expectedEnd; seq++) {
                    byte[] chunk = received.get(Integer.valueOf(seq));
                    if (chunk == null) {
                        throw new SocketTimeoutException("missing UDP chunk " + seq);
                    }
                    result.write(chunk, 0, chunk.length);
                }
                totalChunks = windowTotalChunks;
                totalLength = windowTotalLength;
                windowStart = expectedEnd;
            }
            byte[] data = result.toByteArray();
            if (data.length != totalLength) {
                throw new IOException("UDP transfer length mismatch: expected " + totalLength
                        + " but received " + data.length);
            }
            return data;
        } finally {
            socket.close();
        }
    }
}
