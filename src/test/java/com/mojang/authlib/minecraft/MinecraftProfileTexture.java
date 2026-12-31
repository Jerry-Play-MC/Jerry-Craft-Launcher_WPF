package com.mojang.authlib.minecraft;

import java.util.Map;

/** Minimal stand-in for authlib's MinecraftProfileTexture. */
public class MinecraftProfileTexture {
    public enum Type {
        SKIN,
        CAPE,
        ELYTRA
    }

    private final String url;

    public MinecraftProfileTexture(String url, Map<String, String> metadata) {
        this.url = url;
    }

    public String getUrl() {
        return url;
    }
}
