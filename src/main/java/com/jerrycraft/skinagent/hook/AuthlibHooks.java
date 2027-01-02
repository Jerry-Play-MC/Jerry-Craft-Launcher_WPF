package com.jerrycraft.skinagent.hook;

import com.jerrycraft.skinagent.agent.AgentContext;
import com.jerrycraft.skinagent.http.LocalSkinHttpServer;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.util.AgentLog;
import com.jerrycraft.skinagent.util.MiniJson;

import java.lang.reflect.Constructor;
import java.lang.reflect.Method;
import java.nio.charset.StandardCharsets;
import java.util.ArrayList;
import java.util.Base64;
import java.util.Collection;
import java.util.Collections;
import java.util.LinkedHashMap;
import java.util.List;
import java.util.Map;
import java.util.WeakHashMap;

/**
 * Static callbacks injected into authlib bytecode.  Everything reaches the
 * game's authlib objects through reflection, so this class compiles against no
 * particular authlib generation (and the agent JAR needs no authlib on its
 * classpath).
 *
 * <p>Entry hook: {@code getTextures(GameProfile, boolean)} (old generations)
 * or {@code getPackedTextures(GameProfile)} (authlib 6+).  The hook adds a
 * local {@code textures} property only when the profile has no valid external
 * textures property.  Exit hook: {@code unpackTextures(Property)} results are
 * re-wrapped with {@code SignatureState.SIGNED} when the skin URL points at
 * our loopback endpoint.  For authlib 3.5.41–5.x, whose old
 * {@code getTextures(profile, true)} requires a signed {@code textures}
 * property, the secure-property getter skips signature verification only for
 * the unsigned property generated here for our own loopback URLs; the old
 * {@code getTextures} entry hook also clears {@code requireSecure} for that
 * same local-only property, which covers inline signature checks (for example
 * authlib 2.1.28 on Minecraft 1.16.5).</p>
 */
public final class AuthlibHooks {
    private static final String TEXTURES = "textures";
    private static final Map<Object, Boolean> TRACKED_PROFILES =
            Collections.synchronizedMap(new WeakHashMap<Object, Boolean>());

    private AuthlibHooks() {
    }

    // ---------------------------------------------------------------- hooks

    /**
     * Called at entry of the old {@code getTextures(GameProfile, boolean)}.
     * That generation has a mutable PropertyMap, so the local textures
     * property is added to the profile and the original method runs normally.
     */
    public static void onTexturesLookup(Object profile) {
        if (profile == null) {
            return;
        }
        try {
            ensureInjected(profile);
        } catch (Throwable error) {
            AgentLog.warn("could not inject local textures for " + safeName(profile), error);
        }
    }

    /**
     * Called at entry of {@code getPackedTextures(GameProfile)} (authlib 6+).
     * Newer authlib versions make the GameProfile's PropertyMap immutable
     * (authlib 9 wraps an ImmutableMultimap in PropertyMap, and the two-arg
     * GameProfile constructor uses PropertyMap.EMPTY), so mutating the
     * profile is not an option.  Instead we return a synthetic textures
     * Property before the original method executes.  A null return means
     * "run the original method": this is used when a valid external textures
     * property already exists (online profile), or when the existing property
     * is already our up-to-date local one.
     */
    public static Object packedTexturesFallback(Object profile) {
        if (profile == null) {
            return null;
        }
        try {
            AgentContext context = AgentContext.current();
            if (context == null || !context.localSkinEnabled()) {
                return null;
            }
            String username = profileName(profile);
            if (username == null || username.isEmpty()) {
                return null;
            }
            String[] hashes = localHashes(context, username);
            if (hashes[0] == null && hashes[1] == null) {
                return null;
            }
            Object properties = invokeAny(profile, "getProperties", "properties");
            if (properties == null) {
                return null;
            }
            TexturesStatus status = texturesStatus(properties, context, hashes[0], hashes[1]);
            if (status != TexturesStatus.NEEDS_INJECTION) {
                // EXTERNAL: original returns the player's real textures.
                // OWN_UP_TO_DATE: original returns our existing local textures.
                return null;
            }
            String encoded = encodeTexturesPayload(context, hashes[0], hashes[1]);
            Object property = createProperty(profile, TEXTURES, encoded);
            AgentLog.debug("returning synthetic packed textures for %s (skin=%s, cape=%s)",
                    username, hashes[0], hashes[1]);
            return property;
        } catch (Throwable error) {
            AgentLog.warn("could not build synthetic packed textures for " + safeName(profile), error);
            return null;
        }
    }

    /** Called immediately before ARETURN in unpackTextures(Property). */
    public static Object onUnpackedTextures(Object result) {
        try {
            return markSignedIfOwn(result);
        } catch (Throwable error) {
            AgentLog.warn("could not mark local textures as SIGNED", error);
            return result;
        }
    }

    /**
     * Called at entry of authlib's texture domain whitelist checks.  Only this
     * run's own loopback asset URLs are allowed through; every other URL keeps
     * the original authlib decision.
     */
    public static boolean shouldAllowTextureUrl(String url) {
        AgentContext context = AgentContext.current();
        return context != null && context.localSkinEnabled() && context.isOwnAssetUrl(url);
    }

    /**
     * Called at entry of authlib's getSecurePropertyValue(Property).
     *
     * <p>authlib 3.5.41 through 5.x parse textures from a signed
     * {@code textures} property when getTextures(profile, true) is used.
     * The agent's old-generation injection has no Mojang signature, so it
     * would be rejected with "Signature is missing from Property textures".
     * Return the value only when this is a confirmed unsigned property whose
     * entire payload consists of this process's loopback asset URLs.  Signed
     * properties and every external or mixed payload still go through the
     * original verification.</p>
     */
    public static String unsignedLocalTexturesValue(Object property) {
        if (property == null) {
            return null;
        }
        try {
            AgentContext context = AgentContext.current();
            if (context == null || !context.localSkinEnabled()) {
                return null;
            }
            Object name = tryInvokeAny(property, "getName", "name");
            if (!TEXTURES.equals(name)) {
                return null;
            }
            Object signed = tryInvokeAny(property, "hasSignature");
            if (!Boolean.FALSE.equals(signed)) {
                // Unknown API shape or an actually signed property: keep the
                // original signature validation path.
                return null;
            }
            String value = stringPropertyValue(property);
            if (value == null) {
                return null;
            }
            Map<String, Object> payload = decodeTexturesPayload(value);
            if (payload == null) {
                return null;
            }
            Map<String, Object> textures = asStringObjectMap(payload.get("textures"));
            if (textures == null || textures.isEmpty()) {
                return null;
            }
            boolean hasUrl = false;
            for (Object entryObject : textures.entrySet()) {
                Map.Entry<?, ?> entry = (Map.Entry<?, ?>) entryObject;
                Map<String, Object> texture = asStringObjectMap(entry.getValue());
                String url = texture == null ? null : asString(texture.get("url"));
                if (url == null || url.isEmpty()) {
                    continue;
                }
                hasUrl = true;
                if (!context.isOwnAssetUrl(url)) {
                    return null;
                }
            }
            if (!hasUrl) {
                return null;
            }
            AgentLog.debug("allowing unsigned local textures property through secure-property getter");
            return value;
        } catch (Throwable error) {
            AgentLog.warn("could not inspect textures property signature", error);
            return null;
        }
    }

    /**
     * Called at entry of the old getTextures(GameProfile, boolean) after
     * onTexturesLookup injected/checked the local textures property.  Returns
     * true only when the first textures property is the unsigned local-only
     * property generated here.  The transformer then clears the
     * requireSecure argument so authlib 2.1.28's inline signature check (and
     * equivalent old-generation checks) does not reject it.  The domain
     * allowlist still runs and online/signed/external properties never cause
     * this relaxation.
     */
    public static boolean shouldRelaxOldTextureSecurity(Object profile) {
        if (profile == null) {
            return false;
        }
        try {
            AgentContext context = AgentContext.current();
            if (context == null || !context.localSkinEnabled()) {
                return false;
            }
            Object properties = invokeAny(profile, "getProperties", "properties");
            if (properties == null) {
                return false;
            }
            for (Object property : propertyValues(properties, TEXTURES)) {
                return unsignedLocalTexturesValue(property) != null;
            }
            return false;
        } catch (Throwable error) {
            AgentLog.warn("could not inspect old textures security requirement", error);
            return false;
        }
    }

    /** Re-applies injection to profiles whose authlib lookup was already observed. */
    public static void reapplyTrackedProfiles() {
        AgentContext context = AgentContext.current();
        if (context == null || !context.localSkinEnabled()) {
            return;
        }
        List<Object> snapshot;
        synchronized (TRACKED_PROFILES) {
            snapshot = new ArrayList<Object>(TRACKED_PROFILES.keySet());
        }
        for (Object profile : snapshot) {
            try {
                ensureInjected(profile, context);
            } catch (Throwable error) {
                AgentLog.warn("could not refresh tracked profile", error);
            }
        }
    }

    public static void clearTrackedProfiles() {
        TRACKED_PROFILES.clear();
    }

    // ------------------------------------------------------------- injection

    private static void ensureInjected(Object profile) throws Exception {
        AgentContext context = AgentContext.current();
        if (context == null || !context.localSkinEnabled()) {
            return;
        }
        ensureInjected(profile, context);
    }

    private static void ensureInjected(Object profile, AgentContext context) throws Exception {
        if (profile == null || context == null || !context.localSkinEnabled()) {
            return;
        }
        String username = profileName(profile);
        if (username == null || username.isEmpty()) {
            return;
        }
        String[] hashes = localHashes(context, username);
        String skinHash = hashes[0];
        String capeHash = hashes[1];
        if (skinHash == null && capeHash == null) {
            return;
        }

        Object properties = invokeAny(profile, "getProperties", "properties");
        if (properties == null) {
            return;
        }
        TexturesStatus status = texturesStatus(properties, context, skinHash, capeHash);
        if (status == TexturesStatus.EXTERNAL) {
            // A real online profile's textures property is never touched.
            return;
        }
        if (status == TexturesStatus.OWN_UP_TO_DATE) {
            track(profile);
            return;
        }

        String encoded = encodeTexturesPayload(context, skinHash, capeHash);

        // Drop only invalid or our own stale textures entries; valid external
        // ones were handled above and never reach this branch.
        removeAllProperties(properties, TEXTURES);
        Object property = createProperty(profile, TEXTURES, encoded);
        putProperty(properties, TEXTURES, property);
        track(profile);
        AgentLog.debug("injected local textures for %s (skin=%s, cape=%s)", username, skinHash, capeHash);
    }

    private static String[] localHashes(AgentContext context, String username) {
        if (context == null || !context.localSkinEnabled()) {
            return new String[]{null, null};
        }
        String skinHash = context.catalog().hashFor(AssetKind.SKIN, username);
        String capeHash = context.catalog().hashFor(AssetKind.CAPE, username);
        if (skinHash != null && !context.catalog().hasBlob(AssetKind.SKIN, skinHash)) {
            skinHash = null;
        }
        if (capeHash != null && !context.catalog().hasBlob(AssetKind.CAPE, capeHash)) {
            capeHash = null;
        }
        return new String[]{skinHash, capeHash};
    }

    private enum TexturesStatus {
        NEEDS_INJECTION,
        OWN_UP_TO_DATE,
        EXTERNAL
    }

    /**
     * Classifies all existing "textures" properties on the profile.  Any
     * valid non-local URL wins (never override an online player).  Unsigned
     * loopback asset URLs generated by another Agent process are the one
     * exception: Minecraft 1.16.5 can relay the host's local property to LAN
     * clients, where that port is useless.  Such a property is replaced with
     * this process's synchronized local copy.  Existing local textures are
     * treated as ours: if the URLs already match the catalog they are up to
     * date, otherwise they are a stale injection.
     */
    private static TexturesStatus texturesStatus(Object properties, AgentContext context,
                                                 String skinHash, String capeHash) {
        boolean ownTexturesUpToDate = false;
        for (Object property : propertyValues(properties, TEXTURES)) {
            boolean confirmedUnsigned = Boolean.FALSE.equals(tryInvokeAny(property, "hasSignature"));
            String value = stringPropertyValue(property);
            if (value == null) {
                continue;
            }
            Map<String, Object> payload = decodeTexturesPayload(value);
            if (payload == null) {
                continue;
            }
            Map<String, Object> textures = asStringObjectMap(payload.get("textures"));
            if (textures == null || textures.isEmpty()) {
                continue;
            }
            boolean allOwn = true;
            boolean hasUrl = false;
            for (Object entryObject : textures.entrySet()) {
                Map.Entry<?, ?> entry = (Map.Entry<?, ?>) entryObject;
                Map<String, Object> texture = asStringObjectMap(entry.getValue());
                String url = texture == null ? null : asString(texture.get("url"));
                if (url == null || url.isEmpty()) {
                    continue;
                }
                hasUrl = true;
                boolean replaceableLocal = context.isOwnAssetUrl(url)
                        || (confirmedUnsigned && LocalSkinHttpServer.isAgentLoopbackAssetUrl(url));
                if (!replaceableLocal) {
                    allOwn = false;
                    break;
                }
            }
            if (!hasUrl) {
                continue;
            }
            if (!allOwn) {
                return TexturesStatus.EXTERNAL;
            }
            if (ownUrlsMatch(textures, context, skinHash, capeHash)) {
                ownTexturesUpToDate = true;
            }
        }
        return ownTexturesUpToDate ? TexturesStatus.OWN_UP_TO_DATE : TexturesStatus.NEEDS_INJECTION;
    }

    /**
     * Builds the same minimal payload shape as the specification:
     * {@code {"textures":{"SKIN":{"url":"..."},"CAPE":{"url":"..."}}}}.
     * Deliberately no timestamp/profileId/profileName: they are optional to
     * authlib, and keeping the value deterministic avoids Gson UUID-adapter
     * differences (dashed vs undashed profile ids) between Gson versions.
     */
    private static String encodeTexturesPayload(AgentContext context, String skinHash, String capeHash) {
        Map<String, Object> textures = new LinkedHashMap<String, Object>();
        if (skinHash != null) {
            textures.put("SKIN", urlEntry(context.assetUrl(AssetKind.SKIN, skinHash)));
        }
        if (capeHash != null) {
            textures.put("CAPE", urlEntry(context.assetUrl(AssetKind.CAPE, capeHash)));
        }
        Map<String, Object> payload = new LinkedHashMap<String, Object>();
        payload.put("textures", textures);
        String json = MiniJson.stringify(payload);
        return Base64.getEncoder().encodeToString(json.getBytes(StandardCharsets.UTF_8));
    }

    private static Map<String, Object> urlEntry(String url) {
        Map<String, Object> entry = new LinkedHashMap<String, Object>();
        entry.put("url", url);
        return entry;
    }

    private static boolean ownUrlsMatch(Map<String, Object> textures, AgentContext context,
                                        String skinHash, String capeHash) {
        int expected = (skinHash != null ? 1 : 0) + (capeHash != null ? 1 : 0);
        if (textures.size() != expected) {
            return false;
        }
        return hasMatchingUrl(textures, "SKIN", skinHash, AssetKind.SKIN, context)
                && hasMatchingUrl(textures, "CAPE", capeHash, AssetKind.CAPE, context);
    }

    private static boolean hasMatchingUrl(Map<String, Object> textures, String key, String hash,
                                          AssetKind kind, AgentContext context) {
        if (hash == null) {
            return !textures.containsKey(key);
        }
        Map<String, Object> entry = asStringObjectMap(textures.get(key));
        if (entry == null) {
            return false;
        }
        String url = asString(entry.get("url"));
        return url != null && url.equals(context.assetUrl(kind, hash));
    }

    private static Object markSignedIfOwn(Object result) throws Exception {
        if (result == null) {
            return null;
        }
        AgentContext context = AgentContext.current();
        if (context == null || !context.localSkinEnabled()) {
            return result;
        }
        Object skin = tryInvokeAny(result, "skin", "getSkin");
        if (skin == null) {
            return result;
        }
        Object urlValue = tryInvokeAny(skin, "getUrl");
        if (!(urlValue instanceof String) || !context.isOwnAssetUrl((String) urlValue)) {
            return result;
        }
        Object state = tryInvokeAny(result, "signatureState", "getSignatureState");
        if (state instanceof Enum && "SIGNED".equals(((Enum<?>) state).name())) {
            return result;
        }
        Class<?> stateClass = state != null ? state.getClass() : null;
        if (stateClass == null || !stateClass.isEnum()) {
            stateClass = Class.forName("com.mojang.authlib.SignatureState", true,
                    chooseLoader(result.getClass()));
        }
        if (!stateClass.isEnum()) {
            return result;
        }
        Object signed = stateClass.getMethod("valueOf", String.class).invoke(null, "SIGNED");
        Object cape = tryInvokeAny(result, "cape", "getCape");
        Object elytra = tryInvokeAny(result, "elytra", "getElytra");

        Class<?> texturesClass = result.getClass();
        for (Constructor<?> constructor : texturesClass.getDeclaredConstructors()) {
            Class<?>[] parameters = constructor.getParameterTypes();
            if (parameters.length != 4) {
                continue;
            }
            try {
                constructor.setAccessible(true);
                Object replacement = constructor.newInstance(skin, cape, elytra, signed);
                return replacement;
            } catch (IllegalArgumentException ignored) {
                // This is not the canonical (skin, cape, elytra, state) constructor.
            } catch (ReflectiveOperationException ignored) {
                // Fall through to the original (unsigned) object.
            }
        }
        return result;
    }

    // -------------------------------------------------------------- tracking

    private static void track(Object profile) {
        TRACKED_PROFILES.put(profile, Boolean.TRUE);
    }

    // ------------------------------------------------------------- reflection

    private static String safeName(Object profile) {
        try {
            return profileName(profile);
        } catch (Throwable ignored) {
            return profile.getClass().getName();
        }
    }

    private static ClassLoader chooseLoader(Class<?> type) {
        ClassLoader loader = type.getClassLoader();
        return loader != null ? loader : AuthlibHooks.class.getClassLoader();
    }

    private static String profileName(Object profile) throws ReflectiveOperationException {
        Object name = invokeAny(profile, "getName", "name");
        return name instanceof String ? (String) name : null;
    }

    private static Object createProperty(Object profile, String name, String value) throws Exception {
        ClassLoader loader = chooseLoader(profile.getClass());
        Class<?> propertyClass = Class.forName("com.mojang.authlib.properties.Property", true, loader);
        try {
            Constructor<?> constructor = propertyClass.getConstructor(String.class, String.class);
            return constructor.newInstance(name, value);
        } catch (NoSuchMethodException ignored) {
            Constructor<?> constructor = propertyClass.getConstructor(String.class, String.class, String.class);
            return constructor.newInstance(name, value, null);
        }
    }

    private static Collection<?> propertyValues(Object properties, String key) {
        try {
            Object value = invokeAnyWithParameters(properties, "get", new Class<?>[]{Object.class}, new Object[]{key});
            if (value instanceof Collection) {
                return (Collection<?>) value;
            }
            if (value instanceof Iterable) {
                List<Object> copy = new ArrayList<Object>();
                for (Object item : (Iterable<?>) value) {
                    copy.add(item);
                }
                return copy;
            }
        } catch (Throwable error) {
            AgentLog.warn("could not read profile properties", error);
        }
        return Collections.emptyList();
    }

    private static String stringPropertyValue(Object property) {
        try {
            Object value = tryInvokeAny(property, "value", "getValue");
            return value instanceof String ? (String) value : null;
        } catch (Throwable ignored) {
            return null;
        }
    }

    private static void removeAllProperties(Object properties, String key) {
        try {
            invokeAnyWithParameters(properties, "removeAll", new Class<?>[]{Object.class}, new Object[]{key});
        } catch (Throwable error) {
            AgentLog.warn("could not clear old textures properties", error);
        }
    }

    private static void putProperty(Object properties, String key, Object property) throws Exception {
        invokeAnyWithParameters(properties, "put", new Class<?>[]{Object.class, Object.class},
                new Object[]{key, property});
    }

    private static Object invokeAny(Object target, String... methodNames) throws ReflectiveOperationException {
        for (String name : methodNames) {
            try {
                Method method = target.getClass().getMethod(name);
                return method.invoke(target);
            } catch (NoSuchMethodException ignored) {
                // Try the next naming convention (record accessor vs bean getter).
            }
        }
        throw new NoSuchMethodException(target.getClass().getName() + " has none of the expected methods");
    }

    private static Object tryInvokeAny(Object target, String... methodNames) {
        try {
            return invokeAny(target, methodNames);
        } catch (Throwable ignored) {
            return null;
        }
    }

    private static Object invokeAnyWithParameters(Object target, String name, Class<?>[] parameterTypes,
                                                  Object[] arguments) throws ReflectiveOperationException {
        Method method = target.getClass().getMethod(name, parameterTypes);
        method.setAccessible(true);
        return method.invoke(target, arguments);
    }

    // ------------------------------------------------------------- payloads

    private static Map<String, Object> decodeTexturesPayload(String value) {
        byte[] decoded = decodeLenientBase64(value);
        if (decoded == null) {
            return null;
        }
        try {
            return MiniJson.parseObject(new String(decoded, StandardCharsets.UTF_8));
        } catch (RuntimeException ignored) {
            return null;
        }
    }

    /** Vanilla/Guava Base64 is forgiving about missing padding and whitespace. */
    private static byte[] decodeLenientBase64(String value) {
        if (value == null) {
            return null;
        }
        String cleaned = value.replaceAll("\\s", "");
        if (cleaned.isEmpty()) {
            return null;
        }
        int remainder = cleaned.length() % 4;
        if (remainder == 1) {
            return null;
        }
        if (remainder > 0) {
            StringBuilder padded = new StringBuilder(cleaned);
            for (int i = remainder; i < 4; i++) {
                padded.append('=');
            }
            cleaned = padded.toString();
        }
        try {
            return Base64.getDecoder().decode(cleaned);
        } catch (IllegalArgumentException ignored) {
            try {
                return Base64.getUrlDecoder().decode(cleaned);
            } catch (IllegalArgumentException alsoIgnored) {
                return null;
            }
        }
    }

    @SuppressWarnings("unchecked")
    private static Map<String, Object> asStringObjectMap(Object value) {
        if (!(value instanceof Map)) {
            return null;
        }
        return (Map<String, Object>) value;
    }

    private static String asString(Object value) {
        return value instanceof String ? (String) value : null;
    }
}
