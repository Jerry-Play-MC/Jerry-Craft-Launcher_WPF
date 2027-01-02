package com.jerrycraft.skinagent.sync;

import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.util.AgentLog;
import com.jerrycraft.skinagent.util.MiniJson;

import java.io.ByteArrayOutputStream;
import java.io.Closeable;
import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.SocketException;
import java.nio.charset.StandardCharsets;
import java.util.Arrays;
import java.util.HashMap;
import java.util.Iterator;
import java.util.LinkedHashMap;
import java.util.Map;

/**
 * UDP endpoint for content-addressed PNGs and catalog digests.  Binds an IPv4
 * wildcard so EasyTier's no-tun port forward can deliver datagrams from a
 * remote virtual peer without requiring an OS route to that peer's address.
 */
public final class AssetUdpServer implements Closeable {
    private static final long UPLOAD_IDLE_MS = 30000L;
    private static final int MAX_UPLOAD_SESSIONS = 8;

    private final SkinCatalog catalog;
    private final DatagramSocket socket;
    private final Thread receiveThread;
    private final Map<String, UploadSession> uploads = new LinkedHashMap<String, UploadSession>();
    private volatile boolean running;

    public AssetUdpServer(SkinCatalog catalog, int requestedPort) throws IOException {
        if (catalog == null) {
            throw new IllegalArgumentException("catalog is required");
        }
        this.catalog = catalog;
        this.socket = new DatagramSocket(null);
        try {
            this.socket.setReceiveBufferSize(256 * 1024);
            this.socket.setSendBufferSize(256 * 1024);
            this.socket.bind(new InetSocketAddress(InetAddress.getByName("0.0.0.0"), requestedPort));
        } catch (IOException error) {
            this.socket.close();
            throw error;
        }
        this.receiveThread = new Thread(new Runnable() {
            @Override
            public void run() {
                receiveLoop();
            }
        }, "skin-agent-udp");
        this.receiveThread.setDaemon(true);
    }

    public void start() {
        running = true;
        receiveThread.start();
    }

    public int port() {
        return socket.getLocalPort();
    }

    private void receiveLoop() {
        byte[] buffer = new byte[AssetUdpProtocol.MAX_DATAGRAM + 64];
        while (running) {
            DatagramPacket packet = new DatagramPacket(buffer, buffer.length);
            try {
                socket.receive(packet);
                handle(packet);
            } catch (SocketException error) {
                if (running) {
                    AgentLog.debug("asset UDP receive stopped: " + error);
                }
                break;
            } catch (IOException error) {
                if (running) {
                    AgentLog.debug("asset UDP receive error: " + error);
                }
            } catch (Throwable error) {
                if (running) {
                    AgentLog.warn("unexpected asset UDP request error", error);
                }
            }
        }
    }

    private void handle(DatagramPacket packet) throws IOException {
        AssetUdpProtocol.Frame request;
        try {
            request = AssetUdpProtocol.decode(packet.getData(), packet.getLength());
        } catch (IllegalArgumentException malformed) {
            return;
        }
        if (request == null) {
            return;
        }
        if (request.type == AssetUdpProtocol.TYPE_UPLOAD_CHUNK) {
            handleUpload(packet, request);
            return;
        }
        if (request.type != AssetUdpProtocol.TYPE_DIGEST_REQUEST
                && request.type != AssetUdpProtocol.TYPE_ASSET_REQUEST) {
            return;
        }
        try {
            if (request.type == AssetUdpProtocol.TYPE_DIGEST_REQUEST) {
                Map<String, Object> message = new LinkedHashMap<String, Object>();
                message.put("agent", "jerrycraft-skin-agent");
                message.put("v", Integer.valueOf(1));
                message.put("type", "digest");
                message.put("skins", catalog.digest(AssetKind.SKIN));
                message.put("capes", catalog.digest(AssetKind.CAPE));
                byte[] payload = MiniJson.stringify(message).getBytes(StandardCharsets.UTF_8);
                if (payload.length > AssetFetcher.MAX_DIGEST_BYTES) {
                    sendError(packet, request.id, "ERR digest-too-large");
                    return;
                }
                sendWindow(packet, request.id, request.seq, payload);
                return;
            }
            String body = new String(request.payload, StandardCharsets.US_ASCII).trim();
            String[] parts = body.split(" ", 3);
            if (parts.length != 2) {
                sendError(packet, request.id, "ERR bad-request");
                return;
            }
            AssetKind kind = AssetKind.fromWireName(parts[0]);
            String hash = parts[1];
            if (kind == null || !HashUtil.isSha256Hex(hash)) {
                sendError(packet, request.id, "ERR bad-request");
                return;
            }
            byte[] data = catalog.readBlob(kind, hash);
            if (data == null) {
                sendError(packet, request.id, "ERR not-found");
                return;
            }
            if (data.length == 0 || data.length > AssetFetcher.MAX_ASSET_BYTES) {
                sendError(packet, request.id, "ERR asset-too-large");
                return;
            }
            sendWindow(packet, request.id, request.seq, data);
        } catch (IOException error) {
            AgentLog.debug("asset UDP request failed: " + error);
            sendError(packet, request.id, "ERR server-error");
        } catch (RuntimeException error) {
            AgentLog.debug("asset UDP request was rejected: " + error);
            sendError(packet, request.id, "ERR bad-request");
        }
    }

    /**
     * Guest machines cannot accept inbound connections through Terracotta.
     * They upload their own PNGs over the existing guest-to-host forward;
     * each chunk is acknowledged, and only a complete asset whose hash and
     * PNG format validate is committed to the host catalog.
     */
    private void handleUpload(DatagramPacket packet, AssetUdpProtocol.Frame request)
            throws IOException {
        long now = System.currentTimeMillis();
        expireUploads(now);
        UploadMeta meta = parseUploadMeta(request.payload);
        if (meta == null) {
            sendError(packet, request.id, "ERR bad-upload-binding");
            return;
        }
        int expectedChunks = (request.totalLength + AssetUdpProtocol.UPLOAD_CHUNK_SIZE - 1)
                / AssetUdpProtocol.UPLOAD_CHUNK_SIZE;
        if (request.totalLength < 1 || request.totalLength > AssetFetcher.MAX_ASSET_BYTES
                || request.totalChunks != expectedChunks
                || request.seq < 0 || request.seq >= expectedChunks) {
            sendError(packet, request.id, "ERR bad-upload-size");
            return;
        }
        int chunkLength = request.payload.length - meta.prefixLength;
        int expectedLength = request.seq == expectedChunks - 1
                ? request.totalLength - request.seq * AssetUdpProtocol.UPLOAD_CHUNK_SIZE
                : AssetUdpProtocol.UPLOAD_CHUNK_SIZE;
        if (chunkLength != expectedLength) {
            sendError(packet, request.id, "ERR bad-upload-chunk");
            return;
        }

        String key = packet.getAddress().getHostAddress() + ":" + packet.getPort()
                + "|" + request.id;
        UploadSession session = uploads.get(key);
        if (session != null && !session.meta.sameAs(meta)) {
            sendError(packet, request.id, "ERR upload-binding-changed");
            return;
        }
        if (session != null && session.completed) {
            session.lastActivity = now;
            sendAck(packet, request.id, request.seq);
            return;
        }
        if (session == null) {
            if (uploads.size() >= MAX_UPLOAD_SESSIONS) {
                sendError(packet, request.id, "ERR too-many-uploads");
                return;
            }
            session = new UploadSession(meta, request.totalChunks, request.totalLength);
            uploads.put(key, session);
        }
        session.lastActivity = now;
        if (session.chunks.containsKey(Integer.valueOf(request.seq))) {
            sendAck(packet, request.id, request.seq);
            return;
        }
        session.chunks.put(Integer.valueOf(request.seq),
                Arrays.copyOfRange(request.payload, meta.prefixLength, request.payload.length));
        if (session.chunks.size() < session.totalChunks) {
            sendAck(packet, request.id, request.seq);
            return;
        }

        ByteArrayOutputStream assembled = new ByteArrayOutputStream(session.totalLength);
        for (int seq = 0; seq < session.totalChunks; seq++) {
            byte[] chunk = session.chunks.get(Integer.valueOf(seq));
            if (chunk == null) {
                sendError(packet, request.id, "ERR upload-incomplete");
                return;
            }
            assembled.write(chunk, 0, chunk.length);
        }
        byte[] data = assembled.toByteArray();
        if (data.length != session.totalLength
                || !session.meta.hash.equals(HashUtil.sha256Hex(data))) {
            uploads.remove(key);
            sendError(packet, request.id, "ERR upload-hash-mismatch");
            return;
        }
        try {
            catalog.applyRemote(session.meta.kind, session.meta.username,
                    session.meta.hash, data);
        } catch (IOException error) {
            uploads.remove(key);
            AgentLog.debug("UDP upload rejected: " + error);
            sendError(packet, request.id, "ERR upload-rejected");
            return;
        } catch (RuntimeException error) {
            uploads.remove(key);
            AgentLog.debug("UDP upload rejected: " + error);
            sendError(packet, request.id, "ERR upload-rejected");
            return;
        }
        session.completed = true;
        session.chunks.clear();
        AgentLog.info("Terracotta received %s for %s (%d bytes, sha256=%s)",
                session.meta.kind.wireName(), session.meta.username, data.length,
                session.meta.hash);
        sendAck(packet, request.id, request.seq);
    }

    private void expireUploads(long now) {
        for (Iterator<Map.Entry<String, UploadSession>> iterator = uploads.entrySet().iterator();
             iterator.hasNext(); ) {
            Map.Entry<String, UploadSession> entry = iterator.next();
            if (now - entry.getValue().lastActivity > UPLOAD_IDLE_MS) {
                iterator.remove();
            }
        }
    }

    private static UploadMeta parseUploadMeta(byte[] payload) {
        int limit = Math.min(payload.length, AssetUdpProtocol.MAX_UPLOAD_PREFIX);
        int newline = -1;
        for (int i = 0; i < limit; i++) {
            if (payload[i] == '\n') {
                newline = i;
                break;
            }
        }
        if (newline <= 0) {
            return null;
        }
        String line = new String(payload, 0, newline, StandardCharsets.UTF_8);
        int first = line.indexOf(' ');
        int second = first < 0 ? -1 : line.indexOf(' ', first + 1);
        if (first <= 0 || second <= first + 1) {
            return null;
        }
        AssetKind kind = AssetKind.fromWireName(line.substring(0, first));
        String hash = line.substring(first + 1, second);
        String username = line.substring(second + 1);
        if (kind == null || !HashUtil.isSha256Hex(hash)
                || username.isEmpty() || username.length() > 64
                || username.indexOf('\r') >= 0) {
            return null;
        }
        return new UploadMeta(kind, hash, username, newline + 1);
    }

    private void sendAck(DatagramPacket request, int id, int seq) throws IOException {
        byte[] datagram = AssetUdpProtocol.encode(AssetUdpProtocol.TYPE_UPLOAD_ACK, id, seq,
                0, 0, new byte[0], 0, 0);
        socket.send(new DatagramPacket(datagram, datagram.length,
                request.getAddress(), request.getPort()));
    }

    private void sendWindow(DatagramPacket request, int id, int startChunk, byte[] payload)
            throws IOException {
        int totalChunks = (payload.length + AssetUdpProtocol.CHUNK_SIZE - 1)
                / AssetUdpProtocol.CHUNK_SIZE;
        if (startChunk < 0 || startChunk >= totalChunks) {
            sendError(request, id, "ERR bad-window");
            return;
        }
        int end = Math.min(totalChunks, startChunk + AssetUdpProtocol.WINDOW_SIZE);
        for (int seq = startChunk; seq < end; seq++) {
            int offset = seq * AssetUdpProtocol.CHUNK_SIZE;
            int length = Math.min(AssetUdpProtocol.CHUNK_SIZE, payload.length - offset);
            byte[] datagram = AssetUdpProtocol.encode(AssetUdpProtocol.TYPE_DATA, id, seq,
                    totalChunks, payload.length, payload, offset, length);
            socket.send(new DatagramPacket(datagram, datagram.length,
                    request.getAddress(), request.getPort()));
        }
    }

    private void sendError(DatagramPacket request, int id, String message) {
        try {
            String safe = message.length() > AssetUdpProtocol.MAX_ERROR_LENGTH
                    ? message.substring(0, AssetUdpProtocol.MAX_ERROR_LENGTH) : message;
            byte[] payload = safe.getBytes(StandardCharsets.UTF_8);
            byte[] datagram = AssetUdpProtocol.encode(AssetUdpProtocol.TYPE_ERROR, id, 0,
                    1, payload.length, payload, 0, payload.length);
            socket.send(new DatagramPacket(datagram, datagram.length,
                    request.getAddress(), request.getPort()));
        } catch (IOException ignored) {
            // The requester will retry.
        }
    }

    @Override
    public void close() {
        running = false;
        socket.close();
    }

    private static final class UploadMeta {
        final AssetKind kind;
        final String hash;
        final String username;
        final int prefixLength;

        UploadMeta(AssetKind kind, String hash, String username, int prefixLength) {
            this.kind = kind;
            this.hash = hash;
            this.username = username;
            this.prefixLength = prefixLength;
        }

        boolean sameAs(UploadMeta other) {
            return other != null && kind == other.kind && hash.equals(other.hash)
                    && username.equals(other.username)
                    && prefixLength == other.prefixLength;
        }
    }

    private static final class UploadSession {
        final UploadMeta meta;
        final int totalChunks;
        final int totalLength;
        final Map<Integer, byte[]> chunks = new HashMap<Integer, byte[]>();
        long lastActivity;
        boolean completed;

        UploadSession(UploadMeta meta, int totalChunks, int totalLength) {
            this.meta = meta;
            this.totalChunks = totalChunks;
            this.totalLength = totalLength;
        }
    }
}
