package com.jerrycraft.skinagent.skin;

import java.security.MessageDigest;
import java.security.NoSuchAlgorithmException;

import java.util.regex.Pattern;

public final class HashUtil {
    private static final char[] HEX = "0123456789abcdef".toCharArray();
    private static final Pattern SHA256 = Pattern.compile("[0-9a-f]{64}");

    private HashUtil() {
    }

    public static String sha256Hex(byte[] data) {
        try {
            MessageDigest digest = MessageDigest.getInstance("SHA-256");
            return hex(digest.digest(data));
        } catch (NoSuchAlgorithmException e) {
            throw new IllegalStateException("SHA-256 is required by every Java runtime", e);
        }
    }

    public static String hex(byte[] bytes) {
        char[] chars = new char[bytes.length * 2];
        for (int i = 0; i < bytes.length; i++) {
            int value = bytes[i] & 0xff;
            chars[i * 2] = HEX[value >>> 4];
            chars[i * 2 + 1] = HEX[value & 0x0f];
        }
        return new String(chars);
    }

    public static boolean isSha256Hex(String value) {
        return value != null && SHA256.matcher(value).matches();
    }

    public static String requireSha256Hex(String value) {
        if (!isSha256Hex(value)) {
            throw new IllegalArgumentException("not a lowercase SHA-256 hex digest: " + value);
        }
        return value;
    }
}
