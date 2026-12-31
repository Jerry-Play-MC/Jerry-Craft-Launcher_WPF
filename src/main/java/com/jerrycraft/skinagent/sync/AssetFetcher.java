package com.jerrycraft.skinagent.sync;

import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.Socket;
import java.nio.charset.StandardCharsets;

/** Client side of the asset TCP protocol used by {@link AssetTcpServer}. */
public final class AssetFetcher {
    public static final int MAX_ASSET_BYTES = 4 * 1024 * 1024;

    private AssetFetcher() {
    }

    public static byte[] fetch(InetAddress address, int port, AssetKind kind, String hash, int timeoutMs)
            throws IOException {
        HashUtil.requireSha256Hex(hash);
        Socket socket = new Socket();
        try {
            socket.connect(new InetSocketAddress(address, port), timeoutMs);
            socket.setSoTimeout(timeoutMs);
            OutputStream output = socket.getOutputStream();
            output.write(("GET " + kind.wireName() + " " + hash + "\n").getBytes(StandardCharsets.US_ASCII));
            output.flush();
            InputStream input = socket.getInputStream();
            String status = readLine(input, 128);
            if (status == null) {
                throw new IOException("peer closed the connection before replying");
            }
            if (!status.startsWith("OK ")) {
                throw new IOException("peer refused asset request: " + status);
            }
            int length;
            try {
                length = Integer.parseInt(status.substring(3).trim());
            } catch (NumberFormatException e) {
                throw new IOException("peer sent an invalid asset length: " + status);
            }
            if (length <= 0 || length > MAX_ASSET_BYTES) {
                throw new IOException("peer announced an invalid asset length: " + length);
            }
            byte[] data = new byte[length];
            int offset = 0;
            while (offset < length) {
                int read = input.read(data, offset, length - offset);
                if (read < 0) {
                    throw new IOException("peer closed the connection mid-transfer");
                }
                offset += read;
            }
            String actual = HashUtil.sha256Hex(data);
            if (!hash.equals(actual)) {
                throw new IOException("received asset hash mismatch: expected " + hash + " but got " + actual);
            }
            return data;
        } finally {
            try {
                socket.close();
            } catch (IOException ignored) {
                // Nothing useful to do here.
            }
        }
    }

    private static String readLine(InputStream input, int maxLength) throws IOException {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        while (buffer.size() <= maxLength) {
            int b = input.read();
            if (b < 0) {
                return buffer.size() == 0 ? null : new String(buffer.toByteArray(), StandardCharsets.US_ASCII);
            }
            if (b == '\n') {
                break;
            }
            if (b != '\r') {
                buffer.write(b);
            }
        }
        if (buffer.size() > maxLength) {
            throw new IOException("line from peer is too long");
        }
        return new String(buffer.toByteArray(), StandardCharsets.US_ASCII);
    }
}
