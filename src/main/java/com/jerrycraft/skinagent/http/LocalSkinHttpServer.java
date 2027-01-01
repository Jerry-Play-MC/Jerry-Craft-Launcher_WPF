package com.jerrycraft.skinagent.http;

import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.util.AgentLog;

import java.io.BufferedInputStream;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.URI;
import java.net.URISyntaxException;
import java.nio.charset.StandardCharsets;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.ThreadFactory;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Loopback-only HTTP endpoint used by authlib's ordinary texture downloader.
 *
 * <p>URLs are immutable and content addressed:
 * {@code http://127.0.0.1:<port>/skin/<sha256>.png} and
 * {@code .../cape/<sha256>.png}.</p>
 *
 * <p>This is a deliberately tiny HTTP/1.1 server on a plain ServerSocket
 * rather than the JDK's HttpServer: all threads it creates are daemons, so the
 * agent can never keep a JVM alive after a launcher's main method returns.
 * Only GET/HEAD is needed (the game's texture downloader).</p>
 */
public final class LocalSkinHttpServer {
    private static final int MAX_LINE_BYTES = 8192;
    private static final int MAX_HEADER_LINES = 64;

    private final ServerSocket serverSocket;
    private final ExecutorService executor;
    private final SkinCatalog catalog;
    private final int port;
    private final String baseUrl;
    private final AtomicBoolean running = new AtomicBoolean(true);
    private final Thread acceptThread;

    private LocalSkinHttpServer(ServerSocket serverSocket, ExecutorService executor, SkinCatalog catalog) {
        this.serverSocket = serverSocket;
        this.executor = executor;
        this.catalog = catalog;
        this.port = serverSocket.getLocalPort();
        this.baseUrl = "http://127.0.0.1:" + port;
        this.acceptThread = new Thread(new Runnable() {
            @Override
            public void run() {
                acceptLoop();
            }
        }, "skin-agent-http-accept");
        this.acceptThread.setDaemon(true);
    }

    public static LocalSkinHttpServer start(final SkinCatalog catalog, int requestedPort) throws IOException {
        ServerSocket socket = new ServerSocket();
        socket.setReuseAddress(true);
        socket.bind(new InetSocketAddress(InetAddress.getByName("127.0.0.1"), requestedPort), 16);
        ExecutorService executor = Executors.newFixedThreadPool(2, new ThreadFactory() {
            private final AtomicInteger counter = new AtomicInteger();

            @Override
            public Thread newThread(Runnable runnable) {
                Thread thread = new Thread(runnable, "skin-agent-http-" + counter.incrementAndGet());
                thread.setDaemon(true);
                return thread;
            }
        });
        LocalSkinHttpServer server = new LocalSkinHttpServer(socket, executor, catalog);
        server.acceptThread.start();
        return server;
    }

    public int port() {
        return port;
    }

    public String baseUrl() {
        return baseUrl;
    }

    public String assetUrl(AssetKind kind, String hash) {
        return baseUrl + "/" + kind.wireName() + "/" + hash + ".png";
    }

    /**
     * True only for URLs under this server's own origin.  Used both for the
     * authlib domain-whitelist bypass and for deciding whether an existing
     * textures property is our own (replaceable) injection or a real online
     * skin (must never be touched).
     */
    public boolean isOwnAssetUrl(String url) {
        if (url == null || !url.startsWith(baseUrl + "/")) {
            return false;
        }
        String rest = url.substring(baseUrl.length() + 1);
        int slash = rest.indexOf('/');
        if (slash <= 0) {
            return false;
        }
        AssetKind kind = AssetKind.fromWireName(rest.substring(0, slash));
        if (kind == null) {
            return false;
        }
        String file = rest.substring(slash + 1);
        if (!file.endsWith(".png")) {
            return false;
        }
        String hash = file.substring(0, file.length() - 4);
        return HashUtil.isSha256Hex(hash);
    }

    /**
     * Recognises an asset URL produced by any JESkinAgent process on this
     * machine, regardless of that process's ephemeral port.
     *
     * <p>Minecraft 1.16.5 sends the host's {@code textures} profile property to
     * LAN clients.  The host-side agent creates an unsigned property whose URL
     * points at the host's own 127.0.0.1 port.  On a guest that URL is an
     * unusable loopback address, but it is still recognisably an agent-generated
     * asset reference and can be replaced by the guest's own synchronized copy.
     * Callers must additionally require the property to be unsigned; a signed
     * property is never treated as disposable by this helper.</p>
     */
    public static boolean isAgentLoopbackAssetUrl(String url) {
        if (url == null || !url.startsWith("http://127.0.0.1:")) {
            return false;
        }
        try {
            URI uri = new URI(url);
            if (!"http".equalsIgnoreCase(uri.getScheme())
                    || !"127.0.0.1".equals(uri.getHost())
                    || uri.getPort() <= 0
                    || uri.getRawQuery() != null
                    || uri.getRawFragment() != null) {
                return false;
            }
            String path = uri.getPath();
            if (path == null) {
                return false;
            }
            int slash = path.indexOf('/', 1);
            if (slash <= 0) {
                return false;
            }
            AssetKind kind = AssetKind.fromWireName(path.substring(1, slash));
            if (kind == null) {
                return false;
            }
            String file = path.substring(slash + 1);
            if (!file.endsWith(".png")) {
                return false;
            }
            return HashUtil.isSha256Hex(file.substring(0, file.length() - 4));
        } catch (URISyntaxException invalid) {
            return false;
        }
    }

    public void stop() {
        if (!running.compareAndSet(true, false)) {
            return;
        }
        try {
            serverSocket.close();
        } catch (IOException ignored) {
            // Already closed.
        }
        executor.shutdownNow();
    }

    private void acceptLoop() {
        while (running.get()) {
            try {
                final Socket connection = serverSocket.accept();
                try {
                    executor.execute(new Runnable() {
                        @Override
                        public void run() {
                            handle(connection);
                        }
                    });
                } catch (RejectedExecutionException rejected) {
                    closeQuietly(connection);
                }
            } catch (IOException e) {
                if (running.get()) {
                    AgentLog.debug("local HTTP accept loop stopped: " + e);
                }
                break;
            } catch (Throwable error) {
                AgentLog.warn("unexpected local HTTP accept error", error);
            }
        }
    }

    private void handle(Socket connection) {
        boolean wroteResponse = false;
        try (Socket socket = connection) {
            socket.setSoTimeout(5000);
            InputStream input = new BufferedInputStream(socket.getInputStream());
            String requestLine = readLine(input, MAX_LINE_BYTES);
            if (requestLine == null) {
                return;
            }
            for (int i = 0; i < MAX_HEADER_LINES; i++) {
                String header = readLine(input, MAX_LINE_BYTES);
                if (header == null || header.isEmpty()) {
                    break;
                }
            }
            String[] parts = requestLine.split(" ");
            if (parts.length < 2) {
                wroteResponse = true;
                sendText(socket, 400, "Bad Request", "bad request\n", false);
                return;
            }
            String method = parts[0];
            String target = parts[1];
            boolean head = "HEAD".equalsIgnoreCase(method);
            if (!"GET".equalsIgnoreCase(method) && !head) {
                wroteResponse = true;
                sendText(socket, 405, "Method Not Allowed", "method not allowed\n", false);
                return;
            }
            String path = extractPath(target);
            if ("/health".equals(path)) {
                wroteResponse = true;
                sendText(socket, 200, "OK", "ok\n", head);
                return;
            }
            AssetSpec spec = parseAssetPath(path);
            if (spec == null) {
                wroteResponse = true;
                sendText(socket, 404, "Not Found", "not found\n", head);
                return;
            }
            byte[] data = catalog.readBlob(spec.kind, spec.hash);
            if (data == null) {
                wroteResponse = true;
                sendText(socket, 404, "Not Found", "not found\n", head);
                return;
            }
            wroteResponse = true;
            StringBuilder headers = new StringBuilder(256);
            headers.append("HTTP/1.1 200 OK\r\n");
            headers.append("Content-Type: image/png\r\n");
            headers.append("Content-Length: ").append(data.length).append("\r\n");
            headers.append("Cache-Control: public, max-age=31536000, immutable\r\n");
            headers.append("ETag: \"").append(spec.hash).append("\"\r\n");
            headers.append("X-Content-Type-Options: nosniff\r\n");
            headers.append("Connection: close\r\n\r\n");
            OutputStream output = socket.getOutputStream();
            output.write(headers.toString().getBytes(StandardCharsets.US_ASCII));
            if (!head) {
                output.write(data);
            }
            output.flush();
        } catch (IOException e) {
            if (!wroteResponse) {
                AgentLog.debug("local HTTP connection ended: " + e);
            }
        } catch (Throwable error) {
            if (!wroteResponse) {
                AgentLog.warn("local HTTP request failed", error);
            }
        }
    }

    private static void sendText(Socket socket, int status, String reason, String text, boolean head)
            throws IOException {
        byte[] body = text.getBytes(StandardCharsets.UTF_8);
        String headers = "HTTP/1.1 " + status + " " + reason + "\r\n"
                + "Content-Type: text/plain; charset=utf-8\r\n"
                + "Content-Length: " + body.length + "\r\n"
                + "Connection: close\r\n\r\n";
        OutputStream output = socket.getOutputStream();
        output.write(headers.getBytes(StandardCharsets.US_ASCII));
        if (!head) {
            output.write(body);
        }
        output.flush();
    }

    private static String extractPath(String target) {
        String value = target;
        if (value.startsWith("http://") || value.startsWith("https://")) {
            try {
                value = new URI(value).getRawPath();
            } catch (URISyntaxException e) {
                return "";
            }
            if (value == null) {
                return "";
            }
        }
        int query = value.indexOf('?');
        if (query >= 0) {
            value = value.substring(0, query);
        }
        int fragment = value.indexOf('#');
        if (fragment >= 0) {
            value = value.substring(0, fragment);
        }
        return value;
    }

    private static AssetSpec parseAssetPath(String path) {
        AssetKind kind = null;
        String rest = null;
        if (path.startsWith("/skin/")) {
            kind = AssetKind.SKIN;
            rest = path.substring("/skin/".length());
        } else if (path.startsWith("/skins/")) {
            kind = AssetKind.SKIN;
            rest = path.substring("/skins/".length());
        } else if (path.startsWith("/cape/")) {
            kind = AssetKind.CAPE;
            rest = path.substring("/cape/".length());
        } else if (path.startsWith("/capes/")) {
            kind = AssetKind.CAPE;
            rest = path.substring("/capes/".length());
        }
        if (kind == null || rest == null || !rest.endsWith(".png")) {
            return null;
        }
        String hash = rest.substring(0, rest.length() - 4);
        // Raw path only, no percent-decoding: this strict shape rejects any
        // traversal or encoded slash before it reaches the filesystem lookup.
        if (!HashUtil.isSha256Hex(hash)) {
            return null;
        }
        return new AssetSpec(kind, hash);
    }

    private static String readLine(InputStream input, int maxBytes) throws IOException {
        ByteArrayOutputStream buffer = new ByteArrayOutputStream();
        while (true) {
            int b = input.read();
            if (b < 0) {
                if (buffer.size() == 0) {
                    return null;
                }
                break;
            }
            if (b == '\n') {
                break;
            }
            if (b != '\r') {
                buffer.write(b);
            }
            if (buffer.size() > maxBytes) {
                throw new IOException("HTTP header line too long");
            }
        }
        return new String(buffer.toByteArray(), StandardCharsets.US_ASCII);
    }

    private static void closeQuietly(Socket socket) {
        try {
            socket.close();
        } catch (IOException ignored) {
            // Nothing useful to do here.
        }
    }

    private static final class AssetSpec {
        private final AssetKind kind;
        private final String hash;

        private AssetSpec(AssetKind kind, String hash) {
            this.kind = kind;
            this.hash = hash;
        }
    }
}
