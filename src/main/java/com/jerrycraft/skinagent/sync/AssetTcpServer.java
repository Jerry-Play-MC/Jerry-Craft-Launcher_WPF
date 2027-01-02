package com.jerrycraft.skinagent.sync;

import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.util.AgentLog;
import com.jerrycraft.skinagent.util.MiniJson;

import java.io.BufferedReader;
import java.io.Closeable;
import java.io.IOException;
import java.io.InputStreamReader;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.nio.charset.StandardCharsets;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.ThreadFactory;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Tiny LAN-only TCP endpoint serving already stored, content-addressed PNGs.
 * Protocol (one request per connection, ASCII line plus binary body):
 *
 * <pre>
 * GET skin &lt;64 hex sha256&gt;\n
 * OK &lt;length&gt;\n&lt;length bytes&gt;
 * ERR not-found\n
 * PING\n
 * PONG\n
 * DIGEST\n
 * OK &lt;length&gt;\n&lt;UTF-8 JSON digest&gt;
 * </pre>
 */
public final class AssetTcpServer implements Closeable {
    private final SkinCatalog catalog;
    private final ServerSocket serverSocket;
    private final ExecutorService workers;
    private final Thread acceptThread;
    private volatile boolean running;

    public AssetTcpServer(SkinCatalog catalog, int requestedPort) throws IOException {
        this.catalog = catalog;
        this.serverSocket = new ServerSocket();
        this.serverSocket.setReuseAddress(true);
        // EasyTier's no-tun port forward targets the peer's IPv4 virtual
        // address.  Bind an explicit IPv4 wildcard so Windows does not leave
        // us with an IPv6-only ("::") listener that the forward cannot use.
        this.serverSocket.bind(new InetSocketAddress(InetAddress.getByName("0.0.0.0"), requestedPort), 32);
        this.workers = Executors.newCachedThreadPool(new ThreadFactory() {
            private final AtomicInteger counter = new AtomicInteger();

            @Override
            public Thread newThread(Runnable runnable) {
                Thread thread = new Thread(runnable, "skin-agent-tcp-" + counter.incrementAndGet());
                thread.setDaemon(true);
                return thread;
            }
        });
        this.acceptThread = new Thread(new Runnable() {
            @Override
            public void run() {
                acceptLoop();
            }
        }, "skin-agent-tcp-accept");
        this.acceptThread.setDaemon(true);
    }

    public void start() {
        running = true;
        acceptThread.start();
    }

    public int port() {
        return serverSocket.getLocalPort();
    }

    private void acceptLoop() {
        while (running) {
            try {
                final Socket socket = serverSocket.accept();
                try {
                    workers.execute(new Runnable() {
                        @Override
                        public void run() {
                            handle(socket);
                        }
                    });
                } catch (RejectedExecutionException e) {
                    closeQuietly(socket);
                }
            } catch (IOException e) {
                if (running) {
                    AgentLog.debug("asset TCP accept stopped: " + e);
                }
                break;
            } catch (Throwable error) {
                AgentLog.warn("unexpected asset TCP accept error", error);
            }
        }
    }

    private void handle(Socket socket) {
        try (Socket connection = socket) {
            connection.setSoTimeout(5000);
            BufferedReader reader = new BufferedReader(new InputStreamReader(
                    connection.getInputStream(), StandardCharsets.US_ASCII));
            String line = reader.readLine();
            if (line == null) {
                return;
            }
            OutputStream output = connection.getOutputStream();
            String trimmed = line.trim();
            if ("PING".equals(trimmed)) {
                writeText(output, "PONG\n");
                return;
            }
            if ("DIGEST".equals(trimmed)) {
                Map<String, Object> message = new LinkedHashMap<String, Object>();
                message.put("agent", "jerrycraft-skin-agent");
                message.put("v", Integer.valueOf(1));
                message.put("type", "digest");
                message.put("skins", catalog.digest(AssetKind.SKIN));
                message.put("capes", catalog.digest(AssetKind.CAPE));
                byte[] payload = MiniJson.stringify(message).getBytes(StandardCharsets.UTF_8);
                output.write(("OK " + payload.length + "\n").getBytes(StandardCharsets.US_ASCII));
                output.write(payload);
                output.flush();
                return;
            }
            String[] parts = trimmed.split(" ", 3);
            if (parts.length != 3 || !"GET".equals(parts[0])) {
                writeText(output, "ERR bad-request\n");
                return;
            }
            AssetKind kind = AssetKind.fromWireName(parts[1]);
            String hash = parts[2];
            if (kind == null || !HashUtil.isSha256Hex(hash)) {
                writeText(output, "ERR bad-request\n");
                return;
            }
            byte[] data = catalog.readBlob(kind, hash);
            if (data == null) {
                writeText(output, "ERR not-found\n");
                return;
            }
            output.write(("OK " + data.length + "\n").getBytes(StandardCharsets.US_ASCII));
            output.write(data);
            output.flush();
        } catch (IOException e) {
            AgentLog.debug("asset TCP connection ended: " + e);
        } catch (Throwable error) {
            AgentLog.warn("asset TCP request failed", error);
        }
    }

    private static void writeText(OutputStream output, String text) throws IOException {
        output.write(text.getBytes(StandardCharsets.US_ASCII));
        output.flush();
    }

    private static void closeQuietly(Socket socket) {
        try {
            socket.close();
        } catch (IOException ignored) {
            // Nothing useful to do here.
        }
    }

    @Override
    public void close() {
        running = false;
        try {
            serverSocket.close();
        } catch (IOException ignored) {
            // Already closed.
        }
        workers.shutdownNow();
    }
}
