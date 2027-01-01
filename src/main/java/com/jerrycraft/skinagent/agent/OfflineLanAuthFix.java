package com.jerrycraft.skinagent.agent;

import com.jerrycraft.skinagent.version.VersionProbe;

import java.util.List;
import java.util.Map;

/**
 * Fast offline LAN login fallback for Minecraft 1.12.2.
 *
 * <p>1.12.2 still asks Mojang's session service to verify players when an
 * integrated singleplayer world is opened to LAN.  authlib 1.5.25 sets a
 * 15-second connect timeout and a 15-second read timeout on each request, so
 * an offline client that cannot reach the session service can appear to hang
 * for up to a minute before both sides fall back to the normal offline LAN
 * behaviour.  The fix is deliberately limited to an unambiguous offline
 * <em>client</em> launch of vanilla 1.12.2; online sessions and dedicated
 * server launches keep the original verification path.</p>
 */
public final class OfflineLanAuthFix {
    public static final String AFFECTED_VERSION = "1.12.2";

    private OfflineLanAuthFix() {
    }

    public static boolean isAffectedVersion(String vanillaVersion) {
        return AFFECTED_VERSION.equals(vanillaVersion);
    }

    /**
     * @param enabled        whether {@code offlineLanAuthFix} is enabled
     * @param vanillaVersion resolved vanilla Minecraft version
     * @param arguments      JVM input and game command-line arguments
     * @return true only for a clearly offline 1.12.2 client launch
     */
    public static boolean shouldApply(boolean enabled, String vanillaVersion, List<String> arguments) {
        if (!enabled || !isAffectedVersion(vanillaVersion)) {
            return false;
        }
        Map<String, String> options = VersionProbe.parseOptions(arguments);
        String username = options.get("--username");
        if (username == null || username.trim().isEmpty()) {
            // A dedicated server launch has no player username.  Never bypass
            // its hasJoinedServer check even if its JVM has no access token.
            return false;
        }
        return OfflineSocialFix.isOfflineSession(arguments);
    }
}
