package com.jerrycraft.skinagent.agent;

import com.jerrycraft.skinagent.version.VersionProbe;

import java.util.List;
import java.util.Locale;
import java.util.Map;

/**
 * Fail-closed policy for local skin/cape import, LAN sync and texture
 * injection.
 *
 * <p>Local textures are allowed only for a clearly offline legacy launch:
 * {@code --userType} must be absent or {@code legacy}, and the session token
 * must be absent, empty, or the offline placeholder {@code 0}.  Microsoft
 * ({@code msa}), Mojang ({@code mojang}), unknown user types and any
 * real-looking session token disable all local texture features even when
 * skin/cape file arguments were supplied.  Premium profiles keep their
 * official Mojang textures and Realms/online-mode authentication untouched.</p>
 */
public final class LocalSkinPolicy {
    private LocalSkinPolicy() {
    }

    /**
     * @return true only when local skin/cape features are safe for this launch
     */
    public static boolean isLocalSkinAllowed(List<String> arguments) {
        Map<String, String> options = VersionProbe.parseOptions(arguments);
        String userType = options.get("--userType");
        if (userType != null) {
            String normalized = userType.trim().toLowerCase(Locale.ROOT);
            if (!normalized.isEmpty() && !"legacy".equals(normalized)) {
                return false;
            }
        }
        return OfflineSocialFix.isOfflineSession(arguments);
    }
}
