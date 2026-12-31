package com.jerrycraft.skinagent.version;

import java.util.regex.Matcher;
import java.util.regex.Pattern;

/**
 * 26.1 is the first Minecraft release line that ships unobfuscated.
 * This is the only place in the agent that knows that number.
 */
public final class DeobfuscationPolicy {
    private static final Pattern VERSION_TOKEN = Pattern.compile("(?<![0-9.])(\\d+)\\.(\\d+)(?:\\.(\\d+))?");
    private static final int FIRST_DEOBFUSCATED_MAJOR = 26;
    private static final int FIRST_DEOBFUSCATED_MINOR = 1;

    private DeobfuscationPolicy() {
    }

    public static boolean isDeobfuscated(String versionId) {
        int[] parsed = releaseNumbers(versionId);
        if (parsed == null) {
            return false;
        }
        int major = parsed[0];
        int minor = parsed[1];
        return major > FIRST_DEOBFUSCATED_MAJOR
                || (major == FIRST_DEOBFUSCATED_MAJOR && minor >= FIRST_DEOBFUSCATED_MINOR);
    }

    /**
     * Returns {major, minor, patch} for a release-looking id.  Loader suffixes
     * such as "26.2-forge-65.1.1" still yield 26.2: the first dotted number
     * wins.  Snapshot ids (for example 26w45a) yield null and are treated as
     * obfuscated unless a release-shaped number is present.
     */
    public static int[] releaseNumbers(String versionId) {
        if (versionId == null) {
            return null;
        }
        Matcher matcher = VERSION_TOKEN.matcher(versionId);
        if (!matcher.find()) {
            return null;
        }
        try {
            int major = Integer.parseInt(matcher.group(1));
            int minor = Integer.parseInt(matcher.group(2));
            int patch = matcher.group(3) == null ? 0 : Integer.parseInt(matcher.group(3));
            return new int[]{major, minor, patch};
        } catch (NumberFormatException e) {
            return null;
        }
    }
}
