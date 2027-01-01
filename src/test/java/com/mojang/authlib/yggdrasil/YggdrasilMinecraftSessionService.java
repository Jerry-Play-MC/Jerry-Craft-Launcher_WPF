package com.mojang.authlib.yggdrasil;

import com.mojang.authlib.GameProfile;

import java.net.InetAddress;

/**
 * Test double for the two blocking session-service entry points used by
 * Minecraft 1.12.2.  The counters prove whether the original method body was
 * reached or whether the Agent returned before any network work.
 */
public class YggdrasilMinecraftSessionService {
    private boolean joinServerReached;
    private boolean hasJoinedServerReached;

    public void joinServer(GameProfile profile, String accessToken, String serverId) {
        joinServerReached = true;
    }

    public GameProfile hasJoinedServer(GameProfile profile, String serverId, InetAddress address) {
        hasJoinedServerReached = true;
        return profile;
    }

    public boolean joinServerReached() {
        return joinServerReached;
    }

    public boolean hasJoinedServerReached() {
        return hasJoinedServerReached;
    }
}
