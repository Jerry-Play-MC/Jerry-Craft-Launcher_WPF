package com.jerrycraft.skinagent.version;

import com.jerrycraft.skinagent.util.MiniJson;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.List;
import java.util.Map;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * Resolves the vanilla Minecraft release behind a launcher instance id.
 *
 * <p>Examples: {@code 1.21.11-61.2.6} (Forge) and
 * {@code fabric-loader-0.16.14-1.21.11} both resolve to {@code 1.21.11}.
 * The version JSON is preferred when it exposes a parent/base version or a
 * vanilla client/server library; otherwise loader segments are stripped from
 * the instance id.  No hard-coded lookup table of Minecraft releases exists
 * here.</p>
 */
public final class VanillaVersion {
    private static final Pattern LEADING_VERSION = Pattern.compile(
            "^(\\d+\\.\\d+(?:\\.\\d+)?(?:-(?:pre|rc)\\d+)?|\\d{2}w\\d{2}[a-z])(?=$|[-_+. ])",
            Pattern.CASE_INSENSITIVE);
    private static final Pattern ANY_VERSION = Pattern.compile(
            "(?<![A-Za-z0-9.])(\\d+\\.\\d+(?:\\.\\d+)?(?:-(?:pre|rc)\\d+)?|\\d{2}w\\d{2}[a-z])",
            Pattern.CASE_INSENSITIVE);
    private static final Pattern MINECRAFT_LIBRARY = Pattern.compile(
            "^net\\.minecraft:(?:client|server):(.+)$", Pattern.CASE_INSENSITIVE);
    private static final Pattern[] LOADER_SEGMENTS = {
            Pattern.compile("fabric[-_]?loader[-_]?[\\d.]+", Pattern.CASE_INSENSITIVE),
            Pattern.compile("quilt[-_]?loader[-_]?[\\d.]+", Pattern.CASE_INSENSITIVE),
            Pattern.compile("neoforge[-_]?[\\d.]+", Pattern.CASE_INSENSITIVE),
            Pattern.compile("forge[-_]?[\\d.]+", Pattern.CASE_INSENSITIVE),
            Pattern.compile("fabric[-_]?[\\d.]+", Pattern.CASE_INSENSITIVE),
            Pattern.compile("quilt[-_]?[\\d.]+", Pattern.CASE_INSENSITIVE)
    };

    private VanillaVersion() {
    }

    /**
     * Returns the vanilla version (for example {@code 1.21.11}), or null when
     * it cannot be established safely.  Callers must not guess another
     * version's mapping file when this returns null.
     */
    public static String resolve(String instanceId, Path versionDirectory) {
        String fromMetadata = readVersionJson(instanceId, versionDirectory);
        if (fromMetadata != null) {
            return fromMetadata;
        }
        return extractFromVersionName(instanceId);
    }

    private static String readVersionJson(String instanceId, Path versionDirectory) {
        if (versionDirectory == null || !isSafeFileToken(instanceId)) {
            return null;
        }
        Path json = versionDirectory.resolve(instanceId + ".json");
        if (!Files.isRegularFile(json)) {
            return null;
        }
        try {
            Map<String, Object> root = MiniJson.parseObject(
                    new String(Files.readAllBytes(json), StandardCharsets.UTF_8));
            for (String key : new String[]{"inheritsFrom", "minecraftVersion", "clientVersion"}) {
                String normalized = normalize(root.get(key));
                if (normalized != null) {
                    return normalized;
                }
            }
            Object libraries = root.get("libraries");
            if (libraries instanceof List) {
                for (Object item : (List<?>) libraries) {
                    if (!(item instanceof Map)) {
                        continue;
                    }
                    Object name = ((Map<?, ?>) item).get("name");
                    if (!(name instanceof String)) {
                        continue;
                    }
                    Matcher matcher = MINECRAFT_LIBRARY.matcher((String) name);
                    if (matcher.matches()) {
                        String normalized = normalize(matcher.group(1));
                        if (normalized != null) {
                            return normalized;
                        }
                    }
                }
            }
            String fromId = normalize(root.get("id"));
            if (fromId != null) {
                return fromId;
            }
        } catch (Throwable ignored) {
            // A missing/broken version JSON only falls back to parsing the id.
        }
        return null;
    }

    private static String normalize(Object value) {
        if (!(value instanceof String)) {
            return null;
        }
        return extractFromVersionName((String) value);
    }

    /**
     * Extracts the vanilla version from an instance id.  Release-looking ids
     * are accepted at the front, which covers Forge's
     * {@code 1.21.11-61.2.6}.  Loader keywords and their versions are then
     * removed for ids such as {@code fabric-loader-0.16.14-1.21.11}.
     */
    public static String extractFromVersionName(String source) {
        if (source == null) {
            return null;
        }
        String trimmed = source.trim();
        if (trimmed.isEmpty()) {
            return null;
        }
        Matcher leading = LEADING_VERSION.matcher(trimmed);
        if (leading.find()) {
            return leading.group(1);
        }
        String work = trimmed;
        for (Pattern loader : LOADER_SEGMENTS) {
            work = loader.matcher(work).replaceAll("");
        }
        work = work.replaceAll("[-_]{2,}", "-").replaceAll("^[-_ ]+|[-_ ]+$", "");
        Matcher any = ANY_VERSION.matcher(work);
        return any.find() ? any.group(1) : null;
    }

    private static boolean isSafeFileToken(String value) {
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
