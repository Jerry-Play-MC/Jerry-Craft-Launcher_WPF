package com.jerrycraft.skinagent.mapping;

import com.jerrycraft.skinagent.util.AgentLog;
import com.jerrycraft.skinagent.util.MiniJson;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.MalformedURLException;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.AtomicMoveNotSupportedException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;
import java.util.List;
import java.util.Locale;
import java.util.Map;
import java.util.concurrent.atomic.AtomicLong;

/**
 * Downloads Mojang's official client mapping table for one vanilla Minecraft
 * version and stores it as {@code mappings\<vanillaVersion>.txt}.
 *
 * <p>Only the official manifest URL is used by default.  The client_mappings
 * size and SHA-1 from the version JSON are verified before an atomic rename,
 * so a partial, truncated or substituted download is never exposed as a
 * mapping table.  If this version is already present no network request is
 * made.</p>
 */
public final class MojangMappingDownloader {
    public static final String DEFAULT_VERSION_MANIFEST_URL =
            "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
    private static final int CONNECT_TIMEOUT_MS = 15000;
    private static final int READ_TIMEOUT_MS = 60000;
    private static final int MAX_JSON_BYTES = 8 * 1024 * 1024;
    private static final long MAX_MAPPING_BYTES = 64L * 1024 * 1024;
    private static final long PROGRESS_INTERVAL_NANOS = 1_000_000_000L;
    private static final String USER_AGENT = "JerryCraftSkinAgent/0.1 (mapping downloader)";
    private static final char[] HEX = "0123456789abcdef".toCharArray();

    private final URL manifestUrl;

    public MojangMappingDownloader() {
        this(DEFAULT_VERSION_MANIFEST_URL);
    }

    public MojangMappingDownloader(String manifestUrl) {
        try {
            URL parsed = new URL(manifestUrl);
            requireHttp(parsed);
            this.manifestUrl = parsed;
        } catch (MalformedURLException e) {
            throw new IllegalArgumentException("invalid mapping manifest URL: " + manifestUrl, e);
        }
    }

    public String manifestUrl() {
        return manifestUrl.toExternalForm();
    }

    /**
     * Ensures {@code <cacheDir>\mappings\<vanillaVersion>.txt} exists.
     * Returns the existing or newly downloaded path.  The download is written
     * to a temporary sibling first, validated, then atomically renamed.
     */
    public Path download(String vanillaVersion, Path cacheDir) throws IOException {
        Path target = MappingLocator.mappingFile(cacheDir, vanillaVersion);
        if (target == null) {
            throw new IOException("invalid vanilla Minecraft version for mapping filename: " + vanillaVersion);
        }
        if (Files.isRegularFile(target)) {
            return target;
        }
        Path mappingDirectory = MappingLocator.mappingDirectory(cacheDir);
        Files.createDirectories(mappingDirectory);
        try {
            Map<String, Object> manifest = parseObject(
                    readText(manifestUrl, MAX_JSON_BYTES), "Mojang version manifest");
            URL versionUrl = findVersionUrl(manifest, vanillaVersion);
            Map<String, Object> version = parseObject(
                    readText(versionUrl, MAX_JSON_BYTES), "version JSON for " + vanillaVersion);
            MappingInfo info = mappingInfo(version, versionUrl, vanillaVersion);

            Path temporary = Files.createTempFile(
                    mappingDirectory, "." + vanillaVersion + "-", ".download");
            boolean installed = false;
            try {
                downloadToFile(info, temporary);
                try {
                    Files.move(temporary, target, StandardCopyOption.ATOMIC_MOVE,
                            StandardCopyOption.REPLACE_EXISTING);
                } catch (AtomicMoveNotSupportedException e) {
                    Files.move(temporary, target, StandardCopyOption.REPLACE_EXISTING);
                }
                installed = true;
            } finally {
                if (!installed) {
                    try {
                        Files.deleteIfExists(temporary);
                    } catch (IOException ignored) {
                        // Best effort cleanup; the partial file is not a .txt mapping.
                    }
                }
            }
            return target;
        } catch (IOException e) {
            throw e;
        } catch (RuntimeException e) {
            throw new IOException("could not download client mappings for vanilla Minecraft "
                    + vanillaVersion, e);
        }
    }

    private static URL findVersionUrl(Map<String, Object> manifest, String vanillaVersion) throws IOException {
        Object versions = manifest.get("versions");
        if (!(versions instanceof List)) {
            throw new IOException("Mojang version manifest has no versions array");
        }
        for (Object entry : (List<?>) versions) {
            if (!(entry instanceof Map)) {
                continue;
            }
            Map<?, ?> entryMap = (Map<?, ?>) entry;
            Object id = entryMap.get("id");
            if (!(id instanceof String) || !vanillaVersion.equals(id)) {
                continue;
            }
            String url = stringValue(entryMap, "url",
                    "manifest entry URL for " + vanillaVersion);
            try {
                URL resolved = new URL(url);
                requireHttp(resolved);
                return resolved;
            } catch (MalformedURLException e) {
                throw new IOException("invalid version JSON URL in manifest for " + vanillaVersion, e);
            }
        }
        throw new IOException("vanilla Minecraft version " + vanillaVersion
                + " is not present in Mojang's version manifest");
    }

    private static MappingInfo mappingInfo(Map<String, Object> version, URL versionUrl,
                                           String expectedVersion) throws IOException {
        Object versionId = version.get("id");
        if (!(versionId instanceof String) || !expectedVersion.equals(versionId)) {
            throw new IOException("version JSON id " + versionId
                    + " does not match requested vanilla Minecraft version " + expectedVersion);
        }
        Object downloadsValue = version.get("downloads");
        if (!(downloadsValue instanceof Map)) {
            throw new IOException("version JSON has no downloads section");
        }
        Map<?, ?> downloads = (Map<?, ?>) downloadsValue;
        Object mappingsValue = downloads.get("client_mappings");
        if (!(mappingsValue instanceof Map)) {
            throw new IOException("Mojang publishes no client_mappings for this version");
        }
        Map<?, ?> mappings = (Map<?, ?>) mappingsValue;
        String url = stringValue(mappings, "url", "client_mappings.url");
        String sha1 = stringValue(mappings, "sha1", "client_mappings.sha1").toLowerCase(Locale.ROOT);
        if (!sha1.matches("[0-9a-f]{40}")) {
            throw new IOException("client_mappings.sha1 is not a 40-character SHA-1 digest");
        }
        Object sizeValue = mappings.get("size");
        if (!(sizeValue instanceof Number)) {
            throw new IOException("client_mappings.size is missing or not a number");
        }
        long size = ((Number) sizeValue).longValue();
        if (size <= 0 || size > MAX_MAPPING_BYTES) {
            throw new IOException("client_mappings.size is outside the accepted range: " + size);
        }
        try {
            URL resolved = new URL(versionUrl, url);
            requireHttp(resolved);
            return new MappingInfo(resolved, sha1, size);
        } catch (MalformedURLException e) {
            throw new IOException("invalid client_mappings.url in version JSON", e);
        }
    }

    private static String stringValue(Map<?, ?> object, String key, String description) throws IOException {
        Object value = object.get(key);
        if (!(value instanceof String) || ((String) value).trim().isEmpty()) {
            throw new IOException(description + " is missing");
        }
        return ((String) value).trim();
    }

    private static void downloadToFile(MappingInfo info, Path temporary) throws IOException {
        ProgressReporter progress = new ProgressReporter(info.size);
        progress.start();
        try {
            HttpURLConnection connection = open(info.url);
            MessageDigest sha1 = sha1();
            long total = 0;
            try (InputStream input = connection.getInputStream();
                 OutputStream output = Files.newOutputStream(temporary)) {
                byte[] buffer = new byte[16 * 1024];
                int count;
                while ((count = input.read(buffer)) != -1) {
                    total += count;
                    if (total > info.size) {
                        throw new IOException("client_mappings download is larger than declared size " + info.size);
                    }
                    output.write(buffer, 0, count);
                    sha1.update(buffer, 0, count);
                    progress.update(total);
                }
                output.flush();
            } finally {
                connection.disconnect();
            }
            if (total != info.size) {
                throw new IOException("client_mappings size mismatch: expected " + info.size
                        + " bytes, received " + total);
            }
            progress.complete();
            String actualSha1 = hex(sha1.digest());
            if (!info.sha1.equals(actualSha1)) {
                throw new IOException("client_mappings SHA-1 mismatch: expected " + info.sha1
                        + ", received " + actualSha1);
            }
        } finally {
            progress.stop();
        }
    }

    private static String formatProgress(long downloaded, long total) {
        double percent = total <= 0 ? 100.0 : (downloaded * 100.0) / total;
        if (total > 0 && downloaded < total) {
            percent = Math.min(percent, 99.9);
        }
        return String.format(Locale.ROOT,
                "Downloading mapping: %.1f%% (%,d / %,d bytes)", percent, downloaded, total);
    }

    /**
     * Reports at a fixed cadence even while a socket read is blocked.  The
     * reporter is stopped and joined before the download method returns or
     * throws, including on integrity failures.
     */
    private static final class ProgressReporter {
        private final long total;
        private final AtomicLong downloaded = new AtomicLong();
        private final Object lock = new Object();
        private volatile boolean running;
        private Thread thread;
        private long lastReported = -1;

        private ProgressReporter(long total) {
            this.total = total;
        }

        private void start() {
            lastReported = 0;
            AgentLog.info(formatProgress(0, total));
            running = true;
            thread = new Thread(new Runnable() {
                @Override
                public void run() {
                    while (running) {
                        try {
                            Thread.sleep(PROGRESS_INTERVAL_NANOS / 1_000_000L);
                        } catch (InterruptedException e) {
                            return;
                        }
                        if (!running) {
                            return;
                        }
                        synchronized (lock) {
                            if (!running) {
                                return;
                            }
                            long bytes = downloaded.get();
                            AgentLog.info(formatProgress(bytes, total));
                            lastReported = bytes;
                        }
                    }
                }
            }, "skin-agent-mapping-progress");
            thread.setDaemon(true);
            thread.start();
        }

        private void update(long bytes) {
            downloaded.set(bytes);
        }

        private void complete() {
            stop();
            synchronized (lock) {
                if (lastReported != total) {
                    AgentLog.info(formatProgress(total, total));
                    lastReported = total;
                }
            }
        }

        private void stop() {
            Thread toJoin;
            synchronized (lock) {
                running = false;
                toJoin = thread;
                thread = null;
            }
            if (toJoin != null) {
                toJoin.interrupt();
                try {
                    toJoin.join(2000L);
                } catch (InterruptedException e) {
                    Thread.currentThread().interrupt();
                }
            }
        }
    }

    private static Map<String, Object> parseObject(String text, String description) throws IOException {
        try {
            return MiniJson.parseObject(text);
        } catch (RuntimeException e) {
            throw new IOException("invalid " + description + " JSON", e);
        }
    }

    private static String readText(URL url, int maxBytes) throws IOException {
        HttpURLConnection connection = open(url);
        try (InputStream input = connection.getInputStream()) {
            ByteArrayOutputStream output = new ByteArrayOutputStream(4096);
            byte[] buffer = new byte[8192];
            int count;
            while ((count = input.read(buffer)) != -1) {
                if (output.size() + count > maxBytes) {
                    throw new IOException("response from " + url + " exceeds " + maxBytes + " bytes");
                }
                output.write(buffer, 0, count);
            }
            return new String(output.toByteArray(), StandardCharsets.UTF_8);
        } finally {
            connection.disconnect();
        }
    }

    private static HttpURLConnection open(URL url) throws IOException {
        requireHttp(url);
        HttpURLConnection connection = (HttpURLConnection) url.openConnection();
        connection.setInstanceFollowRedirects(true);
        connection.setConnectTimeout(CONNECT_TIMEOUT_MS);
        connection.setReadTimeout(READ_TIMEOUT_MS);
        connection.setUseCaches(false);
        connection.setRequestProperty("User-Agent", USER_AGENT);
        connection.setRequestProperty("Accept", "application/json, text/plain, */*");
        int status = connection.getResponseCode();
        if (status != HttpURLConnection.HTTP_OK) {
            connection.disconnect();
            throw new IOException("HTTP " + status + " while fetching " + url);
        }
        return connection;
    }

    private static void requireHttp(URL url) {
        String protocol = url.getProtocol().toLowerCase(Locale.ROOT);
        if (!"http".equals(protocol) && !"https".equals(protocol)) {
            throw new IllegalArgumentException("only http/https URLs are accepted: " + url);
        }
    }

    private static MessageDigest sha1() {
        try {
            return MessageDigest.getInstance("SHA-1");
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException("SHA-1 is required by Mojang's mapping metadata", e);
        }
    }

    private static String hex(byte[] bytes) {
        char[] chars = new char[bytes.length * 2];
        for (int i = 0; i < bytes.length; i++) {
            int value = bytes[i] & 0xff;
            chars[i * 2] = HEX[value >>> 4];
            chars[i * 2 + 1] = HEX[value & 0x0f];
        }
        return new String(chars);
    }

    private static final class MappingInfo {
        private final URL url;
        private final String sha1;
        private final long size;

        private MappingInfo(URL url, String sha1, long size) {
            this.url = url;
            this.sha1 = sha1;
            this.size = size;
        }
    }
}
