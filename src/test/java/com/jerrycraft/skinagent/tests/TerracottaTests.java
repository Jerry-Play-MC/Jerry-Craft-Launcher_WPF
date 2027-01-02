package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.sync.AssetFetcher;
import com.jerrycraft.skinagent.sync.AssetTcpServer;
import com.jerrycraft.skinagent.sync.AssetUdpClient;
import com.jerrycraft.skinagent.sync.AssetUdpServer;
import com.jerrycraft.skinagent.sync.EasyTierControl;
import com.jerrycraft.skinagent.sync.EasyTierControl.ForwardRule;
import com.jerrycraft.skinagent.sync.EasyTierControl.Protocol;
import com.jerrycraft.skinagent.sync.EasyTierControl.VirtualPeer;
import com.jerrycraft.skinagent.sync.TerracottaSyncService;

import javax.imageio.ImageIO;
import java.awt.image.BufferedImage;
import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.net.InetAddress;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Arrays;
import java.util.List;
import java.util.Map;
import java.util.Random;

import static com.jerrycraft.skinagent.tests.TestSupport.check;
import static com.jerrycraft.skinagent.tests.TestSupport.equal;

final class TerracottaTests {
    private TerracottaTests() {
    }

    static void digestOverTcpReturnsCatalogHashes() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-terracotta-digest-");
        AssetTcpServer server = null;
        try {
            SkinCatalog catalog = new SkinCatalog(dir);
            String skinHash = catalog.importAsset(AssetKind.SKIN, "HostPlayer",
                    TestSupport.classicSkin(0x112233));
            String capeHash = catalog.importAsset(AssetKind.CAPE, "GuestPlayer",
                    TestSupport.slimSkin(0x445566));
            server = new AssetTcpServer(catalog, 0);
            server.start();

            Map<String, Object> digest = AssetFetcher.fetchDigest(
                    InetAddress.getByName("127.0.0.1"), server.port(), 2000);
            equal("jerrycraft-skin-agent", digest.get("agent"), "digest agent marker");
            equal(1, ((Number) digest.get("v")).intValue(), "digest protocol version");
            equal("digest", digest.get("type"), "digest message type");
            equal(skinHash, map(digest.get("skins")).get("HostPlayer"), "skin digest hash");
            equal(capeHash, map(digest.get("capes")).get("GuestPlayer"), "cape digest hash");
            check(!map(digest.get("skins")).containsKey("GuestPlayer"),
                    "cape-only username is not exposed as a skin");
        } finally {
            if (server != null) {
                server.close();
            }
            TestSupport.deleteRecursively(dir);
        }
    }

    static void digestAndLargeAssetOverUdp() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-terracotta-udp-");
        AssetUdpServer server = null;
        try {
            SkinCatalog catalog = new SkinCatalog(dir);
            byte[] largeSkin = randomSkinPng(64, 64, 0x5EED1234L);
            check(largeSkin.length > 12 * 1024,
                    "test skin should span more than one UDP window: " + largeSkin.length);
            String skinHash = catalog.importAsset(AssetKind.SKIN, "HostPlayer", largeSkin);
            byte[] cape = TestSupport.slimSkin(0x445566);
            String capeHash = catalog.importAsset(AssetKind.CAPE, "GuestPlayer", cape);
            server = new AssetUdpServer(catalog, 0);
            server.start();

            Map<String, Object> digest = AssetUdpClient.fetchDigest(
                    InetAddress.getByName("127.0.0.1"), server.port(), 2000);
            equal("jerrycraft-skin-agent", digest.get("agent"), "UDP digest agent marker");
            equal(1, ((Number) digest.get("v")).intValue(), "UDP digest protocol version");
            equal("digest", digest.get("type"), "UDP digest message type");
            equal(skinHash, map(digest.get("skins")).get("HostPlayer"), "UDP skin digest hash");
            equal(capeHash, map(digest.get("capes")).get("GuestPlayer"), "UDP cape digest hash");
            check(!map(digest.get("skins")).containsKey("GuestPlayer"),
                    "cape-only username is not exposed as a UDP skin");

            byte[] fetchedSkin = AssetUdpClient.fetch(
                    InetAddress.getByName("127.0.0.1"), server.port(),
                    AssetKind.SKIN, skinHash, 4000);
            check(Arrays.equals(largeSkin, fetchedSkin),
                    "fragmented UDP skin bytes must survive reassembly");
            byte[] fetchedCape = AssetUdpClient.fetch(
                    InetAddress.getByName("127.0.0.1"), server.port(),
                    AssetKind.CAPE, capeHash, 4000);
            check(Arrays.equals(cape, fetchedCape), "UDP cape bytes must survive reassembly");

            try {
                AssetUdpClient.fetch(InetAddress.getByName("127.0.0.1"), server.port(),
                        AssetKind.SKIN,
                        "0000000000000000000000000000000000000000000000000000000000000000",
                        1000);
                throw new AssertionError("missing UDP asset should fail");
            } catch (IOException expected) {
                check(expected.getMessage().contains("ERR not-found"),
                        "missing UDP asset should return ERR not-found: " + expected);
            }
        } finally {
            if (server != null) {
                server.close();
            }
            TestSupport.deleteRecursively(dir);
        }
    }

    static void parsesEasyTierPeerWhitelistAndForwardJson() throws Exception {
        List<VirtualPeer> peers = EasyTierControl.parsePeers(
                "[{\"ipv4\":\"10.144.243.1\",\"hostname\":\"host-local\",\"cost\":\"Local\"},"
                        + "{\"ipv4\":\"10.144.243.2\",\"hostname\":\"guest-pc\",\"cost\":\"p2p\"},"
                        + "{\"ipv4\":\"\",\"hostname\":\"public-relay\",\"cost\":\"p2p\"},"
                        + "{\"ipv4\":\"192.168.10.5\",\"hostname\":\"other-network\",\"cost\":\"Local\"}]");
        equal(1, peers.size(), "only remote virtual IPv4 peers are usable");
        equal("10.144.243.2", peers.get(0).ipv4(), "remote virtual IPv4");
        equal("guest-pc", peers.get(0).hostname(), "remote hostname");

        List<String> whitelist = EasyTierControl.parseTcpWhitelist(
                "{\"tcp_ports\":[\"13448\",\"36140\",\"50000-50010\"],\"udp_ports\":[\"36140\"]}");
        equal(3, whitelist.size(), "existing whitelist entries are preserved");
        check(EasyTierControl.whitelistContains(whitelist, 13448), "single whitelist port");
        check(EasyTierControl.whitelistContains(whitelist, 50005), "whitelist range");
        check(!EasyTierControl.whitelistContains(whitelist, 47832), "new relay port is not yet present");
        check(EasyTierControl.whitelistContains(Arrays.asList("47832,50000-50010"), 47832),
                "comma-separated whitelist entries");
        List<String> udpWhitelist = EasyTierControl.parseUdpWhitelist(
                "{\"tcp_ports\":[\"13448\",\"36140\"],\"udp_ports\":[\"36140\"]}");
        check(EasyTierControl.whitelistContains(udpWhitelist, 36140),
                "Terracotta default UDP whitelist port");
        check(!EasyTierControl.whitelistContains(udpWhitelist, 47832),
                "UDP relay port must be present in the startup whitelist");

        List<ForwardRule> rules = EasyTierControl.parseForwardRules(
                "{\"cfgs\":[{\"bind_addr\":{\"port\":47992,\"ip\":{\"Ipv4\":{\"addr\":2130706433}}},"
                        + "\"dst_addr\":{\"port\":47832,\"ip\":{\"Ipv4\":{\"addr\":177271554}}},"
                        + "\"socket_type\":0},"
                        + "{\"bind_addr\":{\"port\":47902,\"ip\":{\"Ipv4\":{\"addr\":2130706433}}},"
                        + "\"dst_addr\":{\"port\":36140,\"ip\":{\"Ipv4\":{\"addr\":177271554}}},"
                        + "\"socket_type\":1}]}");
        equal(2, rules.size(), "TCP and UDP forwards parsed");
        equal(Protocol.TCP, rules.get(0).protocol(), "socket_type 0 is TCP");
        equal(47992, rules.get(0).localPort(), "bind port");
        equal("10.144.243.2", rules.get(0).remoteIp(), "unsigned big-endian IPv4 destination");
        equal(47832, rules.get(0).remotePort(), "destination port");
        equal(Protocol.UDP, rules.get(1).protocol(), "socket_type 1 is UDP");
        equal(47902, rules.get(1).localPort(), "UDP bind port");
        equal(36140, rules.get(1).remotePort(), "UDP destination port");
        check(!rules.get(0).equals(rules.get(1)), "protocol is part of forward identity");
        check(EasyTierControl.isValidIPv4("192.168.10.101"), "valid IPv4");
        check(!EasyTierControl.isValidIPv4("10.144.243.999"), "invalid IPv4 rejected");
    }

    static void uploadsFragmentedAssetThroughExistingUdpPath() throws Exception {
        Path hostDir = Files.createTempDirectory("skin-agent-terracotta-upload-host-");
        Path guestDir = Files.createTempDirectory("skin-agent-terracotta-upload-guest-");
        AssetUdpServer server = null;
        try {
            SkinCatalog hostCatalog = new SkinCatalog(hostDir);
            SkinCatalog guestCatalog = new SkinCatalog(guestDir);
            byte[] guestSkin = randomSkinPng(64, 64, 0x1234ABCDL);
            check(guestSkin.length > 12 * 1024,
                    "guest skin should span multiple upload windows: " + guestSkin.length);
            String guestHash = guestCatalog.importAsset(
                    AssetKind.SKIN, "GuestPlayer", guestSkin);
            byte[] guestCape = TestSupport.classicSkin(0x778899);
            String capeHash = guestCatalog.importAsset(
                    AssetKind.CAPE, "GuestPlayer", guestCape);
            server = new AssetUdpServer(hostCatalog, 0);
            server.start();

            AssetUdpClient.upload(InetAddress.getByName("127.0.0.1"), server.port(),
                    AssetKind.SKIN, "GuestPlayer", guestHash, guestSkin, 4000);
            AssetUdpClient.upload(InetAddress.getByName("127.0.0.1"), server.port(),
                    AssetKind.CAPE, "GuestPlayer", capeHash, guestCape, 4000);

            Map<String, Object> digest = AssetUdpClient.fetchDigest(
                    InetAddress.getByName("127.0.0.1"), server.port(), 2000);
            equal(guestHash, map(digest.get("skins")).get("GuestPlayer"),
                    "host catalog receives guest skin hash");
            equal(capeHash, map(digest.get("capes")).get("GuestPlayer"),
                    "host catalog receives guest cape hash");
            byte[] stored = AssetUdpClient.fetch(InetAddress.getByName("127.0.0.1"),
                    server.port(), AssetKind.SKIN, guestHash, 4000);
            check(Arrays.equals(guestSkin, stored),
                    "host stores the complete reassembled guest skin");

            try {
                AssetUdpClient.upload(InetAddress.getByName("127.0.0.1"), server.port(),
                        AssetKind.SKIN, "GuestPlayer",
                        "0000000000000000000000000000000000000000000000000000000000000000",
                        guestSkin, 1000);
                throw new AssertionError("upload with mismatched hash must fail");
            } catch (IOException expected) {
                check(expected.getMessage().contains("mismatched hash"),
                        "client refuses an upload whose declared hash is wrong: " + expected);
            }
        } finally {
            if (server != null) {
                server.close();
            }
            TestSupport.deleteRecursively(hostDir);
            TestSupport.deleteRecursively(guestDir);
        }
    }

    static void selectsOnlyWhitelistedHostPorts() {
        equal(Arrays.asList(Integer.valueOf(36140)),
                TerracottaSyncService.selectServerPorts(Arrays.asList("36140"), 0),
                "host binds the UDP Minecraft port admitted by Terracotta");
        equal(Arrays.asList(Integer.valueOf(36140)),
                TerracottaSyncService.selectServerPorts(
                        Arrays.asList("13448", "36140"), 0),
                "scaffolding TCP port is not preferred as the skin relay");
        equal(0, TerracottaSyncService.selectServerPorts(
                        Arrays.asList("0"), 0).size(),
                "guest whitelist zero yields no server port");
        equal(0, TerracottaSyncService.selectServerPorts(
                        Arrays.asList("0", "47833"), 0).size(),
                "guest whitelist zero remains a guest even with another port listed");
        equal(Arrays.asList(Integer.valueOf(36140)),
                TerracottaSyncService.selectServerPorts(
                        Arrays.asList("36140"), 36140),
                "explicit relay port works only when admitted");
        equal(0, TerracottaSyncService.selectServerPorts(
                        Arrays.asList("0"), 36140).size(),
                "explicit relay port is ignored when not admitted");
        equal(Arrays.asList(Integer.valueOf(50000), Integer.valueOf(50001),
                        Integer.valueOf(50002)),
                TerracottaSyncService.selectServerPorts(
                        Arrays.asList("50000-50002"), 0),
                "whitelist ranges remain usable");
    }

    private static byte[] randomSkinPng(int width, int height, long seed) throws IOException {
        BufferedImage image = new BufferedImage(width, height, BufferedImage.TYPE_INT_ARGB);
        Random random = new Random(seed);
        for (int y = 0; y < height; y++) {
            for (int x = 0; x < width; x++) {
                image.setRGB(x, y, 0xff000000 | random.nextInt(0x01000000));
            }
        }
        ByteArrayOutputStream out = new ByteArrayOutputStream();
        if (!ImageIO.write(image, "png", out)) {
            throw new IOException("no PNG ImageIO writer available");
        }
        return out.toByteArray();
    }

    @SuppressWarnings("unchecked")
    private static Map<String, String> map(Object raw) {
        return (Map<String, String>) raw;
    }
}
