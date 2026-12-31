package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.agent.AgentConfig;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.sync.AssetFetcher;
import com.jerrycraft.skinagent.sync.AssetTcpServer;
import com.jerrycraft.skinagent.sync.SyncService;
import com.jerrycraft.skinagent.util.MiniJson;

import java.io.BufferedReader;
import java.io.IOException;
import java.io.InputStream;
import java.io.InputStreamReader;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.InetAddress;
import java.net.InetSocketAddress;
import java.net.MulticastSocket;
import java.net.ServerSocket;
import java.net.Socket;
import java.net.SocketTimeoutException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import java.util.Map;
import java.util.concurrent.atomic.AtomicReference;

import static com.jerrycraft.skinagent.tests.TestSupport.check;
import static com.jerrycraft.skinagent.tests.TestSupport.equal;
import static com.jerrycraft.skinagent.tests.TestSupport.expectThrows;

final class SyncTests {
    private SyncTests() {
    }

    static void tcpServerAndFetcherVerifyContentHash() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-tcp-test");
        AssetTcpServer server = null;
        try {
            SkinCatalog catalog = new SkinCatalog(dir);
            byte[] skin = TestSupport.classicSkin(0x123123);
            byte[] cape = TestSupport.slimSkin(0x321321);
            String hash = catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            String capeHash = catalog.importAsset(AssetKind.CAPE, "Alex", cape);
            server = new AssetTcpServer(catalog, 0);
            server.start();
            int port = server.port();
            check(port > 0, "ephemeral TCP port assigned");
            InetAddress loopback = InetAddress.getByName("127.0.0.1");

            byte[] fetched = AssetFetcher.fetch(loopback, port, AssetKind.SKIN, hash, 2000);
            check(Arrays.equals(skin, fetched), "fetched skin equals stored PNG");
            byte[] fetchedCape = AssetFetcher.fetch(loopback, port, AssetKind.CAPE, capeHash, 2000);
            check(Arrays.equals(cape, fetchedCape), "fetched cape equals stored PNG");
            expectThrows(IOException.class,
                    () -> AssetFetcher.fetch(loopback, port, AssetKind.SKIN, HashUtil.sha256Hex("missing".getBytes(StandardCharsets.UTF_8)), 2000),
                    "missing asset is refused");

            // A bad request line is rejected without touching files.
            try (Socket raw = new Socket("127.0.0.1", port)) {
                raw.setSoTimeout(2000);
                raw.getOutputStream().write("GET skin ../catalog.properties\n".getBytes(StandardCharsets.US_ASCII));
                raw.getOutputStream().flush();
                String reply = new BufferedReader(new InputStreamReader(raw.getInputStream(), StandardCharsets.US_ASCII)).readLine();
                check(reply != null && reply.startsWith("ERR "), "invalid asset request rejected: " + reply);
            }

            // Server sends bytes that do not match the requested sha256: client must reject.
            ServerSocket malicious = new ServerSocket(0, 1, InetAddress.getByName("127.0.0.1"));
            Thread sender = new Thread(() -> {
                try (Socket socket = malicious.accept()) {
                    new BufferedReader(new InputStreamReader(socket.getInputStream(), StandardCharsets.US_ASCII)).readLine();
                    socket.getOutputStream().write("OK 3\nbad".getBytes(StandardCharsets.US_ASCII));
                    socket.getOutputStream().flush();
                } catch (IOException ignored) {
                    // Test thread only.
                }
            }, "skin-agent-test-tampered-server");
            sender.setDaemon(true);
            sender.start();
            String requested = HashUtil.sha256Hex("some-other-bytes".getBytes(StandardCharsets.UTF_8));
            expectThrows(IOException.class,
                    () -> AssetFetcher.fetch(loopback, malicious.getLocalPort(), AssetKind.SKIN, requested, 2000),
                    "client rejects peer content whose hash does not match the digest");
            sender.join(2000);
            malicious.close();
        } finally {
            if (server != null) {
                server.close();
            }
            TestSupport.deleteRecursively(dir);
        }
    }

    static void multicastPresenceDigestAndPullEndToEnd() throws Exception {
        Path dirA = Files.createTempDirectory("skin-agent-sync-a-");
        Path dirB = Files.createTempDirectory("skin-agent-sync-b-");
        SyncService serviceA = null;
        SyncService serviceB = null;
        MulticastSocket observer = null;
        try {
            int discoveryPort = freeUdpPort();
            String group = "239.255.77.79";
            SkinCatalog catalogA = new SkinCatalog(dirA);
            SkinCatalog catalogB = new SkinCatalog(dirB);
            byte[] skin = TestSupport.classicSkin(0x0f0f0f);
            byte[] cape = TestSupport.slimSkin(0x777777);
            String skinHash = catalogA.importAsset(AssetKind.SKIN, "Steve", skin);
            String capeHash = catalogA.importAsset(AssetKind.CAPE, "Alex", cape);

            serviceA = new SyncService(config(dirA, group, discoveryPort), catalogA);
            serviceB = new SyncService(config(dirB, group, discoveryPort), catalogB);
            serviceA.start();
            serviceB.start();

            waitUntil("skin digest reached client over UDP/TCP", 8000L,
                    () -> skinHash.equals(catalogB.hashFor(AssetKind.SKIN, "Steve"))
                            && catalogB.hasBlob(AssetKind.SKIN, skinHash));
            waitUntil("cape digest reached client over UDP/TCP", 5000L,
                    () -> capeHash.equals(catalogB.hashFor(AssetKind.CAPE, "Alex"))
                            && catalogB.hasBlob(AssetKind.CAPE, capeHash));
            check(Arrays.equals(skin, catalogB.readBlob(AssetKind.SKIN, skinHash)), "client blob equals host PNG");
            check(Arrays.equals(cape, catalogB.readBlob(AssetKind.CAPE, capeHash)), "client cape equals host PNG");
            check(serviceA.peers().size() >= 1 && serviceB.peers().size() >= 1,
                    "both agents confirmed each other through own presence");

            SkinCatalog reloadedB = new SkinCatalog(dirB);
            equal(skinHash, reloadedB.hashFor(AssetKind.SKIN, "Steve"), "pulled mapping persisted to catalog");

            // A passive socket that never announces presence is not a confirmed
            // peer: it must never receive any digest datagram (our only sync
            // payload), only presence beacons addressed to the multicast group.
            observer = new MulticastSocket(null);
            observer.setReuseAddress(true);
            observer.bind(new InetSocketAddress(discoveryPort));
            observer.joinGroup(InetAddress.getByName(group));
            observer.setSoTimeout(250);
            long deadline = System.nanoTime() + 900_000_000L;
            int presenceSeen = 0;
            int digestSeen = 0;
            byte[] buffer = new byte[65535];
            while (System.nanoTime() < deadline) {
                DatagramPacket packet = new DatagramPacket(buffer, buffer.length);
                try {
                    observer.receive(packet);
                } catch (SocketTimeoutException timeout) {
                    continue;
                }
                String text = new String(packet.getData(), packet.getOffset(), packet.getLength(), StandardCharsets.UTF_8);
                try {
                    Map<String, Object> message = MiniJson.parseObject(text);
                    Object type = message.get("type");
                    if ("presence".equals(type)) {
                        presenceSeen++;
                    } else if ("digest".equals(type)) {
                        digestSeen++;
                    }
                } catch (RuntimeException ignored) {
                    // Not ours.
                }
            }
            check(presenceSeen > 0, "passive listener sees the multicast presence beacons");
            equal(0, digestSeen, "non-participant listener never receives a digest");
        } finally {
            if (observer != null) {
                observer.close();
            }
            if (serviceB != null) {
                serviceB.close();
            }
            if (serviceA != null) {
                serviceA.close();
            }
            TestSupport.deleteRecursively(dirA);
            TestSupport.deleteRecursively(dirB);
        }
    }

    private static AgentConfig config(Path cacheDir, String group, int discoveryPort) {
        return AgentConfig.defaults()
                .cacheDir(cacheDir)
                .syncEnabled(true)
                .multicastGroup(group)
                .discoveryPort(discoveryPort)
                .presenceIntervalMs(150L)
                .digestIntervalMs(200L)
                .peerTimeoutMs(2000L)
                .httpPort(0)
                .tcpPort(0);
    }

    private static int freeUdpPort() throws IOException {
        try (DatagramSocket socket = new DatagramSocket(new InetSocketAddress(0))) {
            return socket.getLocalPort();
        }
    }

    private static void waitUntil(String what, long timeoutMs, Condition condition) throws Exception {
        long deadline = System.currentTimeMillis() + timeoutMs;
        Throwable last = null;
        while (System.currentTimeMillis() < deadline) {
            try {
                if (condition.ok()) {
                    return;
                }
            } catch (Throwable error) {
                last = error;
            }
            Thread.sleep(50L);
        }
        throw new AssertionError("timed out waiting for: " + what + (last == null ? "" : " (" + last + ")"));
    }

    private interface Condition {
        boolean ok() throws Exception;
    }
}
