package com.jerrycraft.skinagent.version;

import java.io.File;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Derives the Minecraft version from the launch command line and classpath.
 * No table of Minecraft versions exists here: only path syntax and the
 * 26.1 deobfuscation boundary (in {@link DeobfuscationPolicy}).
 */
public final class VersionProbe {
    private VersionProbe() {
    }

    public static GameVersion probe(List<String> arguments, String classpath) {
        Map<String, String> options = parseOptions(arguments);
        String argumentVersion = clean(options.get("--version"));
        String assetIndex = clean(options.get("--assetIndex"));
        String gameDirArgument = clean(options.get("--gameDir"));

        List<ClasspathCandidate> candidates = scanClasspath(classpath);
        String id = argumentVersion;
        String source = id != null ? "--version" : null;
        Path versionDir = null;

        if (id != null) {
            versionDir = locateVersionDirectory(id, classpath, gameDirArgument);
        } else if (!candidates.isEmpty()) {
            ClasspathCandidate candidate = candidates.get(0);
            id = candidate.id;
            source = "classpath";
            versionDir = Files.isDirectory(candidate.directory) ? candidate.directory : null;
        } else if (assetIndex != null) {
            id = assetIndex;
            source = "--assetIndex";
            versionDir = locateVersionDirectory(id, classpath, gameDirArgument);
        }

        if (id == null) {
            id = "unknown";
            source = "unknown";
        }

        if (versionDir == null && argumentVersion == null && !candidates.isEmpty()) {
            versionDir = Files.isDirectory(candidates.get(0).directory) ? candidates.get(0).directory : null;
        }

        boolean deobfuscated = DeobfuscationPolicy.isDeobfuscated(id);
        boolean labyMod = id.toLowerCase().contains("labymod");
        if (!labyMod) {
            for (String entry : splitClasspath(classpath)) {
                if (entry.toLowerCase().contains("labymod")) {
                    labyMod = true;
                    break;
                }
            }
        }
        if (!labyMod && versionDir != null
                && versionDir.toString().toLowerCase().contains("labymod")) {
            labyMod = true;
        }

        String vanillaVersion = VanillaVersion.resolve(id, versionDir);
        return new GameVersion(id, source, versionDir, vanillaVersion, deobfuscated, labyMod);
    }

    /** Splits a command-line-looking string, honouring double quotes. */
    public static List<String> tokenizeCommandLine(String commandLine) {
        List<String> tokens = new ArrayList<String>();
        if (commandLine == null || commandLine.isEmpty()) {
            return tokens;
        }
        StringBuilder current = new StringBuilder();
        boolean quoted = false;
        boolean hasToken = false;
        for (int i = 0; i < commandLine.length(); i++) {
            char c = commandLine.charAt(i);
            if (c == '"') {
                quoted = !quoted;
                hasToken = true;
            } else if (Character.isWhitespace(c) && !quoted) {
                if (hasToken) {
                    tokens.add(current.toString());
                    current.setLength(0);
                    hasToken = false;
                }
            } else {
                current.append(c);
                hasToken = true;
            }
        }
        if (hasToken) {
            tokens.add(current.toString());
        }
        return tokens;
    }

    public static Map<String, String> parseOptions(List<String> arguments) {
        Map<String, String> options = new LinkedHashMap<String, String>();
        if (arguments == null) {
            return options;
        }
        String[] interesting = {
                "--version", "--assetIndex", "--gameDir", "--username", "--accessToken", "--session", "--userType"
        };
        for (int i = 0; i < arguments.size(); i++) {
            String token = arguments.get(i);
            if (token == null) {
                continue;
            }
            for (String key : interesting) {
                if (token.equals(key)) {
                    if (i + 1 < arguments.size()) {
                        options.put(key, stripQuotes(arguments.get(i + 1)));
                        i++;
                    }
                    break;
                }
                if (token.startsWith(key + "=")) {
                    options.put(key, stripQuotes(token.substring(key.length() + 1)));
                    break;
                }
            }
        }
        return options;
    }

    private static List<ClasspathCandidate> scanClasspath(String classpath) {
        List<ClasspathCandidate> candidates = new ArrayList<ClasspathCandidate>();
        for (String entry : splitClasspath(classpath)) {
            try {
                Path path = Paths.get(entry).toAbsolutePath().normalize();
                int count = path.getNameCount();
                for (int i = 0; i < count - 1; i++) {
                    if ("versions".equals(path.getName(i).toString())) {
                        String id = path.getName(i + 1).toString();
                        Path dir = path.getRoot() == null
                                ? path.subpath(0, i + 2)
                                : path.getRoot().resolve(path.subpath(0, i + 2));
                        if (!id.isEmpty() && !"versions".equals(id)) {
                            candidates.add(new ClasspathCandidate(id, dir));
                        }
                        break;
                    }
                }
            } catch (RuntimeException ignored) {
                // Malformed or wildcard classpath entries simply do not help probing.
            }
        }
        return candidates;
    }

    private static Path locateVersionDirectory(String id, String classpath, String gameDir) {
        for (String entry : splitClasspath(classpath)) {
            try {
                Path path = Paths.get(entry).toAbsolutePath().normalize();
                int count = path.getNameCount();
                for (int i = 0; i < count - 2; i++) {
                    if ("versions".equals(path.getName(i).toString())
                            && id.equals(path.getName(i + 1).toString())) {
                        Path dir = path.getRoot() == null
                                ? path.subpath(0, i + 2)
                                : path.getRoot().resolve(path.subpath(0, i + 2));
                        if (Files.isDirectory(dir)) {
                            return dir;
                        }
                    }
                }
            } catch (RuntimeException ignored) {
                // Ignore unparseable classpath entries.
            }
        }
        if (gameDir != null) {
            try {
                Path game = Paths.get(gameDir);
                // Some isolated launchers pass the version directory itself as
                // --gameDir (e.g. ...\versions\1.21.11-61.2.6).
                if (Files.isDirectory(game) && id.equals(game.getFileName().toString())) {
                    return game.toAbsolutePath().normalize();
                }
                Path dir = game.resolve("versions").resolve(id);
                if (Files.isDirectory(dir)) {
                    return dir.toAbsolutePath().normalize();
                }
            } catch (RuntimeException ignored) {
                // Invalid --gameDir value.
            }
        }
        return null;
    }

    private static List<String> splitClasspath(String classpath) {
        List<String> result = new ArrayList<String>();
        if (classpath == null || classpath.isEmpty()) {
            return result;
        }
        for (String entry : classpath.split(java.util.regex.Pattern.quote(File.pathSeparator))) {
            if (!entry.isEmpty()) {
                result.add(entry);
            }
        }
        return result;
    }

    private static String stripQuotes(String value) {
        if (value == null) {
            return null;
        }
        String trimmed = value.trim();
        if (trimmed.length() >= 2 && trimmed.startsWith("\"") && trimmed.endsWith("\"")) {
            return trimmed.substring(1, trimmed.length() - 1);
        }
        return trimmed;
    }

    private static String clean(String value) {
        if (value == null) {
            return null;
        }
        String trimmed = value.trim();
        return trimmed.isEmpty() ? null : trimmed;
    }

    private static final class ClasspathCandidate {
        private final String id;
        private final Path directory;

        private ClasspathCandidate(String id, Path directory) {
            this.id = id;
            this.directory = directory;
        }
    }
}
