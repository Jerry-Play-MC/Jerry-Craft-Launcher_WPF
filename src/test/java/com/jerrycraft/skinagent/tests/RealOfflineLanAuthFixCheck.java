package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.transform.AuthlibTransformer;

import java.io.File;
import java.lang.reflect.Field;
import java.lang.reflect.Method;
import java.net.URL;

/**
 * Manual check against the real authlib 1.5.25 JAR from Minecraft 1.12.2.
 * The enabled transformer must add exactly two entry hooks and both transformed
 * methods must return before touching their original network code.  The
 * disabled original methods are not invoked because they would attempt real
 * HTTP requests.
 *
 * <pre>
 * java -cp build/classes;build/test-classes;lib/asm-9.9.jar \
 *      com.jerrycraft.skinagent.tests.RealOfflineLanAuthFixCheck \
 *      authlib-1.5.25.jar [dependency jars...]
 * </pre>
 */
public final class RealOfflineLanAuthFixCheck {
    private static final String SESSION_SERVICE =
            "com.mojang.authlib.yggdrasil.YggdrasilMinecraftSessionService";

    private RealOfflineLanAuthFixCheck() {
    }

    public static void main(String[] args) throws Exception {
        if (args.length < 1) {
            System.out.println("usage: RealOfflineLanAuthFixCheck <authlib-1.5.25.jar> [dependency jars...]");
            System.exit(2);
        }
        URL[] urls = new URL[args.length];
        for (int i = 0; i < args.length; i++) {
            urls[i] = new File(args[i]).toURI().toURL();
        }

        AuthlibTransformer original = new AuthlibTransformer();
        Class<?> originalClass = new RealTransformingClassLoader(urls, original)
                .loadClass(SESSION_SERVICE);
        if (originalClass == null) {
            throw new AssertionError("could not load the original session service");
        }

        AuthlibTransformer fixed = new AuthlibTransformer(false, true);
        RealTransformingClassLoader loader = new RealTransformingClassLoader(urls, fixed);
        Class<?> fixedClass = loader.loadClass(SESSION_SERVICE);
        int addedHooks = fixed.hookedMethods() - original.hookedMethods();
        if (addedHooks != 2) {
            throw new AssertionError("expected exactly two added session hooks but got " + addedHooks);
        }

        Class<?> unsafeClass = Class.forName("sun.misc.Unsafe");
        Field unsafeField = unsafeClass.getDeclaredField("theUnsafe");
        unsafeField.setAccessible(true);
        Object unsafe = unsafeField.get(null);
        Object instance = unsafeClass.getMethod("allocateInstance", Class.class).invoke(unsafe, fixedClass);
        Class<?> profileClass = loader.loadClass("com.mojang.authlib.GameProfile");
        Object profile = profileClass.getConstructor(java.util.UUID.class, String.class)
                .newInstance(java.util.UUID.randomUUID(), "TestBot_12345");

        Method joinServer = fixedClass.getMethod(
                "joinServer", profileClass, String.class, String.class);
        joinServer.invoke(instance, profile, "0", "server-id");

        Method hasJoinedServer = fixedClass.getMethod(
                "hasJoinedServer", profileClass, String.class, java.net.InetAddress.class);
        Object verification = hasJoinedServer.invoke(instance, profile, "server-id", null);
        if (verification != null) {
            throw new AssertionError("host verification must return null, not a forged profile");
        }
        System.out.println("[PASS] real authlib 1.5.25 offline LAN auth fast-fallback: "
                + "joinServer returned locally; hasJoinedServer returned null; addedHooks=" + addedHooks
                + ", totalHooks=" + fixed.hookedMethods());
    }
}
