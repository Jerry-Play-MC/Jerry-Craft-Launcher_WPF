package com.jerrycraft.skinagent.sync;

import com.jerrycraft.skinagent.util.MiniJson;

import java.io.ByteArrayOutputStream;
import java.io.File;
import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.Arrays;
import java.util.Collections;
import java.util.Comparator;
import java.util.List;
import java.util.Map;
import java.util.concurrent.TimeUnit;

/**
 * Small local-only bridge to the EasyTier core embedded in Terracotta.
 *
 * <p>Terracotta starts EasyTier with {@code --no-tun} and a narrow TCP/UDP
 * whitelist.  Its virtual IPs therefore have no OS route.  The skin agent
 * only reads the running core's peers, whitelist and existing port forwards
 * through its loopback RPC: it never adds or removes a forward and never
 * changes the whitelist.  It also never reads or logs the network secret or
 * full node configuration.</p>
 */
public final class EasyTierControl {
    public static final String DEFAULT_RPC_PORTAL = "127.0.0.1:4902";
    private static final int MAX_CLI_OUTPUT = 256 * 1024;

    public static final class VirtualPeer {
        private final String ipv4;
        private final String hostname;

        VirtualPeer(String ipv4, String hostname) {
            this.ipv4 = ipv4;
            this.hostname = hostname;
        }

        public String ipv4() {
            return ipv4;
        }

        public String hostname() {
            return hostname;
        }
    }

    public enum Protocol {
        TCP, UDP;

        public String wireName() {
            return this == UDP ? "udp" : "tcp";
        }
    }

    public static final class ForwardRule {
        private final Protocol protocol;
        private final int localPort;
        private final String remoteIp;
        private final int remotePort;

        /** Kept for callers written against the original TCP-only bridge. */
        public ForwardRule(int localPort, String remoteIp, int remotePort) {
            this(Protocol.TCP, localPort, remoteIp, remotePort);
        }

        public ForwardRule(Protocol protocol, int localPort, String remoteIp, int remotePort) {
            if (protocol == null) {
                throw new IllegalArgumentException("forward protocol is required");
            }
            this.protocol = protocol;
            this.localPort = localPort;
            this.remoteIp = remoteIp;
            this.remotePort = remotePort;
        }

        public Protocol protocol() {
            return protocol;
        }

        public int localPort() {
            return localPort;
        }

        public String remoteIp() {
            return remoteIp;
        }

        public int remotePort() {
            return remotePort;
        }

        @Override
        public boolean equals(Object other) {
            if (!(other instanceof ForwardRule)) {
                return false;
            }
            ForwardRule rule = (ForwardRule) other;
            return protocol == rule.protocol && localPort == rule.localPort
                    && remotePort == rule.remotePort
                    && remoteIp.equals(rule.remoteIp);
        }

        @Override
        public int hashCode() {
            int result = protocol.hashCode();
            result = 31 * result + localPort;
            result = 31 * result + remoteIp.hashCode();
            result = 31 * result + remotePort;
            return result;
        }

        @Override
        public String toString() {
            return protocol.wireName() + " 127.0.0.1:" + localPort + " -> "
                    + remoteIp + ":" + remotePort;
        }
    }

    private static final class CliResult {
        final int exitCode;
        final String output;

        CliResult(int exitCode, String output) {
            this.exitCode = exitCode;
            this.output = output;
        }
    }

    private final Path cli;
    private final String rpcPortal;
    private final long timeoutMs;

    public EasyTierControl(Path cli, String rpcPortal, long timeoutMs) {
        this.cli = cli.toAbsolutePath().normalize();
        this.rpcPortal = rpcPortal;
        this.timeoutMs = Math.max(250L, timeoutMs);
    }

    /**
     * Finds the EasyTier bundled by the running Terracotta process.  Debug
     * overrides: {@code skinagent.terracottaCli} and
     * {@code skinagent.terracottaRpc}.
     */
    public static EasyTierControl discover() {
        String overrideCli = System.getProperty("skinagent.terracottaCli");
        String overrideRpc = System.getProperty("skinagent.terracottaRpc");
        String rpc = overrideRpc == null || overrideRpc.trim().isEmpty()
                ? DEFAULT_RPC_PORTAL : overrideRpc.trim();
        long timeout = parseLongProperty("skinagent.terracottaCliTimeoutMs", 2500L);
        if (overrideCli != null && !overrideCli.trim().isEmpty()) {
            Path path = Paths.get(overrideCli.trim());
            if (!java.nio.file.Files.isRegularFile(path)) {
                return null;
            }
            EasyTierControl control = new EasyTierControl(path, rpc, timeout);
            return control.isReachable() ? control : null;
        }

        String temp = System.getProperty("java.io.tmpdir");
        if (temp == null || temp.isEmpty()) {
            return null;
        }
        File terracotta = new File(temp, "terracotta");
        File[] directories = terracotta.listFiles();
        if (directories == null) {
            return null;
        }
        Arrays.sort(directories, new Comparator<File>() {
            @Override
            public int compare(File left, File right) {
                int modified = Long.compare(right.lastModified(), left.lastModified());
                return modified != 0 ? modified : left.getName().compareTo(right.getName());
            }
        });
        int checked = 0;
        for (File directory : directories) {
            if (!directory.isDirectory() || checked++ >= 20) {
                continue;
            }
            File candidate = new File(new File(directory, "embedded-easytier"), "easytier-cli.exe");
            if (!candidate.isFile()) {
                continue;
            }
            EasyTierControl control = new EasyTierControl(candidate.toPath(), rpc, timeout);
            if (control.isReachable()) {
                return control;
            }
        }
        return null;
    }

    private static long parseLongProperty(String key, long fallback) {
        try {
            String value = System.getProperty(key);
            return value == null ? fallback : Long.parseLong(value.trim());
        } catch (RuntimeException ignored) {
            return fallback;
        }
    }

    /** Current UDP whitelist as reported by the running EasyTier core. */
    public synchronized List<String> udpWhitelist() throws IOException {
        return parseUdpWhitelist(requireSuccess(runCli("whitelist", "show")));
    }

    private boolean isReachable() {
        try {
            peers();
            return true;
        } catch (RuntimeException e) {
            return false;
        } catch (IOException e) {
            return false;
        }
    }

    /** Remote virtual peers only (the local node and public relays are omitted). */
    public synchronized List<VirtualPeer> peers() throws IOException {
        return parsePeers(requireSuccess(runCli("peer", "list")));
    }

    /** Existing TCP/UDP port forwards as reported by the running core. */
    public synchronized List<ForwardRule> forwardRules() throws IOException {
        return parseForwardRules(requireSuccess(runCli("port-forward", "list")));
    }

    private CliResult runCli(String... arguments) {
        List<String> command = new ArrayList<String>();
        command.add(cli.toString());
        command.add("-o");
        command.add("json");
        command.add("-p");
        command.add(rpcPortal);
        Collections.addAll(command, arguments);
        Process process = null;
        try {
            ProcessBuilder builder = new ProcessBuilder(command);
            builder.redirectErrorStream(true);
            process = builder.start();
            try {
                process.getOutputStream().close();
            } catch (IOException ignored) {
                // CLI takes no stdin.
            }
            final InputStream input = process.getInputStream();
            final ByteArrayOutputStream captured = new ByteArrayOutputStream(256);
            Thread reader = new Thread(new Runnable() {
                @Override
                public void run() {
                    byte[] buffer = new byte[2048];
                    int total = 0;
                    try {
                        while (total < MAX_CLI_OUTPUT) {
                            int read = input.read(buffer, 0, Math.min(buffer.length, MAX_CLI_OUTPUT - total));
                            if (read < 0) {
                                break;
                            }
                            synchronized (captured) {
                                captured.write(buffer, 0, read);
                            }
                            total += read;
                        }
                    } catch (IOException ignored) {
                        // Process exit closes the pipe.
                    }
                }
            }, "skin-agent-easytier-cli");
            reader.setDaemon(true);
            reader.start();

            boolean finished;
            try {
                finished = process.waitFor(timeoutMs, TimeUnit.MILLISECONDS);
            } catch (InterruptedException e) {
                process.destroyForcibly();
                Thread.currentThread().interrupt();
                return new CliResult(-1, "interrupted");
            }
            if (!finished) {
                process.destroyForcibly();
                try {
                    process.waitFor(300L, TimeUnit.MILLISECONDS);
                } catch (InterruptedException e) {
                    Thread.currentThread().interrupt();
                }
            }
            try {
                reader.join(300L);
            } catch (InterruptedException e) {
                Thread.currentThread().interrupt();
            }
            String output;
            synchronized (captured) {
                output = new String(captured.toByteArray(), StandardCharsets.UTF_8).trim();
            }
            return new CliResult(finished ? process.exitValue() : -1, output);
        } catch (IOException e) {
            return new CliResult(-1, e.toString());
        } finally {
            if (process != null && process.isAlive()) {
                process.destroyForcibly();
            }
        }
    }

    private static String requireSuccess(CliResult result) throws IOException {
        if (result.exitCode != 0) {
            String detail = result.output;
            if (detail.length() > 300) {
                detail = detail.substring(0, 300);
            }
            throw new IOException("EasyTier CLI failed (exit " + result.exitCode + "): " + detail);
        }
        return result.output;
    }

    public static List<VirtualPeer> parsePeers(String json) {
        Object root;
        try {
            root = MiniJson.parse(json);
        } catch (RuntimeException e) {
            throw new IllegalArgumentException("invalid EasyTier peer JSON", e);
        }
        if (!(root instanceof List)) {
            throw new IllegalArgumentException("EasyTier peer list is not an array");
        }
        List<VirtualPeer> peers = new ArrayList<VirtualPeer>();
        for (Object item : (List<?>) root) {
            if (!(item instanceof Map)) {
                continue;
            }
            Map<?, ?> entry = (Map<?, ?>) item;
            String ipv4 = stringValue(entry.get("ipv4")).trim();
            String cost = stringValue(entry.get("cost")).trim();
            if (ipv4.isEmpty() || "Local".equalsIgnoreCase(cost) || !isValidIPv4(ipv4)) {
                continue;
            }
            String hostname = stringValue(entry.get("hostname")).trim();
            peers.add(new VirtualPeer(ipv4, hostname));
        }
        return peers;
    }

    public static List<String> parseTcpWhitelist(String json) {
        return parseWhitelist(json, "tcp_ports");
    }

    public static List<String> parseUdpWhitelist(String json) {
        return parseWhitelist(json, "udp_ports");
    }

    private static List<String> parseWhitelist(String json, String field) {
        Map<String, Object> root;
        try {
            root = MiniJson.parseObject(json);
        } catch (RuntimeException e) {
            throw new IllegalArgumentException("invalid EasyTier whitelist JSON", e);
        }
        Object raw = root.get(field);
        if (!(raw instanceof List)) {
            return new ArrayList<String>();
        }
        List<String> ports = new ArrayList<String>();
        for (Object item : (List<?>) raw) {
            if (item instanceof String) {
                String token = ((String) item).trim();
                if (!token.isEmpty()) {
                    ports.add(token);
                }
            }
        }
        return ports;
    }

    /** Supports EasyTier's single ports, comma lists and {@code start-end} ranges. */
    public static boolean whitelistContains(List<String> entries, int port) {
        for (String entry : entries) {
            for (String part : entry.split("[,\\s]+")) {
                String token = part.trim();
                if (token.isEmpty()) {
                    continue;
                }
                try {
                    int dash = token.indexOf('-');
                    if (dash < 0) {
                        if (Integer.parseInt(token) == port) {
                            return true;
                        }
                    } else {
                        int start = Integer.parseInt(token.substring(0, dash).trim());
                        int end = Integer.parseInt(token.substring(dash + 1).trim());
                        if (start <= port && port <= end) {
                            return true;
                        }
                    }
                } catch (NumberFormatException ignored) {
                    // Ignore entries we cannot interpret.
                }
            }
        }
        return false;
    }

    public static List<ForwardRule> parseForwardRules(String json) {
        Map<String, Object> root;
        try {
            root = MiniJson.parseObject(json);
        } catch (RuntimeException e) {
            throw new IllegalArgumentException("invalid EasyTier port-forward JSON", e);
        }
        Object raw = root.get("cfgs");
        if (!(raw instanceof List)) {
            return new ArrayList<ForwardRule>();
        }
        List<ForwardRule> rules = new ArrayList<ForwardRule>();
        for (Object item : (List<?>) raw) {
            if (!(item instanceof Map)) {
                continue;
            }
            Map<?, ?> cfg = (Map<?, ?>) item;
            Integer localPort = portOf(cfg.get("bind_addr"));
            Integer remotePort = portOf(cfg.get("dst_addr"));
            String remoteIp = ipv4Of(cfg.get("dst_addr"));
            Protocol protocol = protocolOf(cfg.get("socket_type"));
            if (localPort != null && remotePort != null && remoteIp != null) {
                if (protocol != null) {
                    rules.add(new ForwardRule(protocol, localPort, remoteIp, remotePort));
                }
            }
        }
        return rules;
    }

    private static Protocol protocolOf(Object rawSocketType) {
        if (rawSocketType == null) {
            return Protocol.TCP;
        }
        if (rawSocketType instanceof Number) {
            int value = ((Number) rawSocketType).intValue();
            if (value == 0) {
                return Protocol.TCP;
            }
            if (value == 1) {
                return Protocol.UDP;
            }
        }
        return null;
    }

    private static Integer portOf(Object rawAddress) {
        if (!(rawAddress instanceof Map)) {
            return null;
        }
        Object rawPort = ((Map<?, ?>) rawAddress).get("port");
        return rawPort instanceof Number ? Integer.valueOf(((Number) rawPort).intValue()) : null;
    }

    private static String ipv4Of(Object rawAddress) {
        if (!(rawAddress instanceof Map)) {
            return null;
        }
        Object rawIp = ((Map<?, ?>) rawAddress).get("ip");
        if (!(rawIp instanceof Map)) {
            return null;
        }
        Object rawV4 = ((Map<?, ?>) rawIp).get("Ipv4");
        if (!(rawV4 instanceof Map)) {
            return null;
        }
        Object rawAddr = ((Map<?, ?>) rawV4).get("addr");
        if (!(rawAddr instanceof Number)) {
            return null;
        }
        long value = ((Number) rawAddr).longValue() & 0xffffffffL;
        return ((value >>> 24) & 255L) + "." + ((value >>> 16) & 255L) + "."
                + ((value >>> 8) & 255L) + "." + (value & 255L);
    }

    public static boolean isValidIPv4(String value) {
        if (value == null) {
            return false;
        }
        String[] parts = value.split("\\.", -1);
        if (parts.length != 4) {
            return false;
        }
        for (String part : parts) {
            if (part.isEmpty() || part.length() > 3) {
                return false;
            }
            for (int i = 0; i < part.length(); i++) {
                if (!Character.isDigit(part.charAt(i))) {
                    return false;
                }
            }
            if (Integer.parseInt(part) > 255) {
                return false;
            }
        }
        return true;
    }

    private static String stringValue(Object value) {
        return value instanceof String ? (String) value : "";
    }

}
