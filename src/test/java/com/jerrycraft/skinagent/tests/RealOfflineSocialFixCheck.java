package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.transform.AuthlibTransformer;

import java.io.File;
import java.lang.reflect.Field;
import java.net.URL;

/**
 * Manual check against a real authlib 2.1.28 JAR (the generation shipped by
 * Minecraft 1.16.4/1.16.5).  It verifies that the transformed real social
 * service returns the normal offline privilege values only when the fix is
 * enabled.
 *
 * <pre>
 * java -cp build/classes;build/test-classes;lib/asm-9.9.jar \
 *      com.jerrycraft.skinagent.tests.RealOfflineSocialFixCheck \
 *      authlib-2.1.28.jar
 * </pre>
 */
public final class RealOfflineSocialFixCheck {
    private RealOfflineSocialFixCheck() {
    }

    public static void main(String[] args) throws Exception {
        if (args.length != 1) {
            System.out.println("usage: RealOfflineSocialFixCheck <authlib-2.1.28.jar>");
            System.exit(2);
        }
        URL[] urls = {new File(args[0]).toURI().toURL()};
        probe(false, urls);
        probe(true, urls);
        System.out.println("[PASS] real authlib 2.1.28 offline social-interactions fix");
    }

    private static void probe(boolean fix, URL[] urls) throws Exception {
        AuthlibTransformer transformer = new AuthlibTransformer(fix);
        RealTransformingClassLoader loader = new RealTransformingClassLoader(urls, transformer);
        Class<?> service = loader.loadClass(
                "com.mojang.authlib.yggdrasil.YggdrasilSocialInteractionsService");

        // The constructor performs the network privilege lookup we are fixing;
        // an instance with default boolean fields is enough to call the getters.
        Class<?> unsafeClass = Class.forName("sun.misc.Unsafe");
        Field unsafeField = unsafeClass.getDeclaredField("theUnsafe");
        unsafeField.setAccessible(true);
        Object unsafe = unsafeField.get(null);
        Object instance = unsafeClass.getMethod("allocateInstance", Class.class).invoke(unsafe, service);

        boolean servers = (Boolean) service.getMethod("serversAllowed").invoke(instance);
        boolean realms = (Boolean) service.getMethod("realmsAllowed").invoke(instance);
        boolean chat = (Boolean) service.getMethod("chatAllowed").invoke(instance);
        System.out.println("fix=" + fix + " serversAllowed=" + servers + " realmsAllowed=" + realms
                + " chatAllowed=" + chat + " hookedClasses=" + transformer.hookedClasses()
                + " hookedMethods=" + transformer.hookedMethods());
        if (fix) {
            if (!servers || !realms || !chat) {
                throw new AssertionError("offline fix did not enable all three privileges");
            }
        } else if (servers || realms || chat) {
            throw new AssertionError("social getters changed without enabling the fix");
        }
    }
}
