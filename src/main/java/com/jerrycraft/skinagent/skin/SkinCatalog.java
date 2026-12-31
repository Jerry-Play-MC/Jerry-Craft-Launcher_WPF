package com.jerrycraft.skinagent.skin;

import com.jerrycraft.skinagent.util.AgentLog;

import java.io.IOException;
import java.io.Reader;
import java.io.Writer;
import java.nio.charset.StandardCharsets;
import java.nio.file.AtomicMoveNotSupportedException;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardCopyOption;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.Properties;
import java.util.concurrent.CopyOnWriteArrayList;

/**
 * Content-addressed local skin/cape store plus the username -> hash catalog
 * that authlib injection consults.
 *
 * <p>Blobs are stored as {@code <root>/skins/<sha256>.png} and
 * {@code <root>/capes/<sha256>.png}.  The human-readable catalog lives in
 * {@code <root>/catalog.properties} with keys such as {@code skin.Steve}.
 * Changing a skin creates a new blob and changes the hash in the URL, so the
 * game can never serve a stale texture from its HTTP cache.</p>
 */
public final class SkinCatalog {
    public interface Listener {
        void onAssetUpdated(AssetKind kind, String username, String hash);
    }

    private final Path root;
    private final Path catalogFile;
    private final Object lock = new Object();
    private final Map<String, String> skinHashes = new LinkedHashMap<String, String>();
    private final Map<String, String> capeHashes = new LinkedHashMap<String, String>();
    private final List<Listener> listeners = new CopyOnWriteArrayList<Listener>();
    private long catalogLastModified = -1L;
    private long catalogLastSize = -1L;

    public SkinCatalog(Path root) throws IOException {
        this.root = root.toAbsolutePath().normalize();
        this.catalogFile = this.root.resolve("catalog.properties");
        Files.createDirectories(this.root);
        loadCatalog();
    }

    public Path root() {
        return root;
    }

    public Path blobPath(AssetKind kind, String hash) {
        HashUtil.requireSha256Hex(hash);
        return root.resolve(kind.directoryName()).resolve(hash + ".png");
    }

    public boolean hasBlob(AssetKind kind, String hash) {
        return HashUtil.isSha256Hex(hash) && Files.isRegularFile(blobPath(kind, hash));
    }

    /** Returns a copy of username -> hash for assets whose blobs are present. */
    public Map<String, String> digest(AssetKind kind) {
        synchronized (lock) {
            refreshFromDiskIfChangedLocked();
            Map<String, String> source = hashes(kind);
            Map<String, String> result = new LinkedHashMap<String, String>();
            for (Map.Entry<String, String> entry : source.entrySet()) {
                if (hasBlob(kind, entry.getValue())) {
                    result.put(entry.getKey(), entry.getValue());
                }
            }
            return result;
        }
    }

    public String hashFor(AssetKind kind, String username) {
        if (username == null) {
            return null;
        }
        synchronized (lock) {
            refreshFromDiskIfChangedLocked();
            return hashes(kind).get(username);
        }
    }

    public Map<String, String> snapshot(AssetKind kind) {
        synchronized (lock) {
            refreshFromDiskIfChangedLocked();
            return new LinkedHashMap<String, String>(hashes(kind));
        }
    }

    /**
     * Imports a local PNG and binds it to a username.  The blob name is
     * derived from the content, never supplied by the caller.
     */
    public String importAsset(AssetKind kind, String username, byte[] png) throws IOException {
        requireUsername(username);
        validatePng(kind, png);
        String hash = HashUtil.sha256Hex(png);
        boolean changed = store(kind, username, hash, png);
        if (changed) {
            fireUpdated(kind, username, hash);
        }
        return hash;
    }

    /**
     * Stores an asset pulled from a peer.  The peer's claimed hash must match
     * the received bytes, otherwise nothing is written or re-bound.
     */
    public String applyRemote(AssetKind kind, String username, String expectedHash, byte[] png) throws IOException {
        requireUsername(username);
        HashUtil.requireSha256Hex(expectedHash);
        String actual = HashUtil.sha256Hex(png);
        if (!expectedHash.equals(actual)) {
            throw new IOException("hash mismatch for " + kind.wireName() + " from peer: expected "
                    + expectedHash + " but content hashed to " + actual);
        }
        validatePng(kind, png);
        boolean changed = store(kind, username, expectedHash, png);
        if (changed) {
            fireUpdated(kind, username, expectedHash);
        }
        return actual;
    }

    /** Returns null when the blob is absent. */
    public byte[] readBlob(AssetKind kind, String hash) throws IOException {
        if (!HashUtil.isSha256Hex(hash)) {
            return null;
        }
        Path path = blobPath(kind, hash);
        if (!Files.isRegularFile(path)) {
            return null;
        }
        return Files.readAllBytes(path);
    }

    public void addListener(Listener listener) {
        if (listener != null) {
            listeners.add(listener);
        }
    }

    public void removeListener(Listener listener) {
        listeners.remove(listener);
    }

    /**
     * @return true when the catalog mapping or the blob changed.
     */
    private boolean store(AssetKind kind, String username, String hash, byte[] png) throws IOException {
        synchronized (lock) {
            // Two game instances on one machine share the default cache dir.
            // Merge their latest catalog writes before changing it, otherwise
            // the earlier process silently overwrites the later one's entry.
            loadCatalogLocked(false);
            Path blob = blobPath(kind, hash);
            boolean blobChanged = false;
            if (!Files.isRegularFile(blob) || !hash.equals(HashUtil.sha256Hex(Files.readAllBytes(blob)))) {
                writeAtomically(blob, png);
                blobChanged = true;
            }
            Map<String, String> hashes = hashes(kind);
            String previous = hashes.get(username);
            boolean mappingChanged = !hash.equals(previous);
            if (mappingChanged) {
                hashes.put(username, hash);
                persistCatalogLocked();
            }
            if (blobChanged || mappingChanged) {
                AgentLog.debug("catalog updated: %s %s -> %s", kind.wireName(), username, hash);
            }
            return blobChanged || mappingChanged;
        }
    }

    private void fireUpdated(AssetKind kind, String username, String hash) {
        for (Listener listener : listeners) {
            try {
                listener.onAssetUpdated(kind, username, hash);
            } catch (Throwable error) {
                AgentLog.warn("catalog listener failed for " + kind.wireName() + " " + username, error);
            }
        }
    }

    private Map<String, String> hashes(AssetKind kind) {
        return kind == AssetKind.SKIN ? skinHashes : capeHashes;
    }

    private static void requireUsername(String username) {
        if (username == null || username.isEmpty() || username.length() > 64
                || username.indexOf('\n') >= 0 || username.indexOf('\r') >= 0) {
            throw new IllegalArgumentException("invalid username for catalog: " + username);
        }
    }

    private static void validatePng(AssetKind kind, byte[] png) {
        if (png == null || png.length == 0) {
            throw new SkinFormatException("empty PNG data");
        }
        if (kind == AssetKind.SKIN) {
            PngSkinInspector.detectModel(png); // also decodes and validates dimensions
        } else {
            PngSkinInspector.decode(png);
        }
    }

    private void loadCatalog() throws IOException {
        synchronized (lock) {
            loadCatalogLocked(true);
        }
    }

    /**
     * Refreshes the in-memory username map when another process sharing this
     * cache directory wrote catalog.properties after we last read it.  Entries
     * are merged (never dropped), so two concurrently starting instances keep
     * each other's usernames.  Blobs are content-addressed and already on disk.
     */
    private void refreshFromDiskIfChangedLocked() {
        try {
            loadCatalogLocked(false);
        } catch (IOException error) {
            AgentLog.debug("could not refresh catalog from disk: " + error);
        }
    }

    private void loadCatalogLocked(boolean initial) throws IOException {
        if (!Files.isRegularFile(catalogFile)) {
            return;
        }
        long modified = Files.getLastModifiedTime(catalogFile).toMillis();
        long size = Files.size(catalogFile);
        if (!initial && modified == catalogLastModified && size == catalogLastSize) {
            return;
        }
        Properties properties = new Properties();
        try (Reader reader = Files.newBufferedReader(catalogFile, StandardCharsets.UTF_8)) {
            properties.load(reader);
        }
        int entries = 0;
        for (String key : properties.stringPropertyNames()) {
            String value = properties.getProperty(key, "").trim().toLowerCase();
            if (!HashUtil.isSha256Hex(value)) {
                AgentLog.warn("ignoring catalog entry with invalid hash: " + key);
                continue;
            }
            if (key.startsWith("skin.") && key.length() > "skin.".length()) {
                String username = key.substring("skin.".length());
                if (Files.isRegularFile(blobPath(AssetKind.SKIN, value))) {
                    skinHashes.put(username, value);
                    entries++;
                } else {
                    AgentLog.warn("catalog references missing skin blob for " + username);
                }
            } else if (key.startsWith("cape.") && key.length() > "cape.".length()) {
                String username = key.substring("cape.".length());
                if (Files.isRegularFile(blobPath(AssetKind.CAPE, value))) {
                    capeHashes.put(username, value);
                    entries++;
                } else {
                    AgentLog.warn("catalog references missing cape blob for " + username);
                }
            }
        }
        catalogLastModified = modified;
        catalogLastSize = size;
        if (!initial) {
            AgentLog.debug("catalog refreshed from disk (%d entries)", entries);
        }
    }

    private void persistCatalogLocked() throws IOException {
        Properties properties = new Properties();
        for (Map.Entry<String, String> entry : skinHashes.entrySet()) {
            properties.setProperty("skin." + entry.getKey(), entry.getValue());
        }
        for (Map.Entry<String, String> entry : capeHashes.entrySet()) {
            properties.setProperty("cape." + entry.getKey(), entry.getValue());
        }
        Path temp = Files.createTempFile(root, "catalog-", ".tmp");
        try {
            try (Writer writer = Files.newBufferedWriter(temp, StandardCharsets.UTF_8)) {
                properties.store(writer, "Jerry Craft skin agent catalog");
            }
            moveReplace(temp, catalogFile);
            catalogLastModified = Files.getLastModifiedTime(catalogFile).toMillis();
            catalogLastSize = Files.size(catalogFile);
        } finally {
            Files.deleteIfExists(temp);
        }
    }

    private void writeAtomically(Path target, byte[] bytes) throws IOException {
        Files.createDirectories(target.getParent());
        Path temp = Files.createTempFile(target.getParent(), ".blob-", ".tmp");
        try {
            Files.write(temp, bytes);
            moveReplace(temp, target);
        } finally {
            Files.deleteIfExists(temp);
        }
    }

    private static void moveReplace(Path source, Path target) throws IOException {
        try {
            Files.move(source, target, StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE);
        } catch (AtomicMoveNotSupportedException e) {
            Files.move(source, target, StandardCopyOption.REPLACE_EXISTING);
        }
    }

    /** Usernames currently bound to an asset kind, mainly for diagnostics. */
    public List<String> usernames(AssetKind kind) {
        synchronized (lock) {
            refreshFromDiskIfChangedLocked();
            return new ArrayList<String>(hashes(kind).keySet());
        }
    }
}
