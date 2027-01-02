package com.jerrycraft.skinagent.agent;

import com.jerrycraft.skinagent.hook.AuthlibHooks;
import com.jerrycraft.skinagent.http.LocalSkinHttpServer;
import com.jerrycraft.skinagent.mapping.MappingLocator;
import com.jerrycraft.skinagent.mapping.MappingResolver;
import com.jerrycraft.skinagent.mapping.MojangMappingDownloader;
import com.jerrycraft.skinagent.mapping.ProguardMapping;
import com.jerrycraft.skinagent.refresh.RefreshPlanner;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.PngSkinInspector;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.skin.SkinModel;
import com.jerrycraft.skinagent.sync.SyncService;
import com.jerrycraft.skinagent.sync.TerracottaSyncService;
import com.jerrycraft.skinagent.transform.AuthlibTransformer;
import com.jerrycraft.skinagent.util.AgentLog;
import com.jerrycraft.skinagent.version.GameVersion;
import com.jerrycraft.skinagent.version.VersionProbe;

import java.lang.instrument.Instrumentation;
import java.lang.management.ManagementFactory;
import java.net.URL;
import java.io.IOException;
import java.nio.file.Files;
import java.nio.file.LinkOption;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.List;

/**
 * Premain entry point: -javaagent:skin-agent.jar
 *
 * <p>Startup order: probe version -> load mapping (obfuscated only) -> local
 * HTTP server -> install authlib transformer -> start optional LAN sync.
 * Everything is wrapped so a failure can never prevent the game from
 * starting; authlib injection and sync simply stay unavailable if setup fails.</p>
 */
public final class SkinAgent {
    private SkinAgent() {
    }

    public static void premain(String agentArgs, Instrumentation instrumentation) {
        try {
            bootstrap(agentArgs, instrumentation);
        } catch (Throwable error) {
            AgentLog.warn("agent startup failed; game continues without skin agent", error);
        }
    }

    /**
     * Visible for tests/embedding.  Returns the installed context.
     */
    public static AgentContext bootstrap(String agentArgs, Instrumentation instrumentation) throws Exception {
        if (AgentLog.isDebug()) {
            AgentLog.debug("raw agent arguments (len=%d): %s",
                    agentArgs == null ? -1 : agentArgs.length(), printAgentArgs(agentArgs));
        }
        List<String> jvmInputArguments = ManagementFactory.getRuntimeMXBean().getInputArguments();
        String effectiveAgentArgs = recoverAgentOptions(agentArgs, jvmInputArguments);
        if (AgentLog.isDebug() && !equal(agentArgs, effectiveAgentArgs)) {
            AgentLog.debug("using full agent options recovered from JVM input arguments: "
                    + printAgentArgs(effectiveAgentArgs));
        }
        AgentConfig config = AgentConfig.fromAgentArgs(effectiveAgentArgs);
        List<String> arguments = new ArrayList<String>();
        arguments.addAll(jvmInputArguments);
        arguments.addAll(VersionProbe.tokenizeCommandLine(System.getProperty("sun.java.command", "")));
        String forcedVersion = System.getProperty("skinagent.version");
        if (forcedVersion != null && !forcedVersion.trim().isEmpty()) {
            arguments.add("--version");
            arguments.add(forcedVersion.trim());
        }
        String classpath = System.getProperty("java.class.path", "");
        GameVersion version = VersionProbe.probe(arguments, classpath);
        boolean offlineSocialFix = OfflineSocialFix.shouldApply(
                config.offlineSocialFix(), version.vanillaVersion(), arguments);
        boolean offlineLanAuthFix = OfflineLanAuthFix.shouldApply(
                config.offlineLanAuthFix(), version.vanillaVersion(), arguments);
        boolean localSkinEnabled = LocalSkinPolicy.isLocalSkinAllowed(arguments);

        // The first positional argument (.JCLSkinAgent path) is required by
        // AgentConfig.fromAgentArgs; it is hidden and its transient data is
        // removed on exit, while mappings\ remains for future launches.
        final boolean temporaryCache = config.temporaryCacheDir();
        prepareCacheDirectory(config.cacheDir(), temporaryCache);
        final Path temporaryCacheDir = temporaryCache ? config.cacheDir() : null;
        Path logFile = openLogFile(instrumentation, version, config.cacheDir());
        AgentLog.info("version probe: " + version.describe());
        AgentLog.info("agent version: " + AgentVersion.VERSION);
        AgentLog.info("local skin/cape rendering: %s", localSkinEnabled
                ? "enabled (clearly offline legacy session)"
                : "disabled (online/premium or unclassified session; file arguments and LAN sync ignored)");
        AgentLog.info("cache directory: %s%s", config.cacheDir(),
                temporaryCache
                        ? " (hidden temporary cache; skins/catalog deleted on exit, mappings preserved)"
                        : " (persistent override, kept)");
        if (logFile != null) {
            AgentLog.info("agent log file: " + logFile);
        }
        if (offlineSocialFix) {
            AgentLog.info("legacy offline social-interactions fix active for Minecraft %s (mode=%s): "
                            + "serversAllowed/realmsAllowed/chatAllowed -> true",
                    version.vanillaVersion(), config.offlineSocialFix());
        } else if (OfflineSocialFix.isAffectedVersion(version.vanillaVersion())) {
            AgentLog.info("legacy offline social-interactions fix not active for Minecraft %s "
                            + "(mode=%s): online session or disabled",
                    version.vanillaVersion(), config.offlineSocialFix());
        }
        if (offlineLanAuthFix) {
            AgentLog.info("legacy offline LAN authentication fast-fallback active for Minecraft %s: "
                            + "client joinServer skipped; host hasJoinedServer returns unverified so "
                            + "vanilla LAN fallback can proceed",
                    version.vanillaVersion());
        } else if (OfflineLanAuthFix.isAffectedVersion(version.vanillaVersion())) {
            AgentLog.info("legacy offline LAN authentication fast-fallback not active for Minecraft %s "
                            + "(online session, disabled, or non-client launch)",
                    version.vanillaVersion());
        }

        MappingResolver mappings = loadMappings(version, config);
        AgentLog.info("mapping mode: " + mappings.describe());
        logInferredInjectionTargets(mappings);

        SkinCatalog catalog = new SkinCatalog(config.cacheDir());
        bindConfiguredSkinFiles(config, catalog, arguments, localSkinEnabled);
        LocalSkinHttpServer http = null;
        SyncService sync = null;
        TerracottaSyncService terracottaSync = null;
        AgentContext context = null;
        boolean hookInstalled = false;
        try {
            if (localSkinEnabled) {
                http = LocalSkinHttpServer.start(catalog, config.httpPort());
            }
            context = new AgentContext(config, version, mappings, catalog, http, localSkinEnabled);
            final AgentContext installedContext = context;

            if (instrumentation != null) {
                AuthlibTransformer transformer = new AuthlibTransformer(
                        offlineSocialFix, offlineLanAuthFix, localSkinEnabled);
                instrumentation.addTransformer(transformer);
            } else {
                AgentLog.warn("no Instrumentation supplied; authlib transformer was not installed");
            }

            AuthlibHooks.clearTrackedProfiles();
            AgentContext.install(context);
            hookInstalled = true;

            catalog.addListener(new SkinCatalog.Listener() {
                @Override
                public void onAssetUpdated(AssetKind kind, String username, String hash) {
                    if (kind != AssetKind.SKIN) {
                        return;
                    }
                    try {
                        // Profiles already seen by authlib get the new URL now;
                        // the real entity-refresh adapter is intentionally not
                        // called in this prototype.  No Minecraft network
                        // packets are sent for refresh.
                        AuthlibHooks.reapplyTrackedProfiles();
                        AgentLog.debug("skin updated for %s; refresh plan: %s", username,
                                installedContext.refreshPlan().describe());
                    } catch (Throwable error) {
                        AgentLog.warn("post-update profile refresh failed", error);
                    }
                }
            });

            if (!localSkinEnabled) {
                AgentLog.info("LAN sync disabled: local skin/cape features are disabled for this session");
            } else if (!config.syncEnabled()) {
                AgentLog.info("LAN sync disabled by configuration");
            } else if (version.labyMod()) {
                AgentLog.info("LabyMod detected: LAN sync is disabled; only basic authlib injection is active");
            } else {
                try {
                    sync = new SyncService(config, catalog);
                    sync.start();
                } catch (Throwable error) {
                    AgentLog.warn("LAN sync could not start; basic authlib injection continues", error);
                    if (sync != null) {
                        sync.close();
                        sync = null;
                    }
                }
                // Terracotta uses EasyTier with --no-tun, which cannot carry
                // multicast or random LAN ports.  The host binds the already
                // admitted Minecraft UDP port; guests reuse Terracotta's
                // existing UDP forward and never change the whitelist.
                try {
                    terracottaSync = new TerracottaSyncService(config, catalog,
                            VersionProbe.parseOptions(arguments).get("--username"));
                    terracottaSync.start();
                } catch (Throwable error) {
                    AgentLog.warn("Terracotta skin relay could not start; other sync methods continue", error);
                    if (terracottaSync != null) {
                        terracottaSync.close();
                        terracottaSync = null;
                    }
                }
            }

            final SyncService installedSync = sync;
            final TerracottaSyncService installedTerracottaSync = terracottaSync;
            Runtime.getRuntime().addShutdownHook(new Thread(new Runnable() {
                @Override
                public void run() {
                    try {
                        if (installedTerracottaSync != null) {
                            installedTerracottaSync.close();
                        }
                    } catch (Throwable ignored) {
                        // JVM is exiting.
                    }
                    try {
                        if (installedSync != null) {
                            installedSync.close();
                        }
                    } catch (Throwable ignored) {
                        // JVM is exiting.
                    }
                    AgentContext.uninstall(installedContext);
                    try {
                        installedContext.close();
                    } catch (Throwable ignored) {
                        // JVM is exiting.
                    }
                    AgentLog.setLogFile(null);
                    if (temporaryCacheDir != null) {
                        TemporaryCacheCleaner.deleteTransientFiles(temporaryCacheDir);
                    }
                }
            }, "skin-agent-shutdown"));

            AgentLog.info("ready: local skin/cape=%s, textures at %s, cache %s, sync=%s, terracotta=%s",
                    localSkinEnabled ? "on" : "off",
                    http != null ? http.baseUrl() : "off",
                    catalog.root(), sync != null ? "on" : "off",
                    terracottaSync != null ? "on" : "off");
            return context;
        } catch (Throwable error) {
            if (terracottaSync != null) {
                try {
                    terracottaSync.close();
                } catch (Throwable ignored) {
                    // Already failing.
                }
            }
            if (sync != null) {
                try {
                    sync.close();
                } catch (Throwable ignored) {
                    // Already failing.
                }
            }
            if (hookInstalled) {
                AgentContext.uninstall(context);
            }
            if (http != null) {
                try {
                    http.stop();
                } catch (Throwable ignored) {
                    // Already failing.
                }
            }
            AgentLog.setLogFile(null);
            if (temporaryCacheDir != null) {
                TemporaryCacheCleaner.deleteTransientFiles(temporaryCacheDir);
            }
            throw error;
        }
    }

    private static void prepareCacheDirectory(Path cacheDir, boolean hide) throws IOException {
        Files.createDirectories(cacheDir);
        if (hide) {
            try {
                Files.setAttribute(cacheDir, "dos:hidden", Boolean.TRUE, LinkOption.NOFOLLOW_LINKS);
            } catch (Throwable ignored) {
                // Non-Windows filesystems without dos:hidden: the leading dot
                // still makes it hidden on Unix-like systems.
            }
        }
    }

    /**
     * Logs live in <versionDir>\logs (alongside the game log) so they survive
     * the temporary cache deletion.  Fallback: <cacheDir>\logs when no
     * version directory could be probed.
     */
    private static Path openLogFile(Instrumentation instrumentation, GameVersion version, Path cacheDir) {
        if (instrumentation == null) {
            return null;
        }
        try {
            Path logDir = version.versionDirectory() != null
                    ? version.versionDirectory().resolve("logs")
                    : cacheDir.resolve("logs");
            Path logFile = logDir.resolve("skin-agent-" + currentProcessId() + ".log").toAbsolutePath().normalize();
            AgentLog.setLogFile(logFile);
            return logFile;
        } catch (Throwable ignored) {
            return null;
        }
    }

    private static String currentProcessId() {
        try {
            String name = ManagementFactory.getRuntimeMXBean().getName();
            if (name != null) {
                int at = name.indexOf('@');
                return at > 0 ? name.substring(0, at) : name;
            }
        } catch (Throwable ignored) {
            // Fall through.
        }
        return Long.toString(System.nanoTime());
    }

    /**
     * Windows workaround: HotSpot may hand premain a truncated / wrongly
     * decoded options string (observed for non-ASCII paths and for a longer
     * two-positional-argument string).  The same -javaagent argument in
     * {@code RuntimeMXBean.getInputArguments()} keeps the original full text.
     * Recover our own entry there and parse that instead.
     */
    private static String recoverAgentOptions(String receivedAgentArgs, List<String> inputArguments) {
        if (inputArguments == null) {
            return receivedAgentArgs;
        }
        Path ownJar = ownCodeSourcePath();
        for (String argument : inputArguments) {
            if (argument == null || !argument.startsWith("-javaagent:")) {
                continue;
            }
            String rest = argument.substring("-javaagent:".length());
            int equals = rest.indexOf('=');
            String jarPart = unquote(equals >= 0 ? rest.substring(0, equals) : rest).trim();
            boolean own = false;
            if (ownJar != null) {
                try {
                    own = Paths.get(jarPart).toAbsolutePath().normalize().equals(ownJar);
                } catch (RuntimeException ignored) {
                    // Not a parseable agent JAR path.
                }
            }
            if (!own) {
                continue;
            }
            if (equals < 0 || equals == rest.length() - 1) {
                return null; // -javaagent:<own jar> with no options
            }
            return unquote(rest.substring(equals + 1));
        }
        return receivedAgentArgs;
    }

    private static boolean equal(String first, String second) {
        return first == null ? second == null : first.equals(second);
    }

    private static Path ownCodeSourcePath() {
        try {
            URL location = SkinAgent.class.getProtectionDomain().getCodeSource().getLocation();
            if (location != null && "file".equals(location.getProtocol())) {
                return Paths.get(location.toURI()).toAbsolutePath().normalize();
            }
        } catch (Throwable ignored) {
            // Recovery is best effort.
        }
        return null;
    }

    private static String unquote(String value) {
        String trimmed = value.trim();
        if (trimmed.length() >= 2) {
            char first = trimmed.charAt(0);
            char last = trimmed.charAt(trimmed.length() - 1);
            if ((first == '"' && last == '"') || (first == '\'' && last == '\'')) {
                return trimmed.substring(1, trimmed.length() - 1);
            }
        }
        return trimmed;
    }

    /**
     * Launcher-facing positional arguments:
     * {@code -javaagent:skin-agent.jar=<.JCLSkinAgent>[|<skin.png>[|<cape.png>]]}.
     * Skin/cape PNGs are optional and are imported into the content-addressed
     * catalog under the game's {@code --username}; no --user argument needed.
     */
    private static void bindConfiguredSkinFiles(AgentConfig config, SkinCatalog catalog,
                                                List<String> arguments, boolean localSkinEnabled) {
        Path skinFile = config.skinFile();
        Path capeFile = config.capeFile();
        if (!localSkinEnabled) {
            if (skinFile != null || capeFile != null) {
                AgentLog.info("skin/cape file arguments ignored: online/premium or unclassified session");
            }
            return;
        }
        if (skinFile == null && capeFile == null) {
            AgentLog.info("no skin or cape file argument supplied; local asset import is skipped "
                    + "(synced/LAN skins can still be injected and rendered)");
            return;
        }
        String username = VersionProbe.parseOptions(arguments).get("--username");
        if (username == null || username.trim().isEmpty()) {
            AgentLog.warn("skin/cape file was configured but --username was not found in the launch arguments; "
                    + "local asset files were not imported");
            return;
        }
        if (skinFile != null) {
            bindAssetFile(AssetKind.SKIN, skinFile, username, catalog);
        }
        if (capeFile != null) {
            bindAssetFile(AssetKind.CAPE, capeFile, username, catalog);
        }
    }

    private static void bindAssetFile(AssetKind kind, Path file, String username, SkinCatalog catalog) {
        if (!Files.isRegularFile(file)) {
            AgentLog.warn(kind.wireName() + " file does not exist or is not a regular file: " + file);
            return;
        }
        try {
            byte[] png = Files.readAllBytes(file);
            String hash = catalog.importAsset(kind, username, png);
            if (kind == AssetKind.SKIN) {
                SkinModel model = PngSkinInspector.detectModel(png);
                AgentLog.info("skin file bound to %s: sha256=%s, model=%s, file=%s",
                        username, hash, model, file);
            } else {
                AgentLog.info("cape file bound to %s: sha256=%s, file=%s", username, hash, file);
            }
        } catch (Throwable error) {
            AgentLog.warn("could not import " + kind.wireName() + " file " + file + " for " + username, error);
        }
    }

    private static void logInferredInjectionTargets(MappingResolver mappings) {
        if (!mappings.canResolveClientClasses()) {
            return;
        }
        RefreshPlanner.Plan plan = RefreshPlanner.plan(mappings);
        if (plan.available()) {
            AgentLog.info("MC refresh injection targets inferred: " + plan.describe());
        } else {
            AgentLog.warn("mapping loaded but no known PlayerInfo/Player readable class matched: " + plan.describe());
        }
    }

    private static MappingResolver loadMappings(GameVersion version, AgentConfig config) {
        Path cacheDir = config.cacheDir();
        if (version.deobfuscated()) {
            // 26.1+ ships readable names: never load a mapping table or translate.
            AgentLog.info("deobfuscated version: mapping lookup skipped (lookup dir would be "
                    + MappingLocator.mappingDirectory(cacheDir) + ", vanilla="
                    + (version.vanillaVersion() == null ? "?" : version.vanillaVersion()) + ")");
            return MappingResolver.deobfuscated();
        }
        String vanillaVersion = version.vanillaVersion();
        Path mappingDirectory = MappingLocator.mappingDirectory(cacheDir);
        if (vanillaVersion == null) {
            AgentLog.warn("could not determine the vanilla Minecraft version for instance '"
                    + version.id() + "'; versioned mapping lookup skipped in " + mappingDirectory
                    + "; degrading to authlib-only (client refresh/injection-class inference disabled)");
            return MappingResolver.authlibOnly();
        }
        Path mappingFile = MappingLocator.find(cacheDir, vanillaVersion);
        if (mappingFile == null) {
            Path expected = MappingLocator.mappingFile(cacheDir, vanillaVersion);
            if (config.downloadMappings()) {
                AgentLog.info("versioned mapping table missing for vanilla Minecraft %s (instance %s); "
                                + "downloading official client mappings from %s",
                        vanillaVersion, version.id(), config.mappingManifestUrl());
                try {
                    mappingFile = new MojangMappingDownloader(config.mappingManifestUrl())
                            .download(vanillaVersion, cacheDir);
                    AgentLog.info("downloaded official client mappings for vanilla Minecraft %s: %d bytes, saved as %s",
                            vanillaVersion, Files.size(mappingFile), mappingFile);
                } catch (Throwable error) {
                    AgentLog.warn("could not automatically download official client mappings for vanilla Minecraft "
                            + vanillaVersion + " (instance " + version.id() + ", manifest "
                            + config.mappingManifestUrl() + "); expected " + expected
                            + "; degrading to authlib-only", error);
                }
            } else {
                AgentLog.warn("obfuscated version: no versioned mapping table found for vanilla Minecraft "
                        + vanillaVersion + " (instance " + version.id() + "); expected " + expected
                        + "; automatic download is disabled; unversioned "
                        + MappingLocator.LEGACY_UNVERSIONED_FILE
                        + " and other versions are ignored; degrading to authlib-only "
                        + "(client refresh/injection-class inference disabled)");
            }
            if (mappingFile == null) {
                Path unversioned = mappingDirectory.resolve(MappingLocator.LEGACY_UNVERSIONED_FILE);
                if (Files.isRegularFile(unversioned)) {
                    AgentLog.warn("ignoring unversioned mapping file " + unversioned
                            + "; rename it to " + expected
                            + " so it cannot be reused by another version");
                }
                return MappingResolver.authlibOnly();
            }
        }
        try {
            ProguardMapping mapping = ProguardMapping.parse(mappingFile);
            if (mapping.classCount() == 0) {
                AgentLog.warn("mapping file has no readable class entries; degrading to authlib-only: " + mappingFile);
                return MappingResolver.authlibOnly();
            }
            AgentLog.info("loaded client mapping for vanilla Minecraft %s: %d classes, %d methods, %d fields from %s",
                    vanillaVersion, mapping.classCount(), mapping.methodCount(), mapping.fieldCount(), mappingFile);
            return MappingResolver.proguard(mapping);
        } catch (Throwable error) {
            AgentLog.warn("could not read client mapping " + mappingFile
                    + "; degrading to authlib-only", error);
            return MappingResolver.authlibOnly();
        }
    }

    /** ASCII-safe rendering so a command-line encoding problem is diagnosable in logs. */
    private static String printAgentArgs(String value) {
        if (value == null) {
            return "<null>";
        }
        StringBuilder out = new StringBuilder(value.length() + 16);
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            if (c >= 0x20 && c < 0x7f) {
                out.append(c);
            } else {
                out.append(String.format("\\u%04x", (int) c));
            }
        }
        return out.toString();
    }
}
