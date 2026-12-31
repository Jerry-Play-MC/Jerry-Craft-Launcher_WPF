package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.http.LocalSkinHttpServer;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.sun.net.httpserver.HttpServer;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.List;
import java.util.Map;
import java.util.concurrent.atomic.AtomicInteger;

import static com.jerrycraft.skinagent.tests.TestSupport.check;
import static com.jerrycraft.skinagent.tests.TestSupport.equal;
import static com.jerrycraft.skinagent.tests.TestSupport.expectThrows;

final class CatalogHttpTests {
    private CatalogHttpTests() {
    }

    static void catalogImportPersistenceAndRemoteValidation() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-catalog-test");
        try {
            SkinCatalog catalog = new SkinCatalog(dir);
            final AtomicInteger updates = new AtomicInteger();
            catalog.addListener((kind, username, hash) -> updates.incrementAndGet());
            byte[] skin = TestSupport.slimSkin(0xaabbcc);
            String hash = catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            equal(HashUtil.sha256Hex(skin), hash, "hash is sha-256 of content");
            check(catalog.hasBlob(AssetKind.SKIN, hash), "blob exists");
            check(Files.isRegularFile(dir.resolve("skins").resolve(hash + ".png")), "content addressed path");
            equal(hash, catalog.snapshot(AssetKind.SKIN).get("Steve"), "mapping stored");
            equal(1, updates.get(), "listener fired once");
            uniqueImportDoesNotFire(catalog, updates);

            byte[] cape = TestSupport.classicSkin(0x00ff00);
            String capeHash = catalog.importAsset(AssetKind.CAPE, "Steve", cape);
            equal(capeHash, catalog.snapshot(AssetKind.CAPE).get("Steve"), "cape mapped");
            equal(capeHash, catalog.digest(AssetKind.CAPE).get("Steve"), "cape digest");
            equal(hash, catalog.digest(AssetKind.SKIN).get("Steve"), "skin digest");
            equal(1, catalog.digest(AssetKind.SKIN).size(), "one skin entry in digest");
            equal(1, catalog.digest(AssetKind.CAPE).size(), "one cape entry in digest");

            SkinCatalog reloaded = new SkinCatalog(dir);
            equal(hash, reloaded.snapshot(AssetKind.SKIN).get("Steve"), "skin persisted across reload");
            equal(capeHash, reloaded.snapshot(AssetKind.CAPE).get("Steve"), "cape persisted");

            byte[] other = TestSupport.classicSkin(0x123456);
            String otherHash = HashUtil.sha256Hex(other);
            expectThrows(IOException.class,
                    () -> reloaded.applyRemote(AssetKind.SKIN, "Alex", otherHash, skin),
                    "tampered hash rejected");
            check(!reloaded.hasBlob(AssetKind.SKIN, otherHash), "rejected remote did not write blob");
            equal(null, reloaded.hashFor(AssetKind.SKIN, "Alex"), "rejected remote did not bind username");

            reloaded.applyRemote(AssetKind.SKIN, "Alex", otherHash, other);
            equal(otherHash, reloaded.hashFor(AssetKind.SKIN, "Alex"), "valid remote applied");
            check(reloaded.hasBlob(AssetKind.SKIN, otherHash), "valid remote blob stored");
        } finally {
            TestSupport.deleteRecursively(dir);
        }
    }

    private static void uniqueImportDoesNotFire(SkinCatalog catalog, AtomicInteger updates) throws Exception {
        byte[] same = TestSupport.slimSkin(0xaabbcc);
        catalog.importAsset(AssetKind.SKIN, "Steve", same);
        equal(1, updates.get(), "same mapping/content does not notify again");
    }

    static void httpServesHashedAssetsOnLoopbackOnly() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-http-test");
        LocalSkinHttpServer server = null;
        try {
            SkinCatalog catalog = new SkinCatalog(dir);
            byte[] skin = TestSupport.classicSkin(0xabcdef);
            String hash = catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            byte[] cape = TestSupport.classicSkin(0x654321);
            String capeHash = catalog.importAsset(AssetKind.CAPE, "Steve", cape);
            server = LocalSkinHttpServer.start(catalog, 0);
            check(server.port() > 0, "random port assigned");
            check(server.baseUrl().startsWith("http://127.0.0.1:"), "bound to loopback");
            fileServed(server.assetUrl(AssetKind.SKIN, hash), skin);
            fileServed(server.assetUrl(AssetKind.CAPE, capeHash), cape);
            fileServed(server.baseUrl() + "/skins/" + hash + ".png", skin); // alias
            Response missing = request(server.baseUrl() + "/skin/" + HashUtil.sha256Hex("missing".getBytes(StandardCharsets.UTF_8)) + ".png");
            equal(404, missing.status, "unknown hash is 404");
            Response traversal = request(server.baseUrl() + "/skin/..%2F..%2Fcatalog.properties");
            equal(404, traversal.status, "path traversal is 404");
            Response health = request(server.baseUrl() + "/health");
            equal(200, health.status, "health endpoint");
            check(server.isOwnAssetUrl(server.assetUrl(AssetKind.SKIN, hash)), "own URL recognised");
            check(!server.isOwnAssetUrl("https://textures.minecraft.net/texture/x"), "external URL not own");
            check(!server.isOwnAssetUrl(server.baseUrl() + "/skin/notahash.png"), "non-hash path not own");
        } finally {
            if (server != null) {
                server.stop();
            }
            TestSupport.deleteRecursively(dir);
        }
    }

    static void sharedCatalogSeesAnotherInstancesLaterWrites() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-shared-catalog-test");
        try {
            // Both processes start from the same cache directory.  A loads the
            // catalog first; B then binds its own username.  A must see B's
            // later write without restarting or waiting for network sync.
            SkinCatalog a = new SkinCatalog(dir);
            SkinCatalog b = new SkinCatalog(dir);
            byte[] aSkin = TestSupport.classicSkin(0x101010);
            byte[] bSkin = TestSupport.classicSkin(0x202020);
            String aHash = a.importAsset(AssetKind.SKIN, "Jerry", aSkin);
            String bHash = b.importAsset(AssetKind.SKIN, "TestBot_12345", bSkin);
            equal(bHash, a.hashFor(AssetKind.SKIN, "TestBot_12345"),
                    "first instance sees username written later by the second instance");
            equal(aHash, b.hashFor(AssetKind.SKIN, "Jerry"),
                    "second instance sees first instance's username");
            check(a.digest(AssetKind.SKIN).containsKey("TestBot_12345"), "digest refreshes from disk");
            check(a.digest(AssetKind.SKIN).containsKey("Jerry"), "first mapping is preserved");
            check(b.digest(AssetKind.SKIN).containsKey("TestBot_12345"), "second mapping persisted");
            SkinCatalog c = new SkinCatalog(dir);
            equal(bHash, c.hashFor(AssetKind.SKIN, "TestBot_12345"), "reload sees merged catalog");
            equal(aHash, c.hashFor(AssetKind.SKIN, "Jerry"), "reload sees both usernames");
        } finally {
            TestSupport.deleteRecursively(dir);
        }
    }

    private static void fileServed(String url, byte[] expected) throws IOException {
        Response response = request(url);
        equal(200, response.status, "HTTP status for " + url);
        check(response.contentType.startsWith("image/png"), "PNG content type");
        check(java.util.Arrays.equals(expected, response.body), "served bytes match PNG");
        check(response.cacheControl.contains("immutable"), "immutable cache header");
    }

    private static final class Response {
        private int status;
        private String contentType;
        private String cacheControl;
        private byte[] body;
    }

    private static Response request(String url) throws IOException {
        HttpURLConnection connection = (HttpURLConnection) new URL(url).openConnection();
        connection.setConnectTimeout(2000);
        connection.setReadTimeout(2000);
        connection.setRequestMethod("GET");
        Response response = new Response();
        response.status = connection.getResponseCode();
        response.contentType = connection.getContentType() == null ? "" : connection.getContentType();
        response.cacheControl = connection.getHeaderField("Cache-Control") == null ? "" : connection.getHeaderField("Cache-Control");
        InputStream stream = response.status >= 400 ? connection.getErrorStream() : connection.getInputStream();
        response.body = readAll(stream);
        connection.disconnect();
        return response;
    }

    private static byte[] readAll(InputStream stream) throws IOException {
        if (stream == null) {
            return new byte[0];
        }
        try (InputStream input = stream) {
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] buffer = new byte[4096];
            int count;
            while ((count = input.read(buffer)) >= 0) {
                out.write(buffer, 0, count);
            }
            return out.toByteArray();
        }
    }
}
