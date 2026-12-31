package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.agent.AgentContext;
import com.jerrycraft.skinagent.agent.SkinAgent;
import com.jerrycraft.skinagent.agent.TemporaryCacheCleaner;
import com.jerrycraft.skinagent.hook.AuthlibHooks;
import com.jerrycraft.skinagent.mapping.MappingLocator;
import com.jerrycraft.skinagent.mapping.MappingResolver;
import com.jerrycraft.skinagent.mapping.MojangMappingDownloader;
import com.jerrycraft.skinagent.refresh.RefreshPlanner;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.util.AgentLog;
import com.sun.net.httpserver.HttpExchange;
import com.sun.net.httpserver.HttpServer;

import java.io.IOException;
import java.io.OutputStream;
import java.net.HttpURLConnection;
import java.net.InetSocketAddress;
import java.nio.charset.StandardCharsets;
import java.nio.file.DirectoryStream;
import java.nio.file.Files;
import java.nio.file.Path;
import java.security.MessageDigest;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.List;
import java.util.concurrent.atomic.AtomicInteger;

import static com.jerrycraft.skinagent.tests.TestSupport.check;
import static com.jerrycraft.skinagent.tests.TestSupport.equal;
import static com.jerrycraft.skinagent.tests.TestSupport.expectThrows;

final class MappingDownloadTests {
    private static final String VANILLA_VERSION = "1.21.11";
    private static final String INSTANCE_ID = "1.21.11-61.2.6";
    private static final byte[] MAPPING = (
            "net.minecraft.client.multiplayer.PlayerInfo -> cbb:\n"
                    + "    void tick() -> a\n"
                    + "net.minecraft.client.player.AbstractClientPlayer -> ccd:\n"
                    + "    void tick() -> b\n").getBytes(StandardCharsets.UTF_8);

    private MappingDownloadTests() {
    }

    static void downloadsMissingMappingIntoVersionedFile() throws Exception {
        Path gameRoot = Files.createTempDirectory("skin-agent-mapping-download-test-");
        FakeMojang mojang = new FakeMojang(VANILLA_VERSION, MAPPING, sha1(MAPPING));
        AgentContext context = null;
        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        String oldDownload = System.getProperty("skinagent.downloadMappings");
        String oldManifest = System.getProperty("skinagent.mappingManifestUrl");
        try {
            mojang.start();
            Path versionDir = gameRoot.resolve("versions").resolve(INSTANCE_ID);
            Files.createDirectories(versionDir);
            Files.write(versionDir.resolve(INSTANCE_ID + ".json"),
                    Arrays.asList("{\"id\":\"" + INSTANCE_ID + "\",\"mainClass\":"
                            + "\"net.minecraftforge.bootstrap.ForgeBootstrap\"}"),
                    StandardCharsets.UTF_8);
            Path cacheDir = versionDir.resolve(".JCLSkinAgent");
            Path decoy = cacheDir.resolve("mappings").resolve("client.txt");
            Files.createDirectories(decoy.getParent());
            Files.write(decoy, Arrays.asList(
                    "net.minecraft.client.multiplayer.PlayerInfo -> old:"), StandardCharsets.UTF_8);

            System.setProperty("sun.java.command", "net.minecraft.client.main.Main --username Steve --version "
                    + INSTANCE_ID + " --gameDir \"" + gameRoot + "\"");
            System.clearProperty("skinagent.cacheDir");
            System.setProperty("skinagent.sync", "false");
            System.clearProperty("skinagent.version");
            System.setProperty("skinagent.downloadMappings", "true");
            System.setProperty("skinagent.mappingManifestUrl", mojang.manifestUrl());

            context = SkinAgent.bootstrap(cacheDir.toString(), null);
            Path expected = cacheDir.resolve("mappings").resolve(VANILLA_VERSION + ".txt");
            equal(VANILLA_VERSION, context.version().vanillaVersion(),
                    "Forge instance resolves to the vanilla version before downloading");
            check(Files.isRegularFile(expected), "missing mapping is downloaded using the vanilla-versioned name");
            check(Arrays.equals(MAPPING, Files.readAllBytes(expected)), "downloaded bytes match the official file");
            check(!Files.exists(cacheDir.resolve("mappings").resolve("1.21.10.txt")),
                    "no mapping is invented for another version");
            equal(1, mojang.manifestHits.get(), "manifest requested once");
            equal(1, mojang.versionHits.get(), "matching version JSON requested once");
            equal(1, mojang.mappingHits.get(), "mapping body downloaded once");
            equal(0, mojang.wrongVersionHits.get(), "another manifest entry is not selected");
            equal(MappingResolver.Mode.PROGUARD, context.mappings().mode(),
                    "downloaded mapping is parsed at startup");
            equal(expected.toAbsolutePath().normalize(),
                    MappingLocator.find(context.catalog().root(), context.version().vanillaVersion()),
                    "downloaded file is returned by the version-scoped locator");
            RefreshPlanner.Plan plan = RefreshPlanner.plan(context.mappings());
            equal("cbb", plan.playerInfoClass(), "injection target inferred from auto-downloaded mapping");
            equal("ccd", plan.playerClass(), "player target inferred from auto-downloaded mapping");
            checkNoDownloadLeftovers(expected.getParent());

            int manifestHits = mojang.manifestHits.get();
            Path reused = new MojangMappingDownloader(mojang.manifestUrl()).download(VANILLA_VERSION, cacheDir);
            equal(expected.toAbsolutePath().normalize(), reused.toAbsolutePath().normalize(),
                    "existing versioned mapping is reused");
            equal(manifestHits, mojang.manifestHits.get(),
                    "existing mapping causes no additional manifest/download requests");
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            restoreSystemProperty("skinagent.downloadMappings", oldDownload);
            restoreSystemProperty("skinagent.mappingManifestUrl", oldManifest);
            mojang.close();
            TestSupport.deleteRecursively(gameRoot);
        }
    }

    static void downloadIntegrityFailuresLeaveNoMapping() throws Exception {
        Path work = Files.createTempDirectory("skin-agent-mapping-integrity-test-");
        FakeMojang mojang = new FakeMojang(VANILLA_VERSION, MAPPING, sha1(MAPPING));
        try {
            mojang.start();

            mojang.sha1 = "0000000000000000000000000000000000000000";
            Path badHashCache = work.resolve("bad-hash");
            expectThrows(IOException.class,
                    () -> new MojangMappingDownloader(mojang.manifestUrl()).download(VANILLA_VERSION, badHashCache),
                    "mismatched SHA-1 is rejected");
            Path badHashFile = badHashCache.resolve("mappings").resolve(VANILLA_VERSION + ".txt");
            check(!Files.exists(badHashFile), "hash failure never installs a final mapping file");
            checkNoDownloadLeftovers(badHashFile.getParent());

            mojang.sha1 = sha1(MAPPING);
            mojang.size = MAPPING.length - 1L;
            Path badSizeCache = work.resolve("bad-size");
            expectThrows(IOException.class,
                    () -> new MojangMappingDownloader(mojang.manifestUrl()).download(VANILLA_VERSION, badSizeCache),
                    "declared size mismatch is rejected");
            Path badSizeFile = badSizeCache.resolve("mappings").resolve(VANILLA_VERSION + ".txt");
            check(!Files.exists(badSizeFile), "size failure never installs a final mapping file");
            checkNoDownloadLeftovers(badSizeFile.getParent());

            mojang.size = MAPPING.length;
            mojang.versionJsonId = "1.21.10";
            Path wrongVersionCache = work.resolve("wrong-version");
            expectThrows(IOException.class,
                    () -> new MojangMappingDownloader(mojang.manifestUrl())
                            .download(VANILLA_VERSION, wrongVersionCache),
                    "metadata for another Minecraft version is rejected");
            Path wrongVersionFile = wrongVersionCache.resolve("mappings").resolve(VANILLA_VERSION + ".txt");
            check(!Files.exists(wrongVersionFile), "wrong-version metadata never installs a mapping");
            checkNoDownloadLeftovers(wrongVersionFile.getParent());
        } finally {
            mojang.close();
            TestSupport.deleteRecursively(work);
        }
    }

    static void temporaryCacheCleanupPreservesMappings() throws Exception {
        Path work = Files.createTempDirectory("skin-agent-cache-cleanup-test-");
        try {
            Path cacheDir = work.resolve("with-mappings").resolve(".JCLSkinAgent");
            Path mappingDir = cacheDir.resolve("mappings");
            Files.createDirectories(mappingDir);
            Path currentMapping = mappingDir.resolve("1.21.11.txt");
            Files.write(currentMapping, MAPPING);
            Files.write(mappingDir.resolve("1.21.10.txt"),
                    Arrays.asList("com.example.Old -> old:"), StandardCharsets.UTF_8);
            Files.write(mappingDir.resolve("client.txt"),
                    Arrays.asList("com.example.Unversioned -> old:"), StandardCharsets.UTF_8);

            Files.write(cacheDir.resolve("catalog.properties"),
                    Arrays.asList("skin.Steve=abc"), StandardCharsets.UTF_8);
            Files.write(cacheDir.resolve("leftover.tmp"),
                    Arrays.asList("temporary"), StandardCharsets.UTF_8);
            Path skins = cacheDir.resolve("skins");
            Files.createDirectories(skins);
            Files.write(skins.resolve("blob.png"), new byte[]{1, 2, 3});
            Path capes = cacheDir.resolve("capes");
            Files.createDirectories(capes);
            Files.write(capes.resolve("blob.png"), new byte[]{4, 5, 6});

            TemporaryCacheCleaner.deleteTransientFiles(cacheDir);
            check(Files.isRegularFile(currentMapping), "current version's mapping persists after cleanup");
            check(Arrays.equals(MAPPING, Files.readAllBytes(currentMapping)),
                    "persisted mapping contents are unchanged");
            check(Files.isRegularFile(mappingDir.resolve("1.21.10.txt")),
                    "other version mappings in the persistent directory are also preserved");
            check(Files.isRegularFile(mappingDir.resolve("client.txt")),
                    "persistent mappings directory is preserved as a whole");
            check(Files.isDirectory(cacheDir), "cache root remains to contain persistent mappings");
            check(!Files.exists(cacheDir.resolve("catalog.properties")), "catalog is deleted");
            check(!Files.exists(cacheDir.resolve("leftover.tmp")), "loose temporary file is deleted");
            check(!Files.exists(skins), "skin blob directory is deleted");
            check(!Files.exists(capes), "cape blob directory is deleted");
            equal(currentMapping.toAbsolutePath().normalize(),
                    MappingLocator.find(cacheDir, "1.21.11"),
                    "persisted mapping is still found by the version-scoped locator");

            Path disposable = work.resolve("without-mappings").resolve(".JCLSkinAgent");
            Files.createDirectories(disposable.resolve("skins"));
            Files.write(disposable.resolve("catalog.properties"), Arrays.asList("x=y"), StandardCharsets.UTF_8);
            Files.write(disposable.resolve("skins").resolve("blob.png"), new byte[]{7, 8, 9});
            TemporaryCacheCleaner.deleteTransientFiles(disposable);
            check(!Files.exists(disposable),
                    "a temporary cache with no mappings directory is still deleted completely");
        } finally {
            TestSupport.deleteRecursively(work);
        }
    }

    static void downloadProgressIsLoggedAboutOncePerSecond() throws Exception {
        Path work = Files.createTempDirectory("skin-agent-mapping-progress-test-");
        byte[] mapping = new byte[256 * 1024];
        Arrays.fill(mapping, (byte) 'a');
        FakeMojang mojang = new FakeMojang(VANILLA_VERSION, mapping, sha1(mapping));
        Path log = work.resolve("progress.log");
        try {
            mojang.start();
            // Two chunks with a 2.3 s gap between them: the timer must still
            // emit progress while the socket read is waiting for the second.
            mojang.mappingChunkSize = 128 * 1024;
            mojang.mappingChunkDelayMs = 2300L;
            AgentLog.setLogFile(log);
            long started = System.nanoTime();
            Path downloaded = new MojangMappingDownloader(mojang.manifestUrl())
                    .download(VANILLA_VERSION, work.resolve("cache"));
            long elapsedMs = (System.nanoTime() - started) / 1_000_000L;
            AgentLog.setLogFile(null);

            List<String> progress = new ArrayList<String>();
            for (String line : Files.readAllLines(log, StandardCharsets.UTF_8)) {
                if (line.contains("Downloading mapping:")) {
                    progress.add(line);
                }
            }
            check(elapsedMs >= 1800L, "slow fixture should keep the transfer open for multiple progress ticks");
            check(progress.size() >= 4,
                    "progress logs start, heartbeat during a stalled read, and completion");
            int maxExpected = (int) (elapsedMs / 1000L) + 3;
            check(progress.size() <= maxExpected,
                    "progress must be throttled instead of emitted for every read (got "
                            + progress.size() + " lines in " + elapsedMs + " ms)");
            check(progress.get(0).contains("Downloading mapping: 0.0% (0 / 262,144 bytes)"),
                    "initial progress line reports 0% and byte counters");
            check(progress.get(progress.size() - 1)
                            .contains("Downloading mapping: 100.0% (262,144 / 262,144 bytes)"),
                    "final progress line reports 100% and the complete byte count");
            check(Arrays.equals(mapping, Files.readAllBytes(downloaded)),
                    "progress logging does not alter the downloaded mapping");
        } finally {
            AgentLog.setLogFile(null);
            mojang.close();
            TestSupport.deleteRecursively(work);
        }
    }

    private static void checkNoDownloadLeftovers(Path mappingDirectory) throws IOException {
        if (!Files.isDirectory(mappingDirectory)) {
            return;
        }
        try (DirectoryStream<Path> files = Files.newDirectoryStream(mappingDirectory)) {
            for (Path file : files) {
                check(!file.getFileName().toString().endsWith(".download"),
                        "partial download temporary file must be removed: " + file);
            }
        }
    }

    private static String sha1(byte[] data) throws Exception {
        MessageDigest digest = MessageDigest.getInstance("SHA-1");
        return HashUtil.hex(digest.digest(data));
    }

    private static void restoreSystemProperty(String key, String value) {
        if (value == null) {
            System.clearProperty(key);
        } else {
            System.setProperty(key, value);
        }
    }

    /** Minimal loopback stand-in for Mojang's manifest, version JSON and client_mappings. */
    private static final class FakeMojang implements AutoCloseable {
        private final String vanillaVersion;
        private final byte[] mapping;
        private final AtomicInteger manifestHits = new AtomicInteger();
        private final AtomicInteger versionHits = new AtomicInteger();
        private final AtomicInteger mappingHits = new AtomicInteger();
        private final AtomicInteger wrongVersionHits = new AtomicInteger();
        private volatile String sha1;
        private volatile String versionJsonId;
        private volatile long size;
        private volatile int mappingChunkSize;
        private volatile long mappingChunkDelayMs;
        private HttpServer server;
        private String baseUrl;

        private FakeMojang(String vanillaVersion, byte[] mapping, String sha1) {
            this.vanillaVersion = vanillaVersion;
            this.mapping = mapping;
            this.sha1 = sha1;
            this.versionJsonId = vanillaVersion;
            this.size = mapping.length;
        }

        private void start() throws IOException {
            server = HttpServer.create(new InetSocketAddress("127.0.0.1", 0), 0);
            baseUrl = "http://127.0.0.1:" + server.getAddress().getPort();
            server.createContext("/manifest.json", exchange -> {
                manifestHits.incrementAndGet();
                String json = "{\"versions\":["
                        + "{\"id\":\"1.21.10\",\"url\":\"" + baseUrl + "/wrong-version.json\"},"
                        + "{\"id\":\"" + vanillaVersion + "\",\"url\":\"" + baseUrl + "/version.json\"}"
                        + "]}";
                respond(exchange, json.getBytes(StandardCharsets.UTF_8), "application/json");
            });
            server.createContext("/version.json", exchange -> {
                versionHits.incrementAndGet();
                String json = "{\"id\":\"" + versionJsonId + "\",\"downloads\":{\"client_mappings\":{"
                        + "\"sha1\":\"" + sha1 + "\",\"size\":" + size + ","
                        + "\"url\":\"" + baseUrl + "/mapping.txt\"}}}";
                respond(exchange, json.getBytes(StandardCharsets.UTF_8), "application/json");
            });
            server.createContext("/mapping.txt", exchange -> {
                mappingHits.incrementAndGet();
                if (mappingChunkSize > 0) {
                    respondSlowly(exchange, mapping, mappingChunkSize, mappingChunkDelayMs);
                } else {
                    respond(exchange, mapping, "text/plain; charset=utf-8");
                }
            });
            server.createContext("/wrong-version.json", exchange -> {
                wrongVersionHits.incrementAndGet();
                respond(exchange, "{}".getBytes(StandardCharsets.UTF_8), "application/json");
            });
            server.start();
        }

        private String manifestUrl() {
            return baseUrl + "/manifest.json";
        }

        private static void respond(HttpExchange exchange, byte[] body, String contentType) throws IOException {
            exchange.getResponseHeaders().set("Content-Type", contentType);
            exchange.sendResponseHeaders(HttpURLConnection.HTTP_OK, body.length);
            try (OutputStream output = exchange.getResponseBody()) {
                output.write(body);
            }
        }

        private static void respondSlowly(HttpExchange exchange, byte[] body, int chunkSize,
                                          long delayMs) throws IOException {
            exchange.getResponseHeaders().set("Content-Type", "text/plain; charset=utf-8");
            exchange.sendResponseHeaders(HttpURLConnection.HTTP_OK, body.length);
            try (OutputStream output = exchange.getResponseBody()) {
                for (int offset = 0; offset < body.length; offset += chunkSize) {
                    int length = Math.min(chunkSize, body.length - offset);
                    output.write(body, offset, length);
                    output.flush();
                    if (offset + length < body.length && delayMs > 0) {
                        try {
                            Thread.sleep(delayMs);
                        } catch (InterruptedException e) {
                            Thread.currentThread().interrupt();
                            throw new IOException("interrupted while streaming test mapping", e);
                        }
                    }
                }
            }
        }

        @Override
        public void close() {
            if (server != null) {
                server.stop(0);
            }
        }
    }
}
