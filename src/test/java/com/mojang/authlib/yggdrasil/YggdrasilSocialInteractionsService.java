package com.mojang.authlib.yggdrasil;

import java.util.UUID;

/**
 * Minimal authlib 2.1.28-shaped test double.  The real service returns false
 * for these three privileges when an offline launch is made while the
 * privileges endpoint is reachable; the transformer may replace only these
 * getters when OfflineSocialFix is enabled.
 */
public class YggdrasilSocialInteractionsService {
    public boolean serversAllowed() {
        return false;
    }

    public boolean realmsAllowed() {
        return false;
    }

    public boolean chatAllowed() {
        return false;
    }

    public boolean isBlockedPlayer(UUID playerId) {
        return true;
    }
}
