package com.jerrycraft.skinagent.sync;

import java.net.InetAddress;
import java.util.ArrayList;
import java.util.List;
import java.util.concurrent.ConcurrentHashMap;

/** Peers that have been confirmed through our own UDP presence layer. */
public final class PeerRegistry {
    public static final class Peer {
        private final String id;
        private final InetAddress address;
        private final int tcpPort;
        private final int digestPort;
        private final long lastSeenMillis;

        Peer(String id, InetAddress address, int tcpPort, int digestPort, long lastSeenMillis) {
            this.id = id;
            this.address = address;
            this.tcpPort = tcpPort;
            this.digestPort = digestPort;
            this.lastSeenMillis = lastSeenMillis;
        }

        public String id() {
            return id;
        }

        public InetAddress address() {
            return address;
        }

        public int tcpPort() {
            return tcpPort;
        }

        /** Ephemeral UDP port on which this peer receives its unicast digests. */
        public int digestPort() {
            return digestPort;
        }

        public long lastSeenMillis() {
            return lastSeenMillis;
        }
    }

    private final ConcurrentHashMap<String, Peer> peers = new ConcurrentHashMap<String, Peer>();

    public void see(String id, InetAddress address, int tcpPort, int digestPort, long now) {
        peers.put(id, new Peer(id, address, tcpPort, digestPort, now));
    }

    public Peer get(String id) {
        return id == null ? null : peers.get(id);
    }

    public List<Peer> snapshot() {
        return new ArrayList<Peer>(peers.values());
    }

    public void prune(long now, long maxAgeMillis) {
        for (Peer peer : peers.values()) {
            if (now - peer.lastSeenMillis > maxAgeMillis) {
                peers.remove(peer.id, peer);
            }
        }
    }

    public int size() {
        return peers.size();
    }
}
