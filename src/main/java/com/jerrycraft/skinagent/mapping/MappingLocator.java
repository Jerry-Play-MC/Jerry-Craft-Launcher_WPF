package com.jerrycraft.skinagent.mapping;

import java.nio.file.Files;
import java.nio.file.Path;

/**
 * Fixed, version-scoped mapping location inside the .JCLSkinAgent cache:
 *
 * <pre>
 * &lt;cacheDir&gt;\mappings\&lt;vanillaMinecraftVersion&gt;.txt
 * </pre>
 *
 * For example the Forge instance {@code 1.21.11-61.2.6} looks only for
 * {@code mappings\1.21.11.txt}.  Unversioned files such as {@code client.txt}
 * and files named for other Minecraft versions are never selected: a mapping
 * table must not silently be reused by a different game version.
 */
public final class MappingLocator {
    public static final String SUBDIRECTORY = "mappings";
    public static final String LEGACY_UNVERSIONED_FILE = "client.txt";
    public static final String EXTENSION = ".txt";

    private MappingLocator() {
    }

    public static Path mappingDirectory(Path cacheDir) {
        return cacheDir.resolve(SUBDIRECTORY);
    }

    /** File name for one vanilla version, or null for an unsafe/empty version. */
    public static String mappingFileName(String vanillaVersion) {
        if (!isSafeVersionToken(vanillaVersion)) {
            return null;
        }
        return vanillaVersion + EXTENSION;
    }

    /** Version-scoped mapping file inside the fixed subdirectory. */
    public static Path mappingFile(Path cacheDir, String vanillaVersion) {
        String fileName = mappingFileName(vanillaVersion);
        return fileName == null ? null : mappingDirectory(cacheDir).resolve(fileName);
    }

    /** Returns the existing mapping file for exactly this version, or null. */
    public static Path find(Path cacheDir, String vanillaVersion) {
        if (cacheDir == null) {
            return null;
        }
        Path mappingFile = mappingFile(cacheDir, vanillaVersion);
        return mappingFile != null && Files.isRegularFile(mappingFile) ? mappingFile : null;
    }

    private static boolean isSafeVersionToken(String value) {
        if (value == null || value.isEmpty() || ".".equals(value) || "..".equals(value)) {
            return false;
        }
        for (int i = 0; i < value.length(); i++) {
            char c = value.charAt(i);
            if (!(Character.isLetterOrDigit(c) || c == '.' || c == '_' || c == '-')) {
                return false;
            }
        }
        return true;
    }
}
