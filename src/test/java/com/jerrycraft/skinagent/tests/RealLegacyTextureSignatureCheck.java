package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.agent.AgentConfig;
import com.jerrycraft.skinagent.agent.AgentContext;
import com.jerrycraft.skinagent.hook.AuthlibHooks;
import com.jerrycraft.skinagent.http.LocalSkinHttpServer;
import com.jerrycraft.skinagent.mapping.MappingResolver;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.transform.AuthlibTransformer;
import com.jerrycraft.skinagent.version.GameVersion;

import java.io.File;
import java.lang.reflect.Field;
import java.lang.reflect.InvocationTargetException;
import java.lang.reflect.Method;
import java.net.URL;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Base64;

/**
 * Manual check for the old-generation secure texture path used by Minecraft
 * 1.19–1.20.2 (authlib 3.5.41–5.0.47).  Requires JDK 17+ and an authlib JAR
 * plus its runtime dependencies.
 *
 * <pre>
 * java -cp build/classes;build/test-classes;lib/asm-9.9.jar \
 *      com.jerrycraft.skinagent.tests.RealLegacyTextureSignatureCheck \
 *      authlib-4.0.43.jar guava.jar gson.jar commons-lang3.jar slf4j-api.jar ...
 * </pre>
 */
public final class RealLegacyTextureSignatureCheck {
    private RealLegacyTextureSignatureCheck() {
    }

    public static void main(String[] args) throws Exception {
        if (args.length < 2) {
            System.out.println("usage: RealLegacyTextureSignatureCheck <authlib.jar> <dependency.jar>...");
            System.exit(2);
        }
        URL[] urls = new URL[args.length];
        for (int i = 0; i < args.length; i++) {
            urls[i] = new File(args[i]).toURI().toURL();
        }

        Path dir = Files.createTempDirectory("skin-agent-real-legacy-signature-");
        LocalSkinHttpServer http = null;
        AgentContext context = null;
        try {
            SkinCatalog catalog = new SkinCatalog(dir);
            String hash = catalog.importAsset(AssetKind.SKIN, "Steve", TestSupport.classicSkin(0x336699));
            http = LocalSkinHttpServer.start(catalog, 0);
            context = new AgentContext(AgentConfig.defaults().cacheDir(dir).syncEnabled(false),
                    new GameVersion("1.19.2", "test", null, "1.19.2", false, false),
                    MappingResolver.authlibOnly(), catalog, http);
            AuthlibHooks.clearTrackedProfiles();
            AgentContext.install(context);

            AuthlibTransformer transformer = new AuthlibTransformer();
            RealTransformingClassLoader loader = new RealTransformingClassLoader(urls, transformer);
            Class<?> propertyClass = loader.loadClass("com.mojang.authlib.properties.Property");
            Class<?> serviceClass = loader.loadClass(
                    "com.mojang.authlib.yggdrasil.YggdrasilMinecraftSessionService");
            Method secure = serviceClass.getMethod("getSecurePropertyValue", propertyClass);
            Object service = allocate(serviceClass);

            String localJson = "{\"textures\":{\"SKIN\":{\"url\":\""
                    + http.assetUrl(AssetKind.SKIN, hash) + "\"}}}";
            String localValue = Base64.getEncoder().encodeToString(localJson.getBytes(StandardCharsets.UTF_8));
            Object localProperty = propertyClass.getConstructor(String.class, String.class)
                    .newInstance("textures", localValue);
            String accepted = (String) secure.invoke(service, localProperty);
            if (!localValue.equals(accepted)) {
                throw new AssertionError("local unsigned textures property was not accepted");
            }
            System.out.println("localUnsignedAccepted=true hookedMethods=" + transformer.hookedMethods());

            String externalJson = "{\"textures\":{\"SKIN\":{\"url\":"
                    + "\"https://textures.minecraft.net/texture/abc\"}}}";
            String externalValue = Base64.getEncoder().encodeToString(
                    externalJson.getBytes(StandardCharsets.UTF_8));
            Object externalProperty = propertyClass.getConstructor(String.class, String.class)
                    .newInstance("textures", externalValue);
            boolean rejected = false;
            try {
                secure.invoke(service, externalProperty);
            } catch (InvocationTargetException error) {
                rejected = error.getCause().getClass().getName().contains("InsecurePublicKeyException");
            }
            if (!rejected) {
                throw new AssertionError("unsigned external textures property was not rejected");
            }
            System.out.println("unsignedExternalRejected=true");
            System.out.println("[PASS] real old-generation secure textures signature bypass");
        } finally {
            AuthlibHooks.clearTrackedProfiles();
            if (context != null) {
                AgentContext.uninstall(context);
            }
            if (http != null) {
                http.stop();
            }
            TestSupport.deleteRecursively(dir);
        }
    }

    private static Object allocate(Class<?> type) throws Exception {
        Class<?> unsafeClass = Class.forName("sun.misc.Unsafe");
        Field field = unsafeClass.getDeclaredField("theUnsafe");
        field.setAccessible(true);
        Object unsafe = field.get(null);
        return unsafeClass.getMethod("allocateInstance", Class.class).invoke(unsafe, type);
    }
}
