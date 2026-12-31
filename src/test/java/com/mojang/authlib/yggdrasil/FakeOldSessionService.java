package com.mojang.authlib.yggdrasil;

import com.jerrycraft.skinagent.util.MiniJson;
import com.mojang.authlib.GameProfile;
import com.mojang.authlib.minecraft.MinecraftProfileTexture;
import com.mojang.authlib.properties.Property;

import java.nio.charset.StandardCharsets;
import java.util.Base64;
import java.util.EnumMap;
import java.util.Map;

/**
 * Mimics the old authlib getTextures(GameProfile, boolean) flow: inspect the
 * textures property, parse its Base64 JSON, apply the domain whitelist and
 * return a Map<Type, MinecraftProfileTexture>.
 */
public class FakeOldSessionService {
    public Map<MinecraftProfileTexture.Type, MinecraftProfileTexture> getTextures(
            GameProfile profile, boolean requireSecure) {
        Map<MinecraftProfileTexture.Type, MinecraftProfileTexture> result =
                new EnumMap<MinecraftProfileTexture.Type, MinecraftProfileTexture>(MinecraftProfileTexture.Type.class);
        for (Property property : profile.getProperties().get("textures")) {
            String value = requireSecure ? getSecurePropertyValue(property) : property.getValue();
            Map<String, Object> payload;
            try {
                payload = MiniJson.parseObject(new String(
                        Base64.getDecoder().decode(value), StandardCharsets.UTF_8));
            } catch (RuntimeException invalid) {
                continue;
            }
            Object texturesObject = payload.get("textures");
            if (!(texturesObject instanceof Map)) {
                continue;
            }
            for (Map.Entry<?, ?> entry : ((Map<?, ?>) texturesObject).entrySet()) {
                MinecraftProfileTexture.Type type;
                try {
                    type = MinecraftProfileTexture.Type.valueOf(String.valueOf(entry.getKey()));
                } catch (IllegalArgumentException unknownType) {
                    continue;
                }
                if (!(entry.getValue() instanceof Map)) {
                    continue;
                }
                Object url = ((Map<?, ?>) entry.getValue()).get("url");
                if (!(url instanceof String) || !TextureUrlChecker.isAllowedTextureDomain((String) url)) {
                    continue;
                }
                result.put(type, new MinecraftProfileTexture((String) url, null));
            }
        }
        return result;
    }

    /** Mirrors authlib 3.5.41–5.x: secure texture lookups require a signature. */
    public String getSecurePropertyValue(Property property) {
        if (!property.hasSignature()) {
            throw new IllegalStateException("Signature is missing from Property textures");
        }
        return property.getValue();
    }
}
