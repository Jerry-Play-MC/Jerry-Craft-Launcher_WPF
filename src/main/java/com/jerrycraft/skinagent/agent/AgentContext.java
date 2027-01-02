package com.jerrycraft.skinagent.agent;

import com.jerrycraft.skinagent.http.LocalSkinHttpServer;
import com.jerrycraft.skinagent.mapping.MappingResolver;
import com.jerrycraft.skinagent.refresh.RefreshPlanner;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.version.GameVersion;

/**
 * Process-wide wiring shared between premain, authlib hooks and sync code.
 * Hooks run inside authlib methods, so everything they call is static and
 * allocation-light.
 */
public final class AgentContext {
    private static volatile AgentContext current;

    private final AgentConfig config;
    private final GameVersion version;
    private final MappingResolver mappings;
    private final SkinCatalog catalog;
    private final LocalSkinHttpServer http;
    private final RefreshPlanner.Plan refreshPlan;
    private final boolean localSkinEnabled;

    public AgentContext(AgentConfig config, GameVersion version, MappingResolver mappings,
                        SkinCatalog catalog, LocalSkinHttpServer http) {
        this(config, version, mappings, catalog, http, true);
    }

    public AgentContext(AgentConfig config, GameVersion version, MappingResolver mappings,
                        SkinCatalog catalog, LocalSkinHttpServer http, boolean localSkinEnabled) {
        this.config = config;
        this.version = version;
        this.mappings = mappings;
        this.catalog = catalog;
        this.http = http;
        this.refreshPlan = RefreshPlanner.plan(mappings);
        this.localSkinEnabled = localSkinEnabled;
    }

    public static AgentContext current() {
        return current;
    }

    /** Installs the context for hooks.  Used by premain and by the tests. */
    public static void install(AgentContext context) {
        current = context;
    }

    public static void uninstall(AgentContext expected) {
        if (current == expected) {
            current = null;
        }
    }

    public AgentConfig config() {
        return config;
    }

    public GameVersion version() {
        return version;
    }

    public MappingResolver mappings() {
        return mappings;
    }

    /** Injection target classes inferred at startup from the mapping table. */
    public RefreshPlanner.Plan refreshPlan() {
        return refreshPlan;
    }

    public SkinCatalog catalog() {
        return catalog;
    }

    public LocalSkinHttpServer http() {
        return http;
    }

    /**
     * False for online/premium or unclassified sessions.  All local texture
     * import, serving and authlib injection paths must stay inert when false.
     */
    public boolean localSkinEnabled() {
        return localSkinEnabled;
    }

    public String assetUrl(AssetKind kind, String hash) {
        return http == null ? null : http.assetUrl(kind, hash);
    }

    public boolean isOwnAssetUrl(String url) {
        return http != null && http.isOwnAssetUrl(url);
    }

    public void close() {
        if (http != null) {
            http.stop();
        }
    }
}
