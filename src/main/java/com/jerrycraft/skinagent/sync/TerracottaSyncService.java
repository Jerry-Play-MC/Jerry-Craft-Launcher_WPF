package com.jerrycraft.skinagent.sync;

import com.jerrycraft.skinagent.agent.AgentConfig;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.sync.EasyTierControl.ForwardRule;
import com.jerrycraft.skinagent.sync.EasyTierControl.Protocol;
import com.jerrycraft.skinagent.sync.EasyTierControl.VirtualPeer;
import com.jerrycraft.skinagent.util.AgentLog;

import java.io.Closeable;
import java.io.IOException;
import java.net.InetAddress;
import java.util.ArrayList;
import java.util.Collections;
import java.util.HashMap;
import java.util.HashSet;
import java.util.List;
import java.util.Map;
import java.util.Set;
import java.util.concurrent.ConcurrentHashMap;
import java.util.concurrent.ExecutorService;
import java.util.concurrent.Executors;
import java.util.concurrent.RejectedExecutionException;
import java.util.concurrent.ScheduledExecutorService;
import java.util.concurrent.ThreadFactory;
import java.util.concurrent.TimeUnit;
import java.util.concurrent.atomic.AtomicBoolean;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Skin sharing for Terracotta rooms.
 *
 * <p>Terracotta runs EasyTier with {@code --no-tun} and only admits a few
 * ports.  The host admits the Minecraft UDP port (Minecraft itself uses TCP on
 * that number); guests only admit port 0 and may not receive arbitrary
 * connections.  This service therefore never edits the EasyTier whitelist or
 * adds forwards.  On the host it binds the already-admitted UDP port and
 * serves the catalog.  On a guest it uses the UDP forward Terracotta already
 * created for Minecraft to reach that host endpoint, pulls missing assets and
 * uploads its own player's assets.</p>
 *
 * <p>The protocol is content-addressed and bounded; host/guest trust is the
 * same as the existing LAN sync prototype (no authentication or encryption).</p>
 */
public final class TerracottaSyncService implements Closeable {
    private static final int SCAFFOLDING_PORT = 13448;
    private static final int ASSET_TIMEOUT_MS = 4000;
    private static final long LOG_REPEAT_MS = 30000L;

    private final SkinCatalog catalog;
    private final String localUsername;
    private final int explicitRelayPort;
    private final long topologyIntervalMs;
    private final long pollIntervalMs;
    private final int digestTimeoutMs;
    private final Object lifecycleLock = new Object();
    private final ScheduledExecutorService scheduler;
    private final ExecutorService workers;
    private final Map<String, RelayPeer> peers = new ConcurrentHashMap<String, RelayPeer>();
    private final Set<String> inFlight = Collections.newSetFromMap(
            new ConcurrentHashMap<String, Boolean>());
    private final Map<String, Long> limitedLogs = new ConcurrentHashMap<String, Long>();

    private volatile boolean running;
    private volatile EasyTierControl control;
    private volatile AssetUdpServer relayServer;
    private volatile boolean waitingForEasyTierLogged;
    private volatile boolean waitingForGuestEndpointLogged;
    private volatile boolean serverFailureLogged;

    public TerracottaSyncService(AgentConfig config, SkinCatalog catalog) {
        this(config, catalog, null);
    }

    public TerracottaSyncService(AgentConfig config, SkinCatalog catalog, String localUsername) {
        this(config, catalog, localUsername,
                intProperty("skinagent.terracottaPort", 0),
                longProperty("skinagent.terracottaTopologyIntervalMs", 5000L),
                longProperty("skinagent.terracottaPollIntervalMs", 2000L),
                intProperty("skinagent.terracottaDigestTimeoutMs", 2000));
    }

    TerracottaSyncService(AgentConfig config, SkinCatalog catalog, String localUsername,
                          int explicitRelayPort, long topologyIntervalMs,
                          long pollIntervalMs, int digestTimeoutMs) {
        if (config == null || catalog == null) {
            throw new IllegalArgumentException("config and catalog are required");
        }
        if (explicitRelayPort < 0 || explicitRelayPort > 65535) {
            throw new IllegalArgumentException("invalid Terracotta relay port");
        }
        this.catalog = catalog;
        this.localUsername = localUsername == null || localUsername.trim().isEmpty()
                ? null : localUsername.trim();
        this.explicitRelayPort = explicitRelayPort;
        this.topologyIntervalMs = Math.max(200L, topologyIntervalMs);
        this.pollIntervalMs = Math.max(100L, pollIntervalMs);
        this.digestTimeoutMs = Math.max(250, digestTimeoutMs);
        this.scheduler = Executors.newScheduledThreadPool(2,
                new NamedThreadFactory("skin-agent-terracotta-"));
        this.workers = Executors.newCachedThreadPool(
                new NamedThreadFactory("skin-agent-terracotta-pull-"));
    }

    public synchronized void start() {
        if (running) {
            return;
        }
        running = true;
        scheduler.scheduleWithFixedDelay(new Runnable() {
            @Override
            public void run() {
                topologyTick();
            }
        }, 0L, topologyIntervalMs, TimeUnit.MILLISECONDS);
        scheduler.scheduleWithFixedDelay(new Runnable() {
            @Override
            public void run() {
                pollTick();
            }
        }, Math.min(500L, pollIntervalMs), pollIntervalMs, TimeUnit.MILLISECONDS);
        AgentLog.debug("Terracotta sync service started (host port %s, guest uses existing forwards)",
                explicitRelayPort > 0 ? String.valueOf(explicitRelayPort) : "auto");
    }

    private void topologyTick() {
        synchronized (lifecycleLock) {
            if (!running) {
                return;
            }
            try {
                EasyTierControl current = control;
                if (current == null) {
                    current = EasyTierControl.discover();
                    if (current == null) {
                        if (!waitingForEasyTierLogged) {
                            waitingForEasyTierLogged = true;
                            AgentLog.debug("Terracotta/EasyTier not detected; skin sync is waiting");
                        }
                        return;
                    }
                    control = current;
                    waitingForEasyTierLogged = false;
                    AgentLog.info("Terracotta/EasyTier detected; preparing cross-machine skin sync");
                }

                List<String> udpWhitelist = current.udpWhitelist();
                AssetUdpServer server = relayServer;
                if (server != null) {
                    if (EasyTierControl.whitelistContains(udpWhitelist, server.port())) {
                        return;
                    }
                    relayServer = null;
                    server.close();
                    AgentLog.info("Terracotta host port changed; closed previous skin relay UDP %d",
                            server.port());
                }

                List<Integer> candidates = selectServerPorts(udpWhitelist, explicitRelayPort);
                if (explicitRelayPort > 0 && candidates.isEmpty()) {
                    logLimited("relay-port-not-whitelisted",
                            "Configured Terracotta skin relay UDP " + explicitRelayPort
                                    + " is not admitted by the local EasyTier whitelist");
                }
                if (!candidates.isEmpty()) {
                    for (Integer candidate : candidates) {
                        int port = candidate.intValue();
                        try {
                            AssetUdpServer bound = new AssetUdpServer(catalog, port);
                            bound.start();
                            relayServer = bound;
                            serverFailureLogged = false;
                            peers.clear();
                            waitingForGuestEndpointLogged = false;
                            AgentLog.info("Terracotta host skin relay listening on UDP %d "
                                    + "(already admitted by the Terracotta/EasyTier whitelist)", port);
                            return;
                        } catch (Throwable error) {
                            if (!serverFailureLogged) {
                                AgentLog.warn("Terracotta host skin relay could not bind UDP "
                                        + port + ": " + error);
                            }
                        }
                    }
                    serverFailureLogged = true;
                    return;
                }

                // Guest side: Terracotta has already created the UDP forward
                // for Minecraft.  Reuse that forward; never add or remove one.
                Map<String, String> peerNames = new HashMap<String, String>();
                for (VirtualPeer virtualPeer : current.peers()) {
                    peerNames.put(virtualPeer.ipv4(), virtualPeer.hostname());
                }
                List<ForwardRule> rules = current.forwardRules();
                Set<String> present = new HashSet<String>();
                for (ForwardRule rule : rules) {
                    if (rule.protocol() != Protocol.UDP || rule.localPort() < 1
                            || rule.localPort() > 65535 || rule.remotePort() < 1
                            || rule.remotePort() > 65535
                            || !EasyTierControl.isValidIPv4(rule.remoteIp())
                            || rule.remoteIp().startsWith("127.")
                            || rule.remoteIp().startsWith("0.")) {
                        continue;
                    }
                    if (!peerNames.containsKey(rule.remoteIp())) {
                        continue;
                    }
                    String key = rule.remoteIp() + ":" + rule.localPort() + ":"
                            + rule.remotePort();
                    if (!present.add(key)) {
                        continue;
                    }
                    RelayPeer peer = peers.get(key);
                    if (peer == null) {
                        peer = new RelayPeer(rule, peerNames.get(rule.remoteIp()));
                        peers.put(key, peer);
                        AgentLog.info("Terracotta guest skin path: using existing UDP forward %s (%s)",
                                rule, peer.describeHost());
                    } else {
                        peer.hostname = peerNames.get(rule.remoteIp());
                    }
                }
                List<String> departed = new ArrayList<String>();
                for (Map.Entry<String, RelayPeer> entry : peers.entrySet()) {
                    if (!present.contains(entry.getKey())) {
                        departed.add(entry.getKey());
                    }
                }
                for (String key : departed) {
                    peers.remove(key);
                }
                if (peers.isEmpty() && !waitingForGuestEndpointLogged) {
                    waitingForGuestEndpointLogged = true;
                    AgentLog.debug("Waiting for Terracotta to create the guest UDP forward");
                } else if (!peers.isEmpty()) {
                    waitingForGuestEndpointLogged = false;
                }
            } catch (Throwable error) {
                logLimited("topology", "Terracotta topology update failed: " + error);
            }
        }
    }

    /**
     * Selects only ports already admitted by the running EasyTier core.  An
     * explicit debug override is honoured only when the whitelist contains it.
     */
    public static List<Integer> selectServerPorts(List<String> udpWhitelist, int explicitPort) {
        List<Integer> ports = new ArrayList<Integer>();
        // A whitelist of "0" is Terracotta's guest setting (deny all inbound).
        // It is never a host port, even if an experimental core also lists
        // another admitted port.
        if (EasyTierControl.whitelistContains(udpWhitelist, 0)) {
            return ports;
        }
        if (explicitPort > 0) {
            if (EasyTierControl.whitelistContains(udpWhitelist, explicitPort)) {
                ports.add(Integer.valueOf(explicitPort));
            }
            return ports;
        }
        Set<Integer> seen = new HashSet<Integer>();
        for (String entry : udpWhitelist) {
            for (String part : entry.split("[,\\s]+")) {
                String token = part.trim();
                if (token.isEmpty()) {
                    continue;
                }
                int start;
                int end;
                try {
                    int dash = token.indexOf('-');
                    if (dash < 0) {
                        start = end = Integer.parseInt(token);
                    } else {
                        start = Integer.parseInt(token.substring(0, dash).trim());
                        end = Integer.parseInt(token.substring(dash + 1).trim());
                    }
                } catch (NumberFormatException ignored) {
                    continue;
                }
                start = Math.max(1, start);
                end = Math.min(65535, end);
                if (start > end || end - start > 256) {
                    continue;
                }
                for (int port = start; port <= end && seen.size() < 32; port++) {
                    if (port != 0 && seen.add(Integer.valueOf(port))) {
                        ports.add(Integer.valueOf(port));
                    }
                }
            }
        }
        // Terracotta's scaffolding port is TCP-only in practice; if a core
        // reports both, prefer the Minecraft port over the scaffolding one.
        if (ports.size() > 1) {
            ports.remove(Integer.valueOf(SCAFFOLDING_PORT));
        }
        return ports;
    }

    private void pollTick() {
        if (!running) {
            return;
        }
        for (final RelayPeer peer : peers.values()) {
            if (!peer.polling.compareAndSet(false, true)) {
                continue;
            }
            try {
                workers.execute(new Runnable() {
                    @Override
                    public void run() {
                        try {
                            poll(peer);
                        } finally {
                            peer.polling.set(false);
                        }
                    }
                });
            } catch (RejectedExecutionException e) {
                peer.polling.set(false);
            }
        }
    }

    private void poll(RelayPeer peer) {
        Map<String, Object> digest;
        try {
            digest = AssetUdpClient.fetchDigest(InetAddress.getByName("127.0.0.1"),
                    peer.rule.localPort(), digestTimeoutMs);
            if (!peer.reachable) {
                peer.reachable = true;
                if (peer.failures > 0) {
                    AgentLog.info("Terracotta guest-to-host skin path is reachable again: %s (%s)",
                            peer.rule.remoteIp(), peer.describeHost());
                } else {
                    AgentLog.info("Terracotta guest-to-host skin path reachable: %s (%s) via UDP "
                                    + "127.0.0.1:%d", peer.rule.remoteIp(), peer.describeHost(),
                            peer.rule.localPort());
                }
            }
            peer.failures = 0;
        } catch (Throwable error) {
            peer.reachable = false;
            peer.failures++;
            if (peer.failures == 1) {
                AgentLog.warn("Terracotta host skin relay did not respond through existing UDP "
                        + "forward 127.0.0.1:" + peer.rule.localPort() + " -> "
                        + peer.rule.remoteIp() + ":" + peer.rule.remotePort()
                        + " (" + peer.describeHost() + "): " + error);
            }
            return;
        }
        schedulePulls(peer, AssetKind.SKIN, digest.get("skins"));
        schedulePulls(peer, AssetKind.CAPE, digest.get("capes"));
        scheduleOwnUploads(peer, AssetKind.SKIN, digest.get("skins"));
        scheduleOwnUploads(peer, AssetKind.CAPE, digest.get("capes"));
    }

    private void schedulePulls(RelayPeer peer, AssetKind kind, Object rawDigest) {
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
            // This machine is authoritative for its own player's skin/cape;
            // pushing it to the host replaces any older copy there.
            if (localUsername != null && localUsername.equals(username)) {
                continue;
            }
            if (hash.equals(catalog.hashFor(kind, username)) && catalog.hasBlob(kind, hash)) {
                continue;
            }
            schedulePull(peer, kind, username, hash);
        }
    }

    private void schedulePull(final RelayPeer peer, final AssetKind kind,
                              final String username, final String hash) {
        final String key = "pull|" + peer.rule.localPort() + "|"
                + kind.wireName() + "|" + username + "|" + hash;
        if (!inFlight.add(key)) {
            return;
        }
        try {
            workers.execute(new Runnable() {
                @Override
                public void run() {
                    try {
                        if (catalog.hasBlob(kind, hash)) {
                            catalog.applyRemote(kind, username, hash, catalog.readBlob(kind, hash));
                            return;
                        }
                        byte[] data = AssetUdpClient.fetch(InetAddress.getByName("127.0.0.1"),
                                peer.rule.localPort(), kind, hash, ASSET_TIMEOUT_MS);
                        catalog.applyRemote(kind, username, hash, data);
                        AgentLog.info("Terracotta pulled %s for %s from host %s (%d bytes)",
                                kind.wireName(), username, peer.rule.remoteIp(), data.length);
                    } catch (Throwable error) {
                        AgentLog.debug("Terracotta pull " + kind.wireName() + " " + username
                                + " from host " + peer.rule.remoteIp() + " failed: " + error);
                    } finally {
                        inFlight.remove(key);
                    }
                }
            });
        } catch (RejectedExecutionException e) {
            inFlight.remove(key);
        }
    }

    private void scheduleOwnUploads(RelayPeer peer, AssetKind kind, Object rawDigest) {
        if (localUsername == null || !(rawDigest instanceof Map)) {
            return;
        }
        String hostHash = ((Map<?, ?>) rawDigest).get(localUsername) instanceof String
                ? (String) ((Map<?, ?>) rawDigest).get(localUsername) : null;
        String localHash = catalog.hashFor(kind, localUsername);
        if (localHash == null || localHash.equals(hostHash)) {
            return;
        }
        byte[] data;
        try {
            data = catalog.readBlob(kind, localHash);
        } catch (IOException error) {
            AgentLog.debug("Could not read local " + kind.wireName() + " for upload: " + error);
            return;
        }
        if (data == null) {
            return;
        }
        scheduleUpload(peer, kind, localUsername, localHash, data);
    }

    private void scheduleUpload(final RelayPeer peer, final AssetKind kind,
                                final String username, final String hash, final byte[] data) {
        final String key = "upload|" + peer.rule.localPort() + "|" + kind.wireName()
                + "|" + username + "|" + hash;
        if (!inFlight.add(key)) {
            return;
        }
        try {
            workers.execute(new Runnable() {
                @Override
                public void run() {
                    try {
                        AssetUdpClient.upload(InetAddress.getByName("127.0.0.1"),
                                peer.rule.localPort(), kind, username, hash, data, ASSET_TIMEOUT_MS);
                        AgentLog.info("Terracotta uploaded %s for %s to host %s (%d bytes)",
                                kind.wireName(), username, peer.rule.remoteIp(), data.length);
                    } catch (Throwable error) {
                        AgentLog.debug("Terracotta upload " + kind.wireName() + " " + username
                                + " to host " + peer.rule.remoteIp() + " failed: " + error);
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
    public void close() {
        AssetUdpServer server;
        synchronized (lifecycleLock) {
            if (!running) {
                return;
            }
            running = false;
            scheduler.shutdownNow();
            workers.shutdownNow();
            server = relayServer;
            relayServer = null;
            peers.clear();
        }
        if (server != null) {
            server.close();
        }
    }

    private void logLimited(String key, String message) {
        long now = System.currentTimeMillis();
        Long previous = limitedLogs.get(key);
        if (previous != null && now - previous.longValue() < LOG_REPEAT_MS) {
            return;
        }
        limitedLogs.put(key, Long.valueOf(now));
        AgentLog.warn(message);
    }

    private static int intProperty(String key, int fallback) {
        try {
            String value = System.getProperty(key);
            return value == null ? fallback : Integer.parseInt(value.trim());
        } catch (RuntimeException ignored) {
            return fallback;
        }
    }

    private static long longProperty(String key, long fallback) {
        try {
            String value = System.getProperty(key);
            return value == null ? fallback : Long.parseLong(value.trim());
        } catch (RuntimeException ignored) {
            return fallback;
        }
    }

    private static final class RelayPeer {
        final ForwardRule rule;
        volatile String hostname;
        volatile boolean reachable;
        volatile int failures;
        final AtomicBoolean polling = new AtomicBoolean(false);

        RelayPeer(ForwardRule rule, String hostname) {
            this.rule = rule;
            this.hostname = hostname;
        }

        String describeHost() {
            return hostname == null || hostname.isEmpty() ? "unknown host" : hostname;
        }
    }

    private static final class NamedThreadFactory implements ThreadFactory {
        private final String prefix;
        private final AtomicInteger counter = new AtomicInteger();

        NamedThreadFactory(String prefix) {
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
