package com.mojang.authlib.yggdrasil;

/** Test double for the authlib whitelist; must be bypassed only for local URLs. */
public class TextureUrlChecker {
    public static boolean isAllowedTextureDomain(String url) {
        return url != null && url.startsWith("https://textures.minecraft.net/");
    }
}
