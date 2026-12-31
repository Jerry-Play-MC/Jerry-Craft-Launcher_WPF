package com.jerrycraft.skinagent.skin;

/** The content-addressed asset kinds the prototype serves and synchronises. */
public enum AssetKind {
    SKIN("skin", "skins"),
    CAPE("cape", "capes");

    private final String wireName;
    private final String directoryName;

    AssetKind(String wireName, String directoryName) {
        this.wireName = wireName;
        this.directoryName = directoryName;
    }

    /** Name used in URLs and in the TCP request line. */
    public String wireName() {
        return wireName;
    }

    /** Directory below the cache root. */
    public String directoryName() {
        return directoryName;
    }

    public static AssetKind fromWireName(String value) {
        for (AssetKind kind : values()) {
            if (kind.wireName.equals(value)) {
                return kind;
            }
        }
        return null;
    }
}
