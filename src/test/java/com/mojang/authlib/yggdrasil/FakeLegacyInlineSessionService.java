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
 * Mimics the authlib 2.1.28 path used by Minecraft 1.16.5: the signature check
 * is inline in getTextures(GameProfile, boolean) instead of living in a
 * separate secure-property getter.
 */
public class FakeLegacyInlineSessionService {
    public Map<MinecraftProfileTexture.Type, MinecraftProfileTexture> getTextures(
            GameProfile profile, boolean requireSecure) {
        Map<MinecraftProfileTexture.Type, MinecraftProfileTexture> result =
                new EnumMap<MinecraftProfileTexture.Type, MinecraftProfileTexture>(MinecraftProfileTexture.Type.class);
        for (Property property : profile.getProperties().get("textures")) {
            if (requireSecure && !property.hasSignature()) {
                throw new IllegalStateException("Signature is missing from textures payload");
            }
            Map<String, Object> payload;
            try {
                payload = MiniJson.parseObject(new String(
                        Base64.getDecoder().decode(property.getValue()), StandardCharsets.UTF_8));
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
}
