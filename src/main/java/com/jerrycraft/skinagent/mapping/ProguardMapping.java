package com.jerrycraft.skinagent.mapping;

import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.ArrayList;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;

/**
 * Version-agnostic parser for ProGuard-style mappings (the Mojang
 * {@code client.txt} format): readable names on the left, obfuscated names on
 * the right.  Both directions are indexed.  This class contains no knowledge
 * of Minecraft versions and never contains a hard-coded obfuscated name.
 */
public final class ProguardMapping {
    private final Map<String, ClassMapping> byReadable = new LinkedHashMap<String, ClassMapping>();
    private final Map<String, ClassMapping> byObfuscated = new LinkedHashMap<String, ClassMapping>();
    private int methodCount;
    private int fieldCount;

    private ProguardMapping() {
    }

    public static ProguardMapping parse(Path file) throws IOException {
        return parseLines(Files.readAllLines(file, StandardCharsets.UTF_8));
    }

    public static ProguardMapping parseLines(Iterable<String> lines) {
        ProguardMapping mapping = new ProguardMapping();
        ClassMapping current = null;
        for (String rawLine : lines) {
            if (rawLine == null) {
                continue;
            }
            String line = rawLine;
            int comment = line.indexOf('#');
            if (comment >= 0) {
                line = line.substring(0, comment);
            }
            line = line.trim();
            if (line.isEmpty()) {
                continue;
            }
            int arrow = line.indexOf(" -> ");
            if (arrow < 0) {
                continue;
            }
            String left = line.substring(0, arrow).trim();
            String right = line.substring(arrow + 4).trim();
            if (right.endsWith(":")) {
                String mapped = right.substring(0, right.length() - 1).trim();
                if (left.isEmpty() || mapped.isEmpty()) {
                    current = null;
                    continue;
                }
                current = mapping.byReadable.get(left);
                if (current == null) {
                    current = new ClassMapping(left, mapped);
                    mapping.byReadable.put(left, current);
                    if (!mapping.byObfuscated.containsKey(mapped)) {
                        mapping.byObfuscated.put(mapped, current);
                    }
                }
                continue;
            }
            if (current == null) {
                continue;
            }
            boolean method = left.indexOf('(') >= 0;
            String readableName = memberName(left, method);
            String obfuscatedName = memberName(right, method);
            if (readableName == null || obfuscatedName == null) {
                continue;
            }
            if (method) {
                if (current.methodsReadable.put(readableName, obfuscatedName) == null) {
                    mapping.methodCount++;
                }
                if (!current.methodsObfuscated.containsKey(obfuscatedName)) {
                    current.methodsObfuscated.put(obfuscatedName, readableName);
                }
            } else {
                if (current.fieldsReadable.put(readableName, obfuscatedName) == null) {
                    mapping.fieldCount++;
                }
                if (!current.fieldsObfuscated.containsKey(obfuscatedName)) {
                    current.fieldsObfuscated.put(obfuscatedName, readableName);
                }
            }
        }
        return mapping;
    }

    private static String memberName(String side, boolean method) {
        String text = side.trim();
        if (text.isEmpty()) {
            return null;
        }
        if (method) {
            int paren = text.indexOf('(');
            if (paren > 0) {
                text = text.substring(0, paren).trim();
            }
        }
        String[] tokens = text.split("\\s+");
        if (tokens.length == 0) {
            return null;
        }
        String name = tokens[tokens.length - 1].trim();
        return name.isEmpty() ? null : name;
    }

    public ClassMapping readable(String readableName) {
        return byReadable.get(readableName);
    }

    public ClassMapping obfuscated(String obfuscatedName) {
        return byObfuscated.get(obfuscatedName);
    }

    public String obfuscatedClass(String readableName) {
        ClassMapping mapping = byReadable.get(readableName);
        return mapping == null ? null : mapping.obfuscatedName;
    }

    public String readableClass(String obfuscatedName) {
        ClassMapping mapping = byObfuscated.get(obfuscatedName);
        return mapping == null ? null : mapping.readableName;
    }

    public int classCount() {
        return byReadable.size();
    }

    public int methodCount() {
        return methodCount;
    }

    public int fieldCount() {
        return fieldCount;
    }

    /** A bidirectional class member index. */
    public static final class ClassMapping {
        private final String readableName;
        private final String obfuscatedName;
        private final Map<String, String> fieldsReadable = new LinkedHashMap<String, String>();
        private final Map<String, String> fieldsObfuscated = new LinkedHashMap<String, String>();
        private final Map<String, String> methodsReadable = new LinkedHashMap<String, String>();
        private final Map<String, String> methodsObfuscated = new LinkedHashMap<String, String>();

        private ClassMapping(String readableName, String obfuscatedName) {
            this.readableName = readableName;
            this.obfuscatedName = obfuscatedName;
        }

        public String readableName() {
            return readableName;
        }

        public String obfuscatedName() {
            return obfuscatedName;
        }

        public String fieldToObfuscated(String readableMember) {
            return fieldsReadable.get(readableMember);
        }

        public String fieldToReadable(String obfuscatedMember) {
            return fieldsObfuscated.get(obfuscatedMember);
        }

        public String methodToObfuscated(String readableMember) {
            return methodsReadable.get(readableMember);
        }

        public String methodToReadable(String obfuscatedMember) {
            return methodsObfuscated.get(obfuscatedMember);
        }
    }

    /** Small helper for tests and diagnostics. */
    public List<String> readableClassNames() {
        return new ArrayList<String>(byReadable.keySet());
    }
}
