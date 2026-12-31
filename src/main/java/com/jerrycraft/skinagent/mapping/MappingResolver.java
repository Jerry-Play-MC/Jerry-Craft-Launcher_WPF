package com.jerrycraft.skinagent.mapping;

import java.util.Optional;

/**
 * The only interface used by refresh code to turn readable names into
 * runtime names.  Deobfuscated versions are an identity resolver; a missing
 * a mapping table is an explicitly unavailable resolver (authlib-only mode).
 */
public final class MappingResolver {
    public enum Mode {
        DEOBFUSCATED,
        PROGUARD,
        AUTH_LIB_ONLY
    }

    private final Mode mode;
    private final ProguardMapping mapping;

    private MappingResolver(Mode mode, ProguardMapping mapping) {
        this.mode = mode;
        this.mapping = mapping;
    }

    public static MappingResolver deobfuscated() {
        return new MappingResolver(Mode.DEOBFUSCATED, null);
    }

    public static MappingResolver proguard(ProguardMapping mapping) {
        return new MappingResolver(Mode.PROGUARD, mapping);
    }

    public static MappingResolver authlibOnly() {
        return new MappingResolver(Mode.AUTH_LIB_ONLY, null);
    }

    public Mode mode() {
        return mode;
    }

    public ProguardMapping mapping() {
        return mapping;
    }

    public boolean canResolveClientClasses() {
        return mode != Mode.AUTH_LIB_ONLY;
    }

    public Optional<String> resolveClass(String readableName) {
        if (mode == Mode.DEOBFUSCATED) {
            return Optional.ofNullable(readableName);
        }
        if (mode == Mode.PROGUARD) {
            return Optional.ofNullable(mapping.obfuscatedClass(readableName));
        }
        return Optional.empty();
    }

    public Optional<String> resolveField(String readableOwner, String readableField) {
        if (mode == Mode.DEOBFUSCATED) {
            return Optional.of(readableField);
        }
        if (mode == Mode.AUTH_LIB_ONLY) {
            return Optional.empty();
        }
        ProguardMapping.ClassMapping owner = mapping.readable(readableOwner);
        return owner == null ? Optional.<String>empty() : Optional.ofNullable(owner.fieldToObfuscated(readableField));
    }

    public Optional<String> resolveMethod(String readableOwner, String readableMethod) {
        if (mode == Mode.DEOBFUSCATED) {
            return Optional.of(readableMethod);
        }
        if (mode == Mode.AUTH_LIB_ONLY) {
            return Optional.empty();
        }
        ProguardMapping.ClassMapping owner = mapping.readable(readableOwner);
        return owner == null ? Optional.<String>empty() : Optional.ofNullable(owner.methodToObfuscated(readableMethod));
    }

    public String describe() {
        switch (mode) {
            case DEOBFUSCATED:
                return "deobfuscated (identity names, no mapping table)";
            case PROGUARD:
                return "ProGuard mapping loaded: " + mapping.classCount() + " classes, "
                        + mapping.methodCount() + " methods, " + mapping.fieldCount() + " fields";
            default:
                return "authlib-only (client mapping unavailable)";
        }
    }
}
