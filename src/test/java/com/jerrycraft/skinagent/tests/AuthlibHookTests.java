package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.agent.AgentConfig;
import com.jerrycraft.skinagent.agent.AgentContext;
import com.jerrycraft.skinagent.hook.AuthlibHooks;
import com.jerrycraft.skinagent.http.LocalSkinHttpServer;
import com.jerrycraft.skinagent.mapping.MappingResolver;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.transform.AuthlibTransformer;
import com.jerrycraft.skinagent.version.GameVersion;

import java.lang.reflect.Method;
import java.lang.reflect.InvocationTargetException;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.util.Base64;
import java.util.Collection;
import java.util.LinkedHashMap;
import java.util.Map;

import static com.jerrycraft.skinagent.tests.TestSupport.check;
import static com.jerrycraft.skinagent.tests.TestSupport.equal;

/**
 * Behavioral tests for bytecode hooks and hooks logic, using authlib API
 * doubles compiled with the real package names, loaded in a child loader
 * after being transformed by the real AuthlibTransformer.
 */
final class AuthlibHookTests {
    private AuthlibHookTests() {
    }

    static void oldAuthlibInjectionAndWhitelistBypass() throws Throwable {
        try (Fixture fixture = new Fixture()) {
            byte[] skin = TestSupport.classicSkin(0x336699);
            byte[] cape = TestSupport.slimSkin(0x123123);
            String skinHash = fixture.catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            String capeHash = fixture.catalog.importAsset(AssetKind.CAPE, "Steve", cape);

            AuthlibTransformer transformer = new AuthlibTransformer();
            TransformingClassLoader loader = new TransformingClassLoader(transformer);
            Class<?> serviceClass = loader.loadClass("com.mojang.authlib.yggdrasil.FakeOldSessionService");
            Object service = serviceClass.getConstructor().newInstance();
            Class<?> profileClass = loader.loadClass("com.mojang.authlib.GameProfile");
            Method getTextures = serviceClass.getMethod("getTextures", profileClass, boolean.class);

            Object steve = newProfile(loader, "Steve");
            Map<String, String> first = textureUrls(getTextures.invoke(service, steve, Boolean.FALSE));
            equal(fixture.context.assetUrl(AssetKind.SKIN, skinHash), first.get("SKIN"), "old getTextures returns local skin URL");
            equal(fixture.context.assetUrl(AssetKind.CAPE, capeHash), first.get("CAPE"), "old getTextures returns local cape URL");
            equal(1, texturePropertyCount(steve), "one textures property injected");

            Map<String, String> second = textureUrls(getTextures.invoke(service, steve, Boolean.FALSE));
            equal(first, second, "second lookup returns the same URLs");
            equal(1, texturePropertyCount(steve), "injection is idempotent");
            check(transformer.hookedClasses() >= 2, "session service and url checker were hooked");

            // The whitelist now allows only our own loopback URLs.
            Class<?> checker = loader.loadClass("com.mojang.authlib.yggdrasil.TextureUrlChecker");
            Method allowed = checker.getMethod("isAllowedTextureDomain", String.class);
            equal(Boolean.TRUE, allowed.invoke(null, fixture.context.assetUrl(AssetKind.SKIN, skinHash)),
                    "own local URL allowed by patched checker");
            equal(Boolean.FALSE, allowed.invoke(null, "http://192.168.1.9:1234/skin/" + skinHash + ".png"),
                    "other host URL still blocked");
            equal(Boolean.FALSE, allowed.invoke(null, "http://127.0.0.1:" + (fixture.http.port() + 1) + "/skin/" + skinHash + ".png"),
                    "other loopback port still blocked");
            equal(Boolean.TRUE, allowed.invoke(null, "https://textures.minecraft.net/texture/abc"),
                    "vanilla whitelist still works");

            // A profile with valid external textures must never be overridden, even when it has a local skin.
            Object online = newProfile(loader, "Steve");
            String remoteUrl = "https://textures.minecraft.net/texture/online-skin";
            putTexturesProperty(loader, online, remoteUrl);
            Map<String, String> onlineTextures = textureUrls(getTextures.invoke(service, online, Boolean.FALSE));
            equal(remoteUrl, onlineTextures.get("SKIN"), "online skin preserved");
            equal(1, texturePropertyCount(online), "online textures property not duplicated");
            equal(remoteUrl, firstTexturesUrl(online), "online property value untouched");

            Object bob = newProfile(loader, "Bob");
            check(textureUrls(getTextures.invoke(service, bob, Boolean.FALSE)).isEmpty(), "unknown offline user gets no textures");
            equal(0, texturePropertyCount(bob), "unknown user profile untouched");

            // authlib 3.5.41–5.x (Minecraft 1.19–1.20.2) calls the secure
            // getter for offline skin lookup.  Our unsigned local property
            // must be accepted, while unrelated unsigned external textures
            // must still fail the normal signature check.
            Object secureSteve = newProfile(loader, "Steve");
            Map<String, String> secureTextures = textureUrls(
                    getTextures.invoke(service, secureSteve, Boolean.TRUE));
            equal(fixture.context.assetUrl(AssetKind.SKIN, skinHash), secureTextures.get("SKIN"),
                    "secure old getTextures accepts the agent's unsigned local textures property");

            Object unsignedExternal = newProfile(loader, "Steve");
            putTexturesProperty(loader, unsignedExternal, remoteUrl);
            boolean rejected = false;
            try {
                getTextures.invoke(service, unsignedExternal, Boolean.TRUE);
            } catch (InvocationTargetException error) {
                rejected = error.getCause() instanceof IllegalStateException
                        && error.getCause().getMessage().contains("Signature is missing");
            }
            check(rejected, "unrelated unsigned external textures still fail signature validation");
        }
    }

    static void packedAuthlibInjectionSignedAndRefresh() throws Throwable {
        try (Fixture fixture = new Fixture()) {
            byte[] skin = TestSupport.classicSkin(0xabcdef);
            byte[] cape = TestSupport.classicSkin(0x654321);
            String skinHash = fixture.catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            String capeHash = fixture.catalog.importAsset(AssetKind.CAPE, "Steve", cape);

            AuthlibTransformer transformer = new AuthlibTransformer();
            TransformingClassLoader loader = new TransformingClassLoader(transformer);
            Class<?> serviceClass = loader.loadClass("com.mojang.authlib.minecraft.FakeModernSessionService");
            Object service = serviceClass.getConstructor().newInstance();
            Class<?> profileClass = loader.loadClass("com.mojang.authlib.GameProfile");
            Method getTextures = serviceClass.getMethod("getTextures", profileClass);

            Object steve = newProfile(loader, "Steve");
            Object result = getTextures.invoke(service, steve);
            equal(fixture.context.assetUrl(AssetKind.SKIN, skinHash), resultUrl(result, "skin"),
                    "packed path returns local skin URL");
            equal(fixture.context.assetUrl(AssetKind.CAPE, capeHash), resultUrl(result, "cape"),
                    "packed path returns local cape URL");
            equal("SIGNED", signatureState(result), "injected result is marked SIGNED");
            equal(0, texturePropertyCount(steve), "packed path returns a synthetic property without mutating GameProfile");

            Object resultAgain = getTextures.invoke(service, steve);
            equal(fixture.context.assetUrl(AssetKind.SKIN, skinHash), resultUrl(resultAgain, "skin"),
                    "modern second lookup same URL");
            equal("SIGNED", signatureState(resultAgain), "modern second lookup still SIGNED");
            equal(0, texturePropertyCount(steve), "modern lookup never mutates the profile");

            // Direct getPackedTextures call also passes through the entry hook.
            Object direct = newProfile(loader, "Steve");
            Method getPacked = serviceClass.getMethod("getPackedTextures", profileClass);
            Object directProperty = getPacked.invoke(service, direct);
            check(directProperty != null, "getPackedTextures returns a synthetic textures property");
            String directValue = propertyValue(directProperty);
            Map<String, Object> directPayload = com.jerrycraft.skinagent.util.MiniJson.parseObject(
                    new String(Base64.getDecoder().decode(directValue), StandardCharsets.UTF_8));
            String directUrl = (String) ((Map<?, ?>) ((Map<?, ?>) directPayload.get("textures")).get("SKIN")).get("url");
            equal(fixture.context.assetUrl(AssetKind.SKIN, skinHash), directUrl, "synthetic property carries local skin URL");
            equal(0, texturePropertyCount(direct), "getPackedTextures fallback does not mutate profile");

            // External valid textures remain untouched and are not marked SIGNED by us.
            Object online = newProfile(loader, "Steve");
            String remoteUrl = "https://textures.minecraft.net/texture/online-skin";
            putTexturesProperty(loader, online, remoteUrl);
            Object onlineResult = getTextures.invoke(service, online);
            equal(remoteUrl, resultUrl(onlineResult, "skin"), "online modern skin preserved");
            equal("UNSIGNED", signatureState(onlineResult), "online result keeps vanilla signature state");
            equal(1, texturePropertyCount(online), "online property not duplicated");

            Object bob = newProfile(loader, "Bob");
            Object bobResult = getTextures.invoke(service, bob);
            equal(null, resultUrl(bobResult, "skin"), "unknown user has no injected skin");
            equal(0, texturePropertyCount(bob), "unknown modern profile untouched");

            // Simulate a late-arriving skin: re-injection updates only our own local URL.
            byte[] replacement = TestSupport.slimSkin(0x998877);
            String newHash = fixture.catalog.importAsset(AssetKind.SKIN, "Steve", replacement);
            check(!newHash.equals(skinHash), "new skin content has a new hash");
            Object refreshed = getTextures.invoke(service, steve);
            equal(fixture.context.assetUrl(AssetKind.SKIN, newHash), resultUrl(refreshed, "skin"),
                    "late skin update: next lookup returns a synthetic property with the new URL");
            check(!resultUrl(refreshed, "skin").contains(skinHash), "old hash no longer used");
            equal("SIGNED", signatureState(refreshed), "refreshed result remains SIGNED");
            equal(0, texturePropertyCount(steve), "refresh still does not mutate the profile");
        }
    }

    static void offlineSocialInteractionsFixOnlyWhenEnabled() throws Throwable {
        AuthlibTransformer disabled = new AuthlibTransformer();
        Class<?> originalClass = new TransformingClassLoader(disabled)
                .loadClass("com.mojang.authlib.yggdrasil.YggdrasilSocialInteractionsService");
        Object original = originalClass.getConstructor().newInstance();
        equal(Boolean.FALSE, originalClass.getMethod("serversAllowed").invoke(original),
                "social getters stay untouched without the offline fix");
        equal(Boolean.FALSE, originalClass.getMethod("realmsAllowed").invoke(original),
                "realms getter stays untouched without the offline fix");
        equal(Boolean.FALSE, originalClass.getMethod("chatAllowed").invoke(original),
                "chat getter stays untouched without the offline fix");
        check(disabled.hookedMethods() == 0, "default transformer has no offline social hook");

        AuthlibTransformer enabled = new AuthlibTransformer(true);
        Class<?> fixedClass = new TransformingClassLoader(enabled)
                .loadClass("com.mojang.authlib.yggdrasil.YggdrasilSocialInteractionsService");
        Object fixed = fixedClass.getConstructor().newInstance();
        equal(Boolean.TRUE, fixedClass.getMethod("serversAllowed").invoke(fixed),
                "offline fix allows multiplayer");
        equal(Boolean.TRUE, fixedClass.getMethod("realmsAllowed").invoke(fixed),
                "offline fix matches OfflineSocialInteractions for Realms");
        equal(Boolean.TRUE, fixedClass.getMethod("chatAllowed").invoke(fixed),
                "offline fix allows chat");
        equal(Boolean.TRUE, fixedClass.getMethod("isBlockedPlayer", java.util.UUID.class)
                        .invoke(fixed, java.util.UUID.randomUUID()),
                "unrelated social methods are not rewritten");
        check(enabled.hookedMethods() == 3, "exactly three privilege getters are hooked");
    }

    static void offlineLanAuthFastFallbackOnlyWhenEnabled() throws Throwable {
        AuthlibTransformer disabled = new AuthlibTransformer();
        TransformingClassLoader disabledLoader = new TransformingClassLoader(disabled);
        Class<?> originalClass = disabledLoader
                .loadClass("com.mojang.authlib.yggdrasil.YggdrasilMinecraftSessionService");
        Object original = originalClass.getConstructor().newInstance();
        Class<?> originalProfileClass = disabledLoader.loadClass("com.mojang.authlib.GameProfile");
        Object profile = originalProfileClass.getConstructor(String.class).newInstance("TestBot_12345");
        Method originalJoin = originalClass.getMethod(
                "joinServer", originalProfileClass, String.class, String.class);
        Method originalHasJoined = originalClass.getMethod(
                "hasJoinedServer", originalProfileClass, String.class, java.net.InetAddress.class);
        originalJoin.invoke(original, profile, "0", "server-id");
        equal(Boolean.TRUE, originalClass.getMethod("joinServerReached").invoke(original),
                "without the fix the original client joinServer still runs");
        Object verified = originalHasJoined.invoke(original, profile, "server-id", null);
        check(verified == profile, "without the fix the original host verification still returns its profile");
        equal(Boolean.TRUE, originalClass.getMethod("hasJoinedServerReached").invoke(original),
                "without the fix the original host hasJoinedServer still runs");
        check(disabled.hookedMethods() == 0, "default transformer installs no offline LAN auth hooks");

        AuthlibTransformer enabled = new AuthlibTransformer(false, true);
        TransformingClassLoader enabledLoader = new TransformingClassLoader(enabled);
        Class<?> fixedClass = enabledLoader
                .loadClass("com.mojang.authlib.yggdrasil.YggdrasilMinecraftSessionService");
        Object fixed = fixedClass.getConstructor().newInstance();
        Class<?> fixedProfileClass = enabledLoader.loadClass("com.mojang.authlib.GameProfile");
        Object fixedProfile = fixedProfileClass.getConstructor(String.class).newInstance("TestBot_12345");
        Method fixedJoin = fixedClass.getMethod(
                "joinServer", fixedProfileClass, String.class, String.class);
        Method fixedHasJoined = fixedClass.getMethod(
                "hasJoinedServer", fixedProfileClass, String.class, java.net.InetAddress.class);
        fixedJoin.invoke(fixed, fixedProfile, "0", "server-id");
        equal(Boolean.FALSE, fixedClass.getMethod("joinServerReached").invoke(fixed),
                "offline client joinServer returns before its HTTP request");
        Object unverified = fixedHasJoined.invoke(fixed, fixedProfile, "server-id", null);
        equal(null, unverified, "offline host returns an unverified result, never a forged profile");
        equal(Boolean.FALSE, fixedClass.getMethod("hasJoinedServerReached").invoke(fixed),
                "offline host hasJoinedServer returns before its HTTP request");
        equal(2, enabled.hookedMethods(), "exactly joinServer and hasJoinedServer are hooked");
    }

    static void inlineLegacyTextureSignatureBypass() throws Throwable {
        try (Fixture fixture = new Fixture()) {
            byte[] skin = TestSupport.classicSkin(0x2277aa);
            String skinHash = fixture.catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            AuthlibTransformer transformer = new AuthlibTransformer();
            TransformingClassLoader loader = new TransformingClassLoader(transformer);
            Class<?> serviceClass = loader.loadClass(
                    "com.mojang.authlib.yggdrasil.FakeLegacyInlineSessionService");
            Object service = serviceClass.getConstructor().newInstance();
            Class<?> profileClass = loader.loadClass("com.mojang.authlib.GameProfile");
            Method getTextures = serviceClass.getMethod("getTextures", profileClass, boolean.class);

            Object steve = newProfile(loader, "Steve");
            Map<String, String> secure = textureUrls(getTextures.invoke(service, steve, Boolean.TRUE));
            equal(fixture.context.assetUrl(AssetKind.SKIN, skinHash), secure.get("SKIN"),
                    "inline old-generation signature check accepts the agent's unsigned local textures");

            Object online = newProfile(loader, "Steve");
            putTexturesProperty(loader, online, "https://textures.minecraft.net/texture/online-skin");
            boolean rejected = false;
            try {
                getTextures.invoke(service, online, Boolean.TRUE);
            } catch (InvocationTargetException error) {
                rejected = error.getCause() instanceof IllegalStateException
                        && error.getCause().getMessage().contains("Signature is missing");
            }
            check(rejected, "inline old-generation signature check still rejects unsigned external textures");
        }
    }

    static void remoteAgentLoopbackTexturesAreReplacedLocally() throws Throwable {
        Path hostDir = Files.createTempDirectory("skin-agent-host-loopback-");
        LocalSkinHttpServer hostHttp = null;
        try {
            try (Fixture guest = new Fixture()) {
                SkinCatalog hostCatalog = new SkinCatalog(hostDir);
                String hostHash = hostCatalog.importAsset(AssetKind.SKIN, "Steve",
                        TestSupport.classicSkin(0x102030));
                hostHttp = LocalSkinHttpServer.start(hostCatalog, 0);
                String hostUrl = hostHttp.assetUrl(AssetKind.SKIN, hostHash);
                String guestHash = guest.catalog.importAsset(AssetKind.SKIN, "Steve",
                        TestSupport.slimSkin(0x405060));
                String guestUrl = guest.context.assetUrl(AssetKind.SKIN, guestHash);
                check(!hostUrl.equals(guestUrl), "host and guest must use different agent asset URLs");

                AuthlibTransformer transformer = new AuthlibTransformer();
                TransformingClassLoader loader = new TransformingClassLoader(transformer);
                Class<?> serviceClass = loader.loadClass(
                        "com.mojang.authlib.yggdrasil.FakeLegacyInlineSessionService");
                Object service = serviceClass.getConstructor().newInstance();
                Class<?> profileClass = loader.loadClass("com.mojang.authlib.GameProfile");
                Method getTextures = serviceClass.getMethod("getTextures", profileClass, boolean.class);

                // This is what the host's unsigned local property looks like
                // after 1.16.5 transmits its GameProfile to the LAN guest.
                Object hostProfile = newProfile(loader, "Steve");
                putTexturesProperty(loader, hostProfile, hostUrl);
                Map<String, String> remote = textureUrls(
                        getTextures.invoke(service, hostProfile, Boolean.TRUE));
                equal(guestUrl, remote.get("SKIN"),
                        "unsigned loopback asset from another agent is replaced with the guest's local copy");
                equal(guestUrl, firstTexturesUrl(hostProfile),
                        "the profile property now points at the guest's own asset server");

                // A signed property is never treated as a disposable injection.
                Object signedProfile = newProfile(loader, "Steve");
                putTexturesProperty(loader, signedProfile, hostUrl, "signed-by-someone");
                getTextures.invoke(service, signedProfile, Boolean.TRUE);
                equal(hostUrl, firstTexturesUrl(signedProfile),
                        "signed loopback textures are preserved rather than replaced");
            }
        } finally {
            if (hostHttp != null) {
                hostHttp.stop();
            }
            TestSupport.deleteRecursively(hostDir);
        }
    }

    static void premiumContextNeverInjectsCachedLocalTextures() throws Throwable {
        try (Fixture fixture = new Fixture(false)) {
            byte[] skin = TestSupport.classicSkin(0x336699);
            byte[] cape = TestSupport.slimSkin(0x123123);
            String skinHash = fixture.catalog.importAsset(AssetKind.SKIN, "Steve", skin);
            String capeHash = fixture.catalog.importAsset(AssetKind.CAPE, "Steve", cape);
            String localSkinUrl = fixture.context.assetUrl(AssetKind.SKIN, skinHash);
            check(localSkinUrl != null,
                    "fixture keeps cached local assets and HTTP to prove the context gate is authoritative");
            check(!fixture.context.localSkinEnabled(), "fixture represents a premium session");

            AuthlibTransformer transformer = new AuthlibTransformer();
            TransformingClassLoader loader = new TransformingClassLoader(transformer);
            Class<?> oldServiceClass = loader.loadClass("com.mojang.authlib.yggdrasil.FakeOldSessionService");
            Object oldService = oldServiceClass.getConstructor().newInstance();
            Class<?> profileClass = loader.loadClass("com.mojang.authlib.GameProfile");
            Method oldGetTextures = oldServiceClass.getMethod("getTextures", profileClass, boolean.class);

            Object oldSteve = newProfile(loader, "Steve");
            Map<String, String> oldTextures = textureUrls(
                    oldGetTextures.invoke(oldService, oldSteve, Boolean.FALSE));
            check(oldTextures.isEmpty(), "premium old authlib lookup never returns cached local skin or cape");
            equal(0, texturePropertyCount(oldSteve),
                    "premium old authlib profile receives no textures property");

            Object official = newProfile(loader, "Steve");
            String officialUrl = "https://textures.minecraft.net/texture/premium-official-skin";
            putTexturesProperty(loader, official, officialUrl);
            Map<String, String> officialTextures = textureUrls(
                    oldGetTextures.invoke(oldService, official, Boolean.FALSE));
            equal(officialUrl, officialTextures.get("SKIN"), "premium official skin is untouched");
            equal(1, texturePropertyCount(official), "premium official profile property is not duplicated");
            equal(officialUrl, firstTexturesUrl(official), "premium official property value is unchanged");

            Class<?> modernServiceClass = loader.loadClass("com.mojang.authlib.minecraft.FakeModernSessionService");
            Object modernService = modernServiceClass.getConstructor().newInstance();
            Method modernGetTextures = modernServiceClass.getMethod("getTextures", profileClass);
            Object modernSteve = newProfile(loader, "Steve");
            Object modernResult = modernGetTextures.invoke(modernService, modernSteve);
            equal(null, resultUrl(modernResult, "skin"), "premium packed lookup returns no local skin");
            equal(null, resultUrl(modernResult, "cape"), "premium packed lookup returns no local cape");
            equal(0, texturePropertyCount(modernSteve),
                    "premium packed lookup does not inject a textures property into the profile");

            check(!AuthlibHooks.shouldAllowTextureUrl(localSkinUrl),
                    "premium context refuses to whitelist its cached loopback texture URL");
            Class<?> checker = loader.loadClass("com.mojang.authlib.yggdrasil.TextureUrlChecker");
            Method allowed = checker.getMethod("isAllowedTextureDomain", String.class);
            equal(Boolean.FALSE, allowed.invoke(null, localSkinUrl),
                    "premium texture domain checker is not relaxed for local assets");
            equal(Boolean.TRUE, allowed.invoke(null, "https://textures.minecraft.net/texture/abc"),
                    "official Mojang texture domains remain allowed");
            check(transformer.hookedClasses() >= 2,
                    "test exercises installed hook bytecode with the disabled context");
        }
    }

    static void premiumTransformerInstallsNoTextureHooks() throws Throwable {
        AuthlibTransformer premium = new AuthlibTransformer(false, false, false);
        TransformingClassLoader loader = new TransformingClassLoader(premium);
        loader.loadClass("com.mojang.authlib.minecraft.FakeModernSessionService");
        loader.loadClass("com.mojang.authlib.yggdrasil.FakeOldSessionService");
        loader.loadClass("com.mojang.authlib.yggdrasil.TextureUrlChecker");
        equal(0, premium.hookedMethods(), "premium transformer installs no authlib texture hooks");
        equal(0, premium.hookedClasses(), "premium transformer leaves authlib texture classes untouched");
    }

    // ------------------------------------------------------------- helpers

    private static Object newProfile(ClassLoader loader, String name) throws Exception {
        return loader.loadClass("com.mojang.authlib.GameProfile")
                .getConstructor(String.class).newInstance(name);
    }

    private static Object propertyMap(Object profile) throws Exception {
        return profile.getClass().getMethod("getProperties").invoke(profile);
    }

    private static Collection<?> texturesProperties(Object profile) throws Exception {
        Object map = propertyMap(profile);
        Object collection = map.getClass().getMethod("get", Object.class).invoke(map, "textures");
        return (Collection<?>) collection;
    }

    private static int texturePropertyCount(Object profile) throws Exception {
        return texturesProperties(profile).size();
    }

    private static String propertyValue(Object property) throws Exception {
        return (String) property.getClass().getMethod("getValue").invoke(property);
    }

    private static String firstTexturesUrl(Object profile) throws Exception {
        for (Object property : texturesProperties(profile)) {
            Map<String, Object> payload = com.jerrycraft.skinagent.util.MiniJson.parseObject(
                    new String(Base64.getDecoder().decode(propertyValue(property)), StandardCharsets.UTF_8));
            Object textures = payload.get("textures");
            if (textures instanceof Map) {
                Object skin = ((Map<?, ?>) textures).get("SKIN");
                if (skin instanceof Map) {
                    return (String) ((Map<?, ?>) skin).get("url");
                }
            }
        }
        return null;
    }

    private static void putTexturesProperty(ClassLoader loader, Object profile, String remoteUrl) throws Exception {
        putTexturesProperty(loader, profile, remoteUrl, null);
    }

    private static void putTexturesProperty(ClassLoader loader, Object profile, String remoteUrl,
                                            String signature) throws Exception {
        String json = "{\"textures\":{\"SKIN\":{\"url\":\"" + remoteUrl + "\"}}}";
        String encoded = Base64.getEncoder().encodeToString(json.getBytes(StandardCharsets.UTF_8));
        Class<?> propertyClass = loader.loadClass("com.mojang.authlib.properties.Property");
        Object property = propertyClass.getConstructor(String.class, String.class, String.class)
                .newInstance("textures", encoded, signature);
        Object map = propertyMap(profile);
        map.getClass().getMethod("put", Object.class, Object.class).invoke(map, "textures", property);
    }

    private static Map<String, String> textureUrls(Object mapObject) throws Exception {
        Map<String, String> result = new LinkedHashMap<String, String>();
        for (Map.Entry<?, ?> entry : ((Map<?, ?>) mapObject).entrySet()) {
            Object texture = entry.getValue();
            String url = texture == null ? null : (String) texture.getClass().getMethod("getUrl").invoke(texture);
            result.put(String.valueOf(entry.getKey()), url);
        }
        return result;
    }

    private static String resultUrl(Object result, String accessor) throws Exception {
        Object texture = result.getClass().getMethod(accessor).invoke(result);
        if (texture == null) {
            return null;
        }
        return (String) texture.getClass().getMethod("getUrl").invoke(texture);
    }

    private static String signatureState(Object result) throws Exception {
        Object state = result.getClass().getMethod("signatureState").invoke(result);
        return ((Enum<?>) state).name();
    }

    private static final class Fixture implements AutoCloseable {
        private final Path dir;
        private final SkinCatalog catalog;
        private final LocalSkinHttpServer http;
        private final AgentContext context;

        private Fixture() throws Exception {
            this(true);
        }

        private Fixture(boolean localSkinEnabled) throws Exception {
            dir = Files.createTempDirectory("skin-agent-hook-test-");
            catalog = new SkinCatalog(dir);
            http = LocalSkinHttpServer.start(catalog, 0);
            GameVersion testVersion = new GameVersion("test", "test", null, null, true, false);
            context = new AgentContext(AgentConfig.defaults().cacheDir(dir).syncEnabled(false),
                    testVersion, MappingResolver.deobfuscated(), catalog, http, localSkinEnabled);
            AuthlibHooks.clearTrackedProfiles();
            AgentContext.install(context);
        }

        @Override
        public void close() {
            AgentContext.uninstall(context);
            AuthlibHooks.clearTrackedProfiles();
            context.close();
            TestSupport.deleteRecursively(dir);
        }
    }
}
