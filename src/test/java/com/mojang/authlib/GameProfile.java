package com.mojang.authlib;

import com.mojang.authlib.properties.PropertyMap;

/** Test double that mirrors the getter-based authlib GameProfile surface. */
public class GameProfile {
    private final String name;
    private final PropertyMap properties = new PropertyMap();

    public GameProfile(String name) {
        this.name = name;
    }

    public String getName() {
        return name;
    }

    public PropertyMap getProperties() {
        return properties;
    }

    public String getId() {
        return "00000000-0000-0000-0000-000000000001";
    }
}
