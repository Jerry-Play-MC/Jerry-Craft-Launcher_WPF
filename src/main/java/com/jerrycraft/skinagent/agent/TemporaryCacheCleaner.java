package com.jerrycraft.skinagent.agent;

import com.jerrycraft.skinagent.mapping.MappingLocator;
import com.jerrycraft.skinagent.util.AgentLog;

import java.io.IOException;
import java.nio.file.FileVisitResult;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.SimpleFileVisitor;
import java.nio.file.attribute.BasicFileAttributes;

/**
 * Removes the process-local part of the positional cache while preserving the
 * versioned mapping directory for later launches.
 *
 * <p>Skins, capes, catalog.properties, temporary downloads and other files are
 * deleted.  {@code <cacheDir>\mappings} is left untouched, because it holds
 * the version-named mappings that are expensive to download and are safe to
 * reuse across launches.  When no mappings directory exists the whole cache
 * is removed as before.</p>
 */
public final class TemporaryCacheCleaner {
    private TemporaryCacheCleaner() {
    }

    public static void deleteTransientFiles(Path cacheDir) {
        if (cacheDir == null || !Files.exists(cacheDir)) {
            return;
        }
        final Path root = cacheDir.toAbsolutePath().normalize();
        final Path mappings = MappingLocator.mappingDirectory(root).toAbsolutePath().normalize();
        final boolean preserveMappings = Files.isDirectory(mappings);
        try {
            Files.walkFileTree(root, new SimpleFileVisitor<Path>() {
                @Override
                public FileVisitResult visitFile(Path file, BasicFileAttributes attributes) throws IOException {
                    Path absolute = file.toAbsolutePath().normalize();
                    if (!preserveMappings || !absolute.startsWith(mappings)) {
                        Files.deleteIfExists(file);
                    }
                    return FileVisitResult.CONTINUE;
                }

                @Override
                public FileVisitResult postVisitDirectory(Path directory, IOException failure) throws IOException {
                    Path absolute = directory.toAbsolutePath().normalize();
                    if (preserveMappings && (absolute.startsWith(mappings) || absolute.equals(root))) {
                        // Keep mappings and the cache root that contains it.
                        return FileVisitResult.CONTINUE;
                    }
                    Files.deleteIfExists(directory);
                    return FileVisitResult.CONTINUE;
                }
            });
        } catch (Throwable error) {
            AgentLog.warn("could not clean temporary cache directory " + root, error);
        }
    }
}
