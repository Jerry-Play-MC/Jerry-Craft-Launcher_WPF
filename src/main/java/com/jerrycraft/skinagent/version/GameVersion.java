package com.jerrycraft.skinagent.version;

import java.nio.file.Path;

/** Result of startup version probing. */
public final class GameVersion {
    private final String id;
    private final String source;
    private final Path versionDirectory;
    private final String vanillaVersion;
    private final boolean deobfuscated;
    private final boolean labyMod;

    public GameVersion(String id, String source, Path versionDirectory,
                       String vanillaVersion, boolean deobfuscated, boolean labyMod) {
        this.id = id;
        this.source = source;
        this.versionDirectory = versionDirectory;
        this.vanillaVersion = vanillaVersion;
        this.deobfuscated = deobfuscated;
        this.labyMod = labyMod;
    }

    public String id() {
        return id;
    }

    /** Where the id came from: --version, classpath, --assetIndex or unknown. */
    public String source() {
        return source;
    }

    public Path versionDirectory() {
        return versionDirectory;
    }

    /**
     * Vanilla Minecraft version (for example 1.21.11 for the Forge instance
     * 1.21.11-61.2.6), or null when it cannot be established safely.
     */
    public String vanillaVersion() {
        return vanillaVersion;
    }

    public boolean deobfuscated() {
        return deobfuscated;
    }

    public boolean labyMod() {
        return labyMod;
    }

    public String describe() {
        return "id=" + id + " (from " + source + ")"
                + ", vanilla=" + (vanillaVersion == null ? "?" : vanillaVersion)
                + ", deobfuscated=" + deobfuscated
                + ", labyMod=" + labyMod
                + ", versionDir=" + (versionDirectory == null ? "?" : versionDirectory);
    }
}
