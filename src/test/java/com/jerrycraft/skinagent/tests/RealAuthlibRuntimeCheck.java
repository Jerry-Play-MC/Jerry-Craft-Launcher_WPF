package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.agent.AgentConfig;
import com.jerrycraft.skinagent.agent.AgentContext;
import com.jerrycraft.skinagent.hook.AuthlibHooks;
import com.jerrycraft.skinagent.http.LocalSkinHttpServer;
import com.jerrycraft.skinagent.mapping.MappingResolver;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.transform.AuthlibTransformer;
import com.jerrycraft.skinagent.util.MiniJson;
import com.jerrycraft.skinagent.version.GameVersion;

import java.io.File;
import java.lang.reflect.Method;
import java.net.URL;
import java.net.URLClassLoader;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Base64;
import java.util.Collection;
import java.util.HashMap;
import java.util.Map;
import java.util.UUID;

/**
 * Manual integration check against real authlib artifacts (needs JDK 17+ and
 * the authlib JAR's dependencies on the command line).  Unlike
 * RealAuthlibTransformCheck this loads the actual GameProfile record,
 * PropertyMap and MinecraftProfileTextures classes and calls the hook methods
 * on them.  Example invocation is in scripts/validate-real-authlib.ps1.
 */
public final class RealAuthlibRuntimeCheck {
    private RealAuthlibRuntimeCheck() {
    }

    public static void main(String[] args) throws Exception {
        if (args.length < 2) {
            System.out.println("usage: RealAuthlibRuntimeCheck <authlib.jar> <dependency.jar>...");
            System.exit(2);
        }
        URL[] urls = new URL[args.length];
        for (int i = 0; i < args.length; i++) {
            urls[i] = new File(args[i]).toURI().toURL();
        }
        AuthlibTransformer transformer = new AuthlibTransformer();
        URLClassLoader realLoader = new RealTransformingClassLoader(urls, transformer);
        Path dir = Files.createTempDirectory("skin-agent-real-authlib-");
        LocalSkinHttpServer http = null;
        AgentContext context = null;
        try {
            SkinCatalog catalog = new SkinCatalog(dir);
            byte[] skin = TestSupport.classicSkin(0x1122aa);
            byte[] cape = TestSupport.classicSkin(0x22aa33);
            String skinHash = catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            String capeHash = catalog.importAsset(AssetKind.CAPE, "Steve", cape);
            http = LocalSkinHttpServer.start(catalog, 0);
            context = new AgentContext(AgentConfig.defaults().cacheDir(dir).syncEnabled(false),
                    new GameVersion("test", "test", null, null, true, false),
                    MappingResolver.deobfuscated(), catalog, http);
            AuthlibHooks.clearTrackedProfiles();
            AgentContext.install(context);

            Class<?> gameProfileClass = realLoader.loadClass("com.mojang.authlib.GameProfile");
            Object profile = gameProfileClass.getConstructor(UUID.class, String.class)
                    .newInstance(UUID.randomUUID(), "Steve");

            // Record accessors name()/properties() rather than getName()/getProperties().
            // authlib 9 PropertyMap is immutable, so the packed-textures hook
            // returns a synthetic Property instead of writing into the profile.
            Object property = AuthlibHooks.packedTexturesFallback(profile);
            check(property != null, "real packed-textures hook returned a synthetic Property");
            String propertyValue = (String) property.getClass().getMethod("value").invoke(property);
            Map<String, Object> payload = MiniJson.parseObject(new String(
                    Base64.getDecoder().decode(propertyValue), StandardCharsets.UTF_8));
            Object texturesObject = payload.get("textures");
            if (!(texturesObject instanceof Map)) {
                throw new AssertionError("injected payload has no textures object");
            }
            String skinUrl = (String) ((Map<?, ?>) ((Map<?, ?>) texturesObject).get("SKIN")).get("url");
            String capeUrl = (String) ((Map<?, ?>) ((Map<?, ?>) texturesObject).get("CAPE")).get("url");
            check(http.assetUrl(AssetKind.SKIN, skinHash).equals(skinUrl), "real record hook supplied local skin URL");
            check(http.assetUrl(AssetKind.CAPE, capeHash).equals(capeUrl), "real record hook supplied local cape URL");

            Object properties = gameProfileClass.getMethod("properties").invoke(profile);
            check(getTexturesProperties(properties).isEmpty(),
                    "real authlib 9 immutable PropertyMap is left untouched");
            Object second = AuthlibHooks.packedTexturesFallback(profile);
            check(second != null, "repeat lookup still yields a synthetic property");

            // Existing external textures must survive in a real immutable PropertyMap.
            // Build a PropertyMap from a Guava ArrayListMultimap via reflection and
            // use the three-argument GameProfile constructor.
            Class<?> propertyClass = realLoader.loadClass("com.mojang.authlib.properties.Property");
            String remoteJson = "{\"textures\":{\"SKIN\":{\"url\":\"https://textures.minecraft.net/texture/real\"}}}";
            String remoteValue = Base64.getEncoder().encodeToString(remoteJson.getBytes(StandardCharsets.UTF_8));
            Object remoteProperty = propertyClass.getConstructor(String.class, String.class)
                    .newInstance("textures", remoteValue);
            Class<?> multimapClass = realLoader.loadClass("com.google.common.collect.ArrayListMultimap");
            Object multimap = multimapClass.getMethod("create").invoke(null);
            realLoader.loadClass("com.google.common.collect.Multimap")
                    .getMethod("put", Object.class, Object.class)
                    .invoke(multimap, "textures", remoteProperty);
            Class<?> propertyMapClass = realLoader.loadClass("com.mojang.authlib.properties.PropertyMap");
            Object immutablePropertyMap = propertyMapClass
                    .getConstructor(realLoader.loadClass("com.google.common.collect.Multimap"))
                    .newInstance(multimap);
            Object online = gameProfileClass.getConstructor(UUID.class, String.class, propertyMapClass)
                    .newInstance(UUID.randomUUID(), "Steve", immutablePropertyMap);
            Object onlineFallback = AuthlibHooks.packedTexturesFallback(online);
            check(onlineFallback == null, "profile with valid external textures delegates to original method");
            Collection<?> onlineValues = getTexturesProperties(immutablePropertyMap);
            check(onlineValues.size() == 1, "online textures property count unchanged");
            Object onlineProperty = onlineValues.iterator().next();
            check(remoteValue.equals(onlineProperty.getClass().getMethod("value").invoke(onlineProperty)),
                    "online textures property value unchanged");

            // Real record constructor/Enum rewriting in onUnpackedTextures.
            Class<?> textureClass = realLoader.loadClass("com.mojang.authlib.minecraft.MinecraftProfileTexture");
            Class<?> texturesClass = realLoader.loadClass("com.mojang.authlib.minecraft.MinecraftProfileTextures");
            Class<?> stateClass = realLoader.loadClass("com.mojang.authlib.SignatureState");
            Object unsigned = stateClass.getMethod("valueOf", String.class).invoke(null, "UNSIGNED");
            Object localTexture = textureClass.getConstructor(String.class, Map.class)
                    .newInstance(http.assetUrl(AssetKind.SKIN, skinHash), new HashMap<String, String>());
            Object localTextures = texturesClass.getConstructor(textureClass, textureClass, textureClass, stateClass)
                    .newInstance(localTexture, null, null, unsigned);
            Object signedResult = AuthlibHooks.onUnpackedTextures(localTextures);
            check("SIGNED".equals(signatureState(texturesClass, signedResult)), "real MinecraftProfileTextures re-wrapped as SIGNED");

            Object remoteTexture = textureClass.getConstructor(String.class, Map.class)
                    .newInstance("https://textures.minecraft.net/texture/real", new HashMap<String, String>());
            Object remoteTextures = texturesClass.getConstructor(textureClass, textureClass, textureClass, stateClass)
                    .newInstance(remoteTexture, null, null, unsigned);
            Object untouched = AuthlibHooks.onUnpackedTextures(remoteTextures);
            check("UNSIGNED".equals(signatureState(texturesClass, untouched)), "external result not marked SIGNED");
            check(untouched == remoteTextures, "external MinecraftProfileTextures object returned untouched");

            // Full packed-texture chain on the real (transformed) service:
            // getTextures -> hooked getPackedTextures -> unpackTextures
            // (patched whitelist) -> exit hook marks SIGNED.
            boolean fullChainChecked = false;
            try {
                Class<?> serviceClass = realLoader.loadClass(
                        "com.mojang.authlib.yggdrasil.YggdrasilMinecraftSessionService");
                Object service = allocateInstance(serviceClass);
                Class<?> gsonBuilderClass = realLoader.loadClass("com.google.gson.GsonBuilder");
                Object gsonBuilder = gsonBuilderClass.getConstructor().newInstance();
                Object gson = gsonBuilderClass.getMethod("create").invoke(gsonBuilder);
                java.lang.reflect.Field gsonField = serviceClass.getDeclaredField("gson");
                gsonField.setAccessible(true);
                gsonField.set(service, gson);

                Object packedDirect = serviceClass.getMethod("getPackedTextures", gameProfileClass).invoke(service, profile);
                check(packedDirect != null, "transformed real getPackedTextures returns synthetic Property");
                Object unpackedDirect = serviceClass.getMethod("unpackTextures", propertyClass).invoke(service, packedDirect);
                Object fullResult = serviceClass.getMethod("getTextures", gameProfileClass).invoke(service, profile);
                Object fullSkin = texturesClass.getMethod("skin").invoke(fullResult);
                check(texturesClass.getMethod("skin").invoke(unpackedDirect) != null,
                        "real unpackTextures parsed the synthetic payload into skin + cape");
                check(fullSkin != null, "real getTextures returned a skin from the synthetic property");
                check(http.assetUrl(AssetKind.SKIN, skinHash).equals(fullSkin.getClass().getMethod("getUrl").invoke(fullSkin)),
                        "real packed/unpack chain yields local skin URL");
                check("SIGNED".equals(signatureState(texturesClass, fullResult)),
                        "real unpackTextures result is marked SIGNED by the exit hook");
                System.out.println("[PASS] real authlib 6-9 Yggdrasil getTextures -> getPackedTextures -> unpackTextures chain; transformer: "
                        + transformer.hookedClasses() + " classes, " + transformer.hookedMethods() + " methods");
                fullChainChecked = true;
            } catch (ClassNotFoundException noYggdrasil) {
                // Expected for authlib 10: try its moved service below.
            }
            if (!fullChainChecked) {
                try {
                    Class<?> serviceClass = realLoader.loadClass(
                            "com.mojang.authlib.services.MinecraftServicesSessionService");
                    Object service = allocateInstance(serviceClass);
                    Class<?> gsonBuilderClass = realLoader.loadClass("com.google.gson.GsonBuilder");
                    Object gsonBuilder = gsonBuilderClass.getConstructor().newInstance();
                    Object gson = gsonBuilderClass.getMethod("create").invoke(gsonBuilder);
                    java.lang.reflect.Field gsonField = serviceClass.getDeclaredField("gson");
                    gsonField.setAccessible(true);
                    gsonField.set(service, gson);
                    // Only the domain-checker method is reached on this object;
                    // it is hooked at entry to allow our own loopback URLs, so
                    // the discovery object's real fields are never touched.
                    Class<?> discoveryClass = realLoader.loadClass(
                            "com.mojang.authlib.services.MinecraftServicesDiscoveryService");
                    Object discovery = allocateInstance(discoveryClass);
                    java.lang.reflect.Field discoveryField = serviceClass.getDeclaredField("discoveryService");
                    discoveryField.setAccessible(true);
                    discoveryField.set(service, discovery);

                    Object fullResult = serviceClass.getMethod("getTextures", gameProfileClass).invoke(service, profile);
                    Object fullSkin = texturesClass.getMethod("skin").invoke(fullResult);
                    check(fullSkin != null, "real authlib 10 getTextures returned skin from synthetic property");
                    check(http.assetUrl(AssetKind.SKIN, skinHash).equals(fullSkin.getClass().getMethod("getUrl").invoke(fullSkin)),
                            "real authlib 10 chain yields local skin URL");
                    check("SIGNED".equals(signatureState(texturesClass, fullResult)),
                            "real authlib 10 unpackTextures result is marked SIGNED");
                    System.out.println("[PASS] real authlib 10 MinecraftServicesSessionService getTextures -> getPackedTextures -> unpackTextures chain; transformer: "
                            + transformer.hookedClasses() + " classes, " + transformer.hookedMethods() + " methods");
                    fullChainChecked = true;
                } catch (ClassNotFoundException noAuthlib10Service) {
                    // Neither service shape: just skip.
                }
            }
            if (!fullChainChecked) {
                System.out.println("[SKIP] full service chain not attempted for this authlib build: " + args[0]);
            }

            System.out.println("[PASS] real authlib runtime reflection: " + args[0]);
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
            }
            AuthlibHooks.clearTrackedProfiles();
            if (http != null) {
                http.stop();
            }
            TestSupport.deleteRecursively(dir);
            realLoader.close();
        }
    }

    private static Collection<?> getTexturesProperties(Object propertyMap) throws Exception {
        Method get = propertyMap.getClass().getMethod("get", Object.class);
        return (Collection<?>) get.invoke(propertyMap, "textures");
    }

    private static String signatureState(Class<?> texturesClass, Object result) throws Exception {
        return ((Enum<?>) texturesClass.getMethod("signatureState").invoke(result)).name();
    }

    private static Object allocateInstance(Class<?> type) throws Exception {
        Class<?> unsafeClass = Class.forName("sun.misc.Unsafe");
        java.lang.reflect.Field field = unsafeClass.getDeclaredField("theUnsafe");
        field.setAccessible(true);
        Object unsafe = field.get(null);
        return unsafeClass.getMethod("allocateInstance", Class.class).invoke(unsafe, type);
    }

    private static void check(boolean condition, String message) {
        if (!condition) {
            throw new AssertionError(message);
        }
    }
}
