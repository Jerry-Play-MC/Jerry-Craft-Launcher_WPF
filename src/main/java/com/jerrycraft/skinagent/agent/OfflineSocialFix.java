package com.jerrycraft.skinagent.agent;

import com.jerrycraft.skinagent.version.VersionProbe;

import java.util.List;
import java.util.Locale;
import java.util.Map;

/**
 * Workaround for the offline social-interactions lock in Minecraft 1.16.4 and
 * 1.16.5.
 *
 * <p>Those two releases ship authlib 2.1.28, whose
 * {@code YggdrasilSocialInteractionsService} turns an online-but-offline
 * account's failed privileges lookup into disabled multiplayer, Realms and
 * chat.  OfflineSocialInteractions (used when no network is available) allows
 * all three.  Other releases use different authlib generations (1.17 moved to
 * authlib 2.3.31, which reports the failure as an AuthenticationException and
 * falls back to the offline service), so this workaround is intentionally
 * limited to the two affected releases.</p>
 *
 * <p>Auto mode only applies to sessions whose access token is absent, empty,
 * or the conventional offline placeholder {@code 0}.  Online accounts keep
 * their normal privileges.  {@code force} exists for offline launchers that
 * put a random fake token in the launch command; {@code off} disables the
 * workaround entirely.  This does not make an offline account valid for an
 * online-mode server.</p>
 */
public final class OfflineSocialFix {
    public static final String MODE_AUTO = "auto";
    public static final String MODE_FORCE = "force";
    public static final String MODE_OFF = "off";

    private OfflineSocialFix() {
    }

    public static String normalizeMode(String raw) {
        String value = raw == null ? "" : raw.trim().toLowerCase(Locale.ROOT);
        if (value.isEmpty() || MODE_AUTO.equals(value)) {
            return MODE_AUTO;
        }
        if (MODE_FORCE.equals(value) || "true".equals(value) || "on".equals(value)) {
            return MODE_FORCE;
        }
        if (MODE_OFF.equals(value) || "false".equals(value) || "off".equals(value)) {
            return MODE_OFF;
        }
        throw new IllegalArgumentException("offlineSocialFix must be auto, force or off: " + raw);
    }

    public static boolean isAffectedVersion(String vanillaVersion) {
        return "1.16.4".equals(vanillaVersion) || "1.16.5".equals(vanillaVersion);
    }

    /**
     * True only for an obviously unauthenticated launch.  The token itself is
     * never logged.
     */
    public static boolean isOfflineSession(List<String> arguments) {
        Map<String, String> options = VersionProbe.parseOptions(arguments);
        String token = options.get("--accessToken");
        if (token == null) {
            token = options.get("--session");
        }
        if (token == null) {
            return true;
        }
        String trimmed = token.trim();
        return trimmed.isEmpty() || "0".equals(trimmed);
    }

    public static boolean shouldApply(String mode, String vanillaVersion, List<String> arguments) {
        String normalized = normalizeMode(mode);
        if (MODE_OFF.equals(normalized) || !isAffectedVersion(vanillaVersion)) {
            return false;
        }
        if (MODE_FORCE.equals(normalized)) {
            return true;
        }
        return isOfflineSession(arguments);
    }
}
