package com.jerrycraft.skinagent.agent;

import com.jerrycraft.skinagent.mapping.MojangMappingDownloader;

import java.nio.file.Path;
import java.nio.file.Paths;

/**
 * Small immutable-in-spirit configuration object.
 *
 * <p>Launcher-facing positional forms (after the agent JAR path):
 * {@code .JCLSkinAgentPath[|skinPng[|capePng]]}.  The first positional
 * argument (cache directory) is required; skin and cape are optional and may
 * be left empty (for example {@code cacheDir||cape.png} or just
 * {@code cacheDir}).  The skin/cape are bound to the launch's
 * {@code --username} when the agent starts.  The old
 * {@code key=value;key=value} form and {@code -Dskinagent.<key>=...} system
 * properties remain supported for debugging and tests.</p>
 */
public final class AgentConfig {
    private static final String[] KEY_VALUE_KEYS = {
            "cacheDir", "sync", "group", "discoveryPort", "httpPort", "tcpPort",
            "presenceIntervalMs", "digestIntervalMs", "peerTimeoutMs", "skinFile", "capeFile",
            "downloadMappings", "mappingManifestUrl", "offlineSocialFix", "offlineLanAuthFix"
    };

    // The positional first argument is the required .JCLSkinAgent cache dir
    // and is auto-managed (hidden; transient data deleted on exit, mappings
    // preserved).  An explicit
    // -Dskinagent.cacheDir=... or cacheDir=... is a persistent override.
    private Path cacheDir;
    private boolean temporaryCacheDir;
    private Path skinFile;
    private Path capeFile;
    private boolean syncEnabled = true;
    private boolean downloadMappings = true;
    private String mappingManifestUrl = MojangMappingDownloader.DEFAULT_VERSION_MANIFEST_URL;
    private String offlineSocialFix = OfflineSocialFix.MODE_AUTO;
    private boolean offlineLanAuthFix = true;
    private String multicastGroup = "239.255.77.77";
    private int discoveryPort = 47831;
    private int httpPort = 0;
    private int tcpPort = 0;
    private long presenceIntervalMs = 3000L;
    private long digestIntervalMs = 4000L;
    private long peerTimeoutMs = 15000L;

    public static AgentConfig defaults() {
        return new AgentConfig();
    }

    public static AgentConfig fromAgentArgs(String agentArgs) {
        AgentConfig config = defaults();
        for (String key : KEY_VALUE_KEYS) {
            String value = System.getProperty("skinagent." + key);
            if (value != null) {
                apply(config, key, value);
            }
        }
        if (agentArgs != null && !agentArgs.trim().isEmpty()) {
            String argument = stripQuotes(agentArgs.trim());
            if (looksLikeKeyValueConfig(argument)) {
                for (String pair : argument.split("[;,]")) {
                    String trimmed = pair.trim();
                    if (trimmed.isEmpty()) {
                        continue;
                    }
                    int equals = trimmed.indexOf('=');
                    if (equals <= 0) {
                        throw new IllegalArgumentException("invalid agent argument: " + trimmed);
                    }
                    apply(config, trimmed.substring(0, equals).trim(), trimmed.substring(equals + 1).trim());
                }
            } else {
                // Positional form: .JCLSkinAgent[|skinPng[|capePng]].
                // ';' or '|' may separate the paths; skin/cape slots may be
                // empty (cache||cape.png) or omitted entirely (cache only).
                String[] parts = argument.split("[;|]", -1);
                if (parts.length > 3) {
                    throw new IllegalArgumentException(
                            "too many agent arguments; expected <cacheDir>[|<skinPng>[|<capePng>]]: " + argument);
                }
                String cache = stripQuotes(parts[0].trim());
                if (cache.isEmpty()) {
                    throw new IllegalArgumentException(
                            "first agent argument must be the .JCLSkinAgent cache directory (cannot be empty)");
                }
                config.cacheDir = Paths.get(cache).toAbsolutePath().normalize();
                config.temporaryCacheDir = true;
                if (parts.length >= 2) {
                    String skin = stripQuotes(parts[1].trim());
                    if (!skin.isEmpty()) {
                        config.skinFile = Paths.get(skin).toAbsolutePath().normalize();
                    }
                }
                if (parts.length == 3) {
                    String cape = stripQuotes(parts[2].trim());
                    if (!cape.isEmpty()) {
                        config.capeFile = Paths.get(cape).toAbsolutePath().normalize();
                    }
                }
            }
        }
        if (config.cacheDir() == null) {
            throw new IllegalArgumentException("missing first agent argument: .JCLSkinAgent cache directory; "
                    + "usage: -javaagent:skin-agent.jar=<.JCLSkinAgent>[|<skinPng>[|<capePng>]]");
        }
        if (System.getProperty("skinagent.debug") != null) {
            com.jerrycraft.skinagent.util.AgentLog.setDebug(
                    Boolean.parseBoolean(System.getProperty("skinagent.debug")));
        }
        return config;
    }

    private static void apply(AgentConfig config, String key, String value) {
        switch (key) {
            case "skinFile":
                config.skinFile = Paths.get(stripQuotes(value)).toAbsolutePath().normalize();
                break;
            case "capeFile":
                config.capeFile = Paths.get(stripQuotes(value)).toAbsolutePath().normalize();
                break;
            case "cacheDir":
                config.cacheDir = Paths.get(value).toAbsolutePath().normalize();
                config.temporaryCacheDir = false;
                break;
            case "sync":
                config.syncEnabled = Boolean.parseBoolean(value);
                break;
            case "downloadMappings":
                config.downloadMappings = Boolean.parseBoolean(value);
                break;
            case "mappingManifestUrl":
                config.mappingManifestUrl = stripQuotes(value);
                break;
            case "offlineSocialFix":
                config.offlineSocialFix = OfflineSocialFix.normalizeMode(value);
                break;
            case "offlineLanAuthFix":
                config.offlineLanAuthFix = Boolean.parseBoolean(value);
                break;
            case "group":
                config.multicastGroup = value;
                break;
            case "discoveryPort":
                config.discoveryPort = parseInt(key, value);
                break;
            case "httpPort":
                config.httpPort = parseInt(key, value);
                break;
            case "tcpPort":
                config.tcpPort = parseInt(key, value);
                break;
            case "presenceIntervalMs":
                config.presenceIntervalMs = parseLong(key, value);
                break;
            case "digestIntervalMs":
                config.digestIntervalMs = parseLong(key, value);
                break;
            case "peerTimeoutMs":
                config.peerTimeoutMs = parseLong(key, value);
                break;
            default:
                throw new IllegalArgumentException("unknown agent argument: " + key);
        }
    }

    private static int parseInt(String key, String value) {
        try {
            return Integer.parseInt(value);
        } catch (NumberFormatException e) {
            throw new IllegalArgumentException("agent argument " + key + " is not an integer: " + value);
        }
    }

    /** Recognise the old key=value debugging form without splitting a plain path. */
    private static boolean looksLikeKeyValueConfig(String argument) {
        int equals = argument.indexOf('=');
        if (equals <= 0) {
            return false;
        }
        String key = argument.substring(0, equals).trim();
        for (String known : KEY_VALUE_KEYS) {
            if (known.equals(key)) {
                return true;
            }
        }
        return false;
    }

    private static String stripQuotes(String value) {
        String trimmed = value.trim();
        if (trimmed.length() >= 2) {
            char first = trimmed.charAt(0);
            char last = trimmed.charAt(trimmed.length() - 1);
            if ((first == '"' && last == '"') || (first == '\'' && last == '\'')) {
                return trimmed.substring(1, trimmed.length() - 1).trim();
            }
        }
        return trimmed;
    }

    private static long parseLong(String key, String value) {
        try {
            return Long.parseLong(value);
        } catch (NumberFormatException e) {
            throw new IllegalArgumentException("agent argument " + key + " is not a number: " + value);
        }
    }

    public AgentConfig cacheDir(Path value) {
        this.cacheDir = value.toAbsolutePath().normalize();
        this.temporaryCacheDir = false;
        return this;
    }

    public AgentConfig skinFile(Path value) {
        this.skinFile = value == null ? null : value.toAbsolutePath().normalize();
        return this;
    }

    public AgentConfig capeFile(Path value) {
        this.capeFile = value == null ? null : value.toAbsolutePath().normalize();
        return this;
    }

    public AgentConfig syncEnabled(boolean value) {
        this.syncEnabled = value;
        return this;
    }

    /** Whether a missing versioned mapping table is downloaded from Mojang. */
    public boolean downloadMappings() {
        return downloadMappings;
    }

    /** Mojang version manifest used when automatic mapping download is enabled. */
    public String mappingManifestUrl() {
        return mappingManifestUrl;
    }

    /** Offline 1.16.4/1.16.5 social-interactions workaround mode: auto, force or off. */
    public String offlineSocialFix() {
        return offlineSocialFix;
    }

    /**
     * Whether to skip the blocking Mojang session-service calls for a clearly
     * offline 1.12.2 LAN client launch.  Enabled by default; online sessions
     * and dedicated server launches are never affected.
     */
    public boolean offlineLanAuthFix() {
        return offlineLanAuthFix;
    }

    public AgentConfig multicastGroup(String value) {
        this.multicastGroup = value;
        return this;
    }

    public AgentConfig discoveryPort(int value) {
        this.discoveryPort = value;
        return this;
    }

    public AgentConfig httpPort(int value) {
        this.httpPort = value;
        return this;
    }

    public AgentConfig tcpPort(int value) {
        this.tcpPort = value;
        return this;
    }

    public AgentConfig presenceIntervalMs(long value) {
        this.presenceIntervalMs = value;
        return this;
    }

    public AgentConfig digestIntervalMs(long value) {
        this.digestIntervalMs = value;
        return this;
    }

    public AgentConfig peerTimeoutMs(long value) {
        this.peerTimeoutMs = value;
        return this;
    }

    public Path cacheDir() {
        return cacheDir;
    }

    /** True for the positional first argument cache: hidden; its mappings persist on exit. */
    public boolean temporaryCacheDir() {
        return temporaryCacheDir;
    }

    /** Skin PNG supplied as the second positional argument, or null when absent. */
    public Path skinFile() {
        return skinFile;
    }

    /** Cape PNG supplied as the optional third positional argument, or null when absent. */
    public Path capeFile() {
        return capeFile;
    }

    public boolean syncEnabled() {
        return syncEnabled;
    }

    public String multicastGroup() {
        return multicastGroup;
    }

    public int discoveryPort() {
        return discoveryPort;
    }

    public int httpPort() {
        return httpPort;
    }

    public int tcpPort() {
        return tcpPort;
    }

    public long presenceIntervalMs() {
        return presenceIntervalMs;
    }

    public long digestIntervalMs() {
        return digestIntervalMs;
    }

    public long peerTimeoutMs() {
        return peerTimeoutMs;
    }
}
