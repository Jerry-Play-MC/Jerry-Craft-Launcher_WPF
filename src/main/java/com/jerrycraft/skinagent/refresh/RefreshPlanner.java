package com.jerrycraft.skinagent.refresh;

import com.jerrycraft.skinagent.mapping.MappingResolver;

import java.util.Optional;

/**
 * Infers Minecraft client injection targets using readable Minecraft class
 * names only.  In obfuscated versions the readable name is translated through
 * the ProGuard mapping loaded from
 * {@code <cacheDir>\mappings\<vanillaMinecraftVersion>.txt};
 * in deobfuscated versions the readable name is used directly.
 *
 * <p>The plan proves the mapping lookup boundary.  Replacing an already-rendered
 * entity's texture via the inferred class is still left for a later adapter;
 * this prototype only reports/logs the inferred targets and never sends a
 * Minecraft packet for refresh.</p>
 */
public final class RefreshPlanner {
    private static final String[] PLAYER_INFO_CANDIDATES = {
            "net.minecraft.client.multiplayer.PlayerInfo"
    };
    private static final String[] PLAYER_CANDIDATES = {
            "net.minecraft.client.player.AbstractClientPlayer",
            "net.minecraft.client.entity.player.AbstractClientPlayerEntity",
            "net.minecraft.client.entity.player.ClientPlayerEntity"
    };

    private RefreshPlanner() {
    }

    public static Plan plan(MappingResolver resolver) {
        if (!resolver.canResolveClientClasses()) {
            return new Plan(false, null, null, null, null,
                    "authlib-only: client mapping unavailable, rendered-entity refresh is unavailable");
        }
        Resolved playerInfo = firstResolved(resolver, PLAYER_INFO_CANDIDATES);
        Resolved player = firstResolved(resolver, PLAYER_CANDIDATES);
        boolean resolved = playerInfo != null || player != null;
        return new Plan(resolved,
                playerInfo == null ? null : playerInfo.readable,
                playerInfo == null ? null : playerInfo.runtime,
                player == null ? null : player.readable,
                player == null ? null : player.runtime,
                resolved
                        ? "refresh injection targets inferred from the mapping; invocation adapter not implemented in this prototype"
                        : "no candidate readable name was present in the loaded mapping");
    }

    private static Resolved firstResolved(MappingResolver resolver, String[] readableNames) {
        for (String readable : readableNames) {
            Optional<String> resolved = resolver.resolveClass(readable);
            if (resolved.isPresent()) {
                return new Resolved(readable, resolved.get());
            }
        }
        return null;
    }

    private static final class Resolved {
        private final String readable;
        private final String runtime;

        private Resolved(String readable, String runtime) {
            this.readable = readable;
            this.runtime = runtime;
        }
    }

    public static final class Plan {
        private final boolean available;
        private final String playerInfoReadable;
        private final String playerInfoClass;
        private final String playerReadable;
        private final String playerClass;
        private final String note;

        Plan(boolean available, String playerInfoReadable, String playerInfoClass,
             String playerReadable, String playerClass, String note) {
            this.available = available;
            this.playerInfoReadable = playerInfoReadable;
            this.playerInfoClass = playerInfoClass;
            this.playerReadable = playerReadable;
            this.playerClass = playerClass;
            this.note = note;
        }

        public boolean available() {
            return available;
        }

        /** Runtime (obfuscated or readable) class name of PlayerInfo. */
        public String playerInfoClass() {
            return playerInfoClass;
        }

        /** Readable Mojang name of PlayerInfo that matched in the mapping. */
        public String playerInfoReadable() {
            return playerInfoReadable;
        }

        public String playerClass() {
            return playerClass;
        }

        public String playerReadable() {
            return playerReadable;
        }

        public String note() {
            return note;
        }

        public String describe() {
            return "playerInfo=" + describeTarget(playerInfoReadable, playerInfoClass)
                    + ", player=" + describeTarget(playerReadable, playerClass)
                    + " (" + note + ")";
        }

        private static String describeTarget(String readable, String runtime) {
            if (readable == null && runtime == null) {
                return "unresolved";
            }
            if (readable == null || readable.equals(runtime)) {
                return String.valueOf(runtime);
            }
            return readable + " -> " + runtime;
        }
    }
}
