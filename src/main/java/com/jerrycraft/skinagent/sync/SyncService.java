package com.jerrycraft.skinagent.sync;

import com.jerrycraft.skinagent.agent.AgentConfig;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.util.AgentLog;
import com.jerrycraft.skinagent.util.MiniJson;

import java.io.Closeable;
import java.io.IOException;
import java.net.DatagramPacket;
import java.net.DatagramSocket;
import java.net.Inet4Address;
import java.net.InetAddress;
import java.net.InterfaceAddress;
import java.net.MulticastSocket;
import java.net.InetSocketAddress;
import java.net.NetworkInterface;
import java.net.SocketException;
import java.nio.charset.StandardCharsets;
import java.util.LinkedHashMap;
import java.util.Map;
import java.util.Enumeration;
import java.util.Set;
import java.util.UUID;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.Executors;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.ThreadFactory;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * LAN skin sharing over its own UDP presence/digest layer and TCP transfer.
 * This class never touches Minecraft networking (no custom payload, no
 * plugin channels, no packets to a Minecraft server).
 *
 * <p>Flow: multicast presence (instance id + TCP port) -> peers confirmed in
 * {@link PeerRegistry} -> unicast digest (username -> hash) only to confirmed
 * peers -> receiver checks local blobs -> missing hashes are pulled over TCP
 * and verified against the hash before the catalog is updated.</p>
 */
public final class SyncService implements Closeable {
    private static final String PROTOCOL = "jerrycraft-skin-agent";
    private static final int PROTOCOL_VERSION = 1;
    private static final int MAX_UDP_PACKET = 60 * 1024;
    private static final int ASSET_TIMEOUT_MS = 4000;

    private final AgentConfig config;
    private final SkinCatalog catalog;
    private final String instanceId = UUID.randomUUID().toString();
    private final PeerRegistry peers = new PeerRegistry();
    private final Set<String> inFlight = java.util.Collections.newSetFromMap(
            new ConcurrentHashMap<String, Boolean>());
    private final ScheduledExecutorService scheduler;
    private final ExecutorService workers;
    private final SkinCatalog.Listener catalogListener;

    private volatile boolean running;
    private volatile MulticastSocket discoverySocket;
    private volatile DatagramSocket digestSocket;
    private volatile InetAddress groupAddress;
    private AssetTcpServer assetServer;

    public SyncService(AgentConfig config, SkinCatalog catalog) {
        this.config = config;
        this.catalog = catalog;
        this.scheduler = Executors.newScheduledThreadPool(2, new NamedThreadFactory("skin-agent-sync-"));
        this.workers = Executors.newCachedThreadPool(new NamedThreadFactory("skin-agent-pull-"));
        this.catalogListener = new SkinCatalog.Listener() {
            @Override
            public void onAssetUpdated(AssetKind kind, String username, String hash) {
                if (running) {
                    try {
                        scheduler.execute(new Runnable() {
                            @Override
                            public void run() {
                                sendDigestToConfirmedPeers();
                            }
                        });
                    } catch (RejectedExecutionException ignored) {
                        // Shutting down.
                    }
                }
            }
        };
    }

    public String instanceId() {
        return instanceId;
    }

    public int tcpPort() {
        return assetServer == null ? -1 : assetServer.port();
    }

    public PeerRegistry peers() {
        return peers;
    }

    public synchronized void start() throws IOException {
        if (running) {
            return;
        }
        try {
            assetServer = new AssetTcpServer(catalog, config.tcpPort());
            assetServer.start();
            groupAddress = InetAddress.getByName(config.multicastGroup());
            if (!groupAddress.isMulticastAddress()) {
                throw new IOException("not a multicast group address: " + config.multicastGroup());
            }
            MulticastSocket discovery = new MulticastSocket(null);
            discovery.setReuseAddress(true);
            // Explicit IPv4 wildcard bind: some launchers pass
            // -Djava.net.preferIPv6Addresses=system, under which the default
            // joinGroup(InetAddress) picks an IPv6 interface and JDK 21 throws
            // "Network interface not configured for IPv4".  Choose an IPv4
            // multicast interface explicitly instead.
            discovery.bind(new InetSocketAddress(InetAddress.getByName("0.0.0.0"), config.discoveryPort()));
            discovery.setTimeToLive(1);
            discovery.setLoopbackMode(false); // false = loopback enabled (needed for same-host agents/tests)
            if (groupAddress instanceof Inet4Address) {
                NetworkInterface multicastInterface = chooseIPv4MulticastInterface();
                if (multicastInterface != null) {
                    discovery.setNetworkInterface(multicastInterface);
                    discovery.joinGroup(new InetSocketAddress(groupAddress, config.discoveryPort()), multicastInterface);
                    AgentLog.info("LAN sync multicast interface: %s (%s)", multicastInterface.getName(),
                            ipv4AddressOf(multicastInterface));
                } else {
                    AgentLog.warn("no IPv4 multicast-capable network interface found; LAN sync cannot join the group");
                    throw new IOException("no IPv4 multicast-capable network interface");
                }
            } else {
                discovery.joinGroup(groupAddress);
            }
            this.discoverySocket = discovery;
            // Digests are unicast to a confirmed peer's own ephemeral port.  A
            // dedicated socket avoids stealing unicast packets from other
            // agents sharing the multicast port on the same machine.
            this.digestSocket = new DatagramSocket(
                    new InetSocketAddress(InetAddress.getByName("0.0.0.0"), 0));
            this.running = true;
            catalog.addListener(catalogListener);

            Thread discoveryReceiver = new Thread(new Runnable() {
                @Override
                public void run() {
                    receiveLoop(discoverySocket, "discovery");
                }
            }, "skin-agent-discovery-rx");
            discoveryReceiver.setDaemon(true);
            discoveryReceiver.start();
            Thread digestReceiver = new Thread(new Runnable() {
                @Override
                public void run() {
                    receiveLoop(digestSocket, "digest");
                }
            }, "skin-agent-digest-rx");
            digestReceiver.setDaemon(true);
            digestReceiver.start();

            scheduler.scheduleWithFixedDelay(new Runnable() {
                @Override
                public void run() {
                    try {
                        sendPresence();
                    } catch (Throwable error) {
                        AgentLog.debug("presence broadcast failed: " + error);
                    }
                }
            }, 0L, Math.max(50L, config.presenceIntervalMs()), TimeUnit.MILLISECONDS);
            scheduler.scheduleWithFixedDelay(new Runnable() {
                @Override
                public void run() {
                    try {
                        digestTick();
                    } catch (Throwable error) {
                        AgentLog.debug("digest tick failed: " + error);
                    }
                }
            }, Math.max(20L, config.presenceIntervalMs() / 2L),
                    Math.max(50L, config.digestIntervalMs()), TimeUnit.MILLISECONDS);
            AgentLog.info("LAN sync started: udp %s:%d, tcp %d, instance %s",
                    config.multicastGroup(), config.discoveryPort(), assetServer.port(), instanceId);
        } catch (IOException e) {
            close();
            throw e;
        } catch (RuntimeException e) {
            close();
            throw e;
        }
    }

    // ----------------------------------------------------------- presence

    /**
     * Picks the IPv4 interface used for outbound traffic.  Explicit interface
     * selection makes multicast work when the JVM has
     * {@code -Djava.net.preferIPv6Addresses=system} (the old Jerry Craft
     * Launcher sets it), where the JDK 21 default join path fails for IPv4
     * multicast groups.  Falls back to the first up, multicast-capable
     * interface with an IPv4 address.
     */
    private static NetworkInterface chooseIPv4MulticastInterface() {
        try (DatagramSocket probe = new DatagramSocket()) {
            // UDP connect() only asks the OS for a route / source address; it
            // sends no packet to the documentation address.
            probe.connect(InetAddress.getByName("192.0.2.1"), 9);
            InetAddress local = probe.getLocalAddress();
            if (local instanceof Inet4Address) {
                NetworkInterface routed = NetworkInterface.getByInetAddress(local);
                if (isUsableIPv4Multicast(routed)) {
                    return routed;
                }
            }
        } catch (Throwable ignored) {
            // Fall through to interface enumeration.
        }
        try {
            Enumeration<NetworkInterface> interfaces = NetworkInterface.getNetworkInterfaces();
            NetworkInterface loopback = null;
            while (interfaces != null && interfaces.hasMoreElements()) {
                NetworkInterface candidate = interfaces.nextElement();
                if (!isUsableIPv4Multicast(candidate)) {
                    continue;
                }
                if (!candidate.isLoopback()) {
                    return candidate;
                }
                if (loopback == null) {
                    loopback = candidate;
                }
            }
            return loopback;
        } catch (Throwable ignored) {
            return null;
        }
    }

    private static boolean isUsableIPv4Multicast(NetworkInterface candidate) {
        if (candidate == null) {
            return false;
        }
        try {
            if (!candidate.isUp() || !candidate.supportsMulticast()) {
                return false;
            }
        } catch (SocketException error) {
            return false;
        }
        for (InterfaceAddress address : candidate.getInterfaceAddresses()) {
            if (address.getAddress() instanceof Inet4Address) {
                return true;
            }
        }
        return false;
    }

    private static String ipv4AddressOf(NetworkInterface networkInterface) {
        for (InterfaceAddress address : networkInterface.getInterfaceAddresses()) {
            if (address.getAddress() instanceof Inet4Address) {
                return address.getAddress().getHostAddress();
            }
        }
        return "no IPv4 address";
    }

    private void sendPresence() throws IOException {
        MulticastSocket current = discoverySocket;
        if (!running || current == null) {
            return;
        }
        Map<String, Object> message = new LinkedHashMap<String, Object>();
        message.put("agent", PROTOCOL);
        message.put("v", Integer.valueOf(PROTOCOL_VERSION));
        message.put("type", "presence");
        message.put("id", instanceId);
        message.put("tcp", Integer.valueOf(assetServer.port()));
        message.put("udp", Integer.valueOf(digestSocket.getLocalPort()));
        byte[] bytes = MiniJson.stringify(message).getBytes(StandardCharsets.UTF_8);
        current.send(new DatagramPacket(bytes, bytes.length, groupAddress, config.discoveryPort()));
    }

    private void digestTick() {
        long now = System.currentTimeMillis();
        peers.prune(now, Math.max(config.peerTimeoutMs(), config.presenceIntervalMs() * 3L));
        sendDigestToConfirmedPeers();
    }

    private void sendDigestToConfirmedPeers() {
        for (PeerRegistry.Peer peer : peers.snapshot()) {
            sendDigestTo(peer);
        }
    }

    private void sendDigestTo(PeerRegistry.Peer peer) {
        DatagramSocket current = digestSocket;
        if (!running || current == null || peer == null) {
            return;
        }
        try {
            Map<String, Object> message = new LinkedHashMap<String, Object>();
            message.put("agent", PROTOCOL);
            message.put("v", Integer.valueOf(PROTOCOL_VERSION));
            message.put("type", "digest");
            message.put("id", instanceId);
            message.put("skins", catalog.digest(AssetKind.SKIN));
            message.put("capes", catalog.digest(AssetKind.CAPE));
            byte[] bytes = MiniJson.stringify(message).getBytes(StandardCharsets.UTF_8);
            if (bytes.length > MAX_UDP_PACKET) {
                AgentLog.warn("skin digest is " + bytes.length + " bytes, too large for a prototype UDP packet; digest skipped");
                return;
            }
            // Unicast to an already-confirmed peer only: non-agent clients have
            // no presence and never enter PeerRegistry.
            current.send(new DatagramPacket(bytes, bytes.length, peer.address(), peer.digestPort()));
        } catch (IOException error) {
            AgentLog.debug("digest send to " + peer.id() + " failed: " + error);
        }
    }

    private void receiveLoop(DatagramSocket sourceSocket, String label) {
        byte[] buffer = new byte[65535];
        while (running) {
            DatagramPacket packet = new DatagramPacket(buffer, buffer.length);
            try {
                sourceSocket.receive(packet);
                byte[] data = new byte[packet.getLength()];
                System.arraycopy(packet.getData(), packet.getOffset(), data, 0, packet.getLength());
                handleDatagram(data, packet.getAddress());
            } catch (SocketException e) {
                if (running) {
                    AgentLog.debug(label + " socket stopped: " + e);
                }
                break;
            } catch (Throwable error) {
                if (running) {
                    AgentLog.debug("ignored " + label + " datagram: " + error);
                }
            }
        }
    }

    @SuppressWarnings("unchecked")
    private void handleDatagram(byte[] data, InetAddress source) {
        Map<String, Object> message;
        try {
            message = MiniJson.parseObject(new String(data, StandardCharsets.UTF_8));
        } catch (RuntimeException e) {
            return;
        }
        if (!PROTOCOL.equals(message.get("agent"))
                || !(message.get("v") instanceof Number)
                || ((Number) message.get("v")).intValue() != PROTOCOL_VERSION) {
            return;
        }
        String id = message.get("id") instanceof String ? (String) message.get("id") : null;
        if (id == null || id.isEmpty() || instanceId.equals(id)) {
            return;
        }
        Object type = message.get("type");
        if ("presence".equals(type)) {
            Object portValue = message.get("tcp");
            if (!(portValue instanceof Number)) {
                return;
            }
            int tcpPort = ((Number) portValue).intValue();
            Object udpValue = message.get("udp");
            if (tcpPort < 1 || tcpPort > 65535 || !(udpValue instanceof Number)) {
                return;
            }
            int digestPort = ((Number) udpValue).intValue();
            if (digestPort < 1 || digestPort > 65535) {
                return;
            }
            peers.see(id, source, tcpPort, digestPort, System.currentTimeMillis());
            AgentLog.debug("confirmed agent peer %s at %s:%d (udp %d)", id, source.getHostAddress(),
                    tcpPort, digestPort);
            scheduleDigestTo(id);
        } else if ("digest".equals(type)) {
            PeerRegistry.Peer peer = peers.get(id);
            if (peer == null) {
                // No presence from this instance was ever seen: ignore, even
                // if a datagram claims to be a digest.
                return;
            }
            schedulePulls(peer, AssetKind.SKIN, message.get("skins"));
            schedulePulls(peer, AssetKind.CAPE, message.get("capes"));
        }
    }

    private void scheduleDigestTo(final String peerId) {
        try {
            scheduler.execute(new Runnable() {
                @Override
                public void run() {
                    sendDigestTo(peers.get(peerId));
                }
            });
        } catch (RejectedExecutionException ignored) {
            // Shutting down.
        }
    }

    // ------------------------------------------------------------- pulling

    private void schedulePulls(PeerRegistry.Peer peer, AssetKind kind, Object rawDigest) {
        if (!(rawDigest instanceof Map)) {
            return;
        }
        for (Map.Entry<?, ?> entry : ((Map<?, ?>) rawDigest).entrySet()) {
            if (!(entry.getKey() instanceof String) || !(entry.getValue() instanceof String)) {
                continue;
            }
            String username = (String) entry.getKey();
            String hash = (String) entry.getValue();
            if (username.isEmpty() || username.length() > 64 || !HashUtil.isSha256Hex(hash)) {
                continue;
            }
            if (hash.equals(catalog.hashFor(kind, username)) && catalog.hasBlob(kind, hash)) {
                continue; // already have exactly this asset
            }
            schedulePull(peer, kind, username, hash);
        }
    }

    private void schedulePull(final PeerRegistry.Peer peer, final AssetKind kind,
                              final String username, final String hash) {
        final String key = kind.wireName() + "|" + username + "|" + hash;
        if (!inFlight.add(key)) {
            return;
        }
        try {
            workers.execute(new Runnable() {
                @Override
                public void run() {
                    try {
                        if (catalog.hasBlob(kind, hash)) {
                            // Same content under another username: no network
                            // transfer is needed, only a local re-binding.
                            catalog.applyRemote(kind, username, hash, catalog.readBlob(kind, hash));
                            return;
                        }
                        byte[] data = AssetFetcher.fetch(peer.address(), peer.tcpPort(), kind, hash, ASSET_TIMEOUT_MS);
                        catalog.applyRemote(kind, username, hash, data);
                        AgentLog.info("pulled %s for %s from %s (%d bytes)", kind.wireName(), username,
                                peer.address().getHostAddress(), data.length);
                    } catch (Throwable error) {
                        AgentLog.debug("pull %s %s from %s failed: %s", kind.wireName(), username,
                                peer.address().getHostAddress(), error);
                    } finally {
                        inFlight.remove(key);
                    }
                }
            });
        } catch (RejectedExecutionException e) {
            inFlight.remove(key);
        }
    }

    @Override
    public synchronized void close() {
        running = false;
        catalog.removeListener(catalogListener);
        MulticastSocket currentDiscovery = discoverySocket;
        discoverySocket = null;
        if (currentDiscovery != null) {
            try {
                currentDiscovery.leaveGroup(groupAddress);
            } catch (IOException ignored) {
                // Best effort.
            }
            currentDiscovery.close();
        }
        DatagramSocket currentDigest = digestSocket;
        digestSocket = null;
        if (currentDigest != null) {
            currentDigest.close();
        }
        if (assetServer != null) {
            assetServer.close();
            assetServer = null;
        }
        scheduler.shutdownNow();
        workers.shutdownNow();
    }

    private static final class NamedThreadFactory implements ThreadFactory {
        private final String prefix;
        private final AtomicInteger counter = new AtomicInteger();

        private NamedThreadFactory(String prefix) {
            this.prefix = prefix;
        }

        @Override
        public Thread newThread(Runnable runnable) {
            Thread thread = new Thread(runnable, prefix + counter.incrementAndGet());
            thread.setDaemon(true);
            return thread;
        }
    }
}
