package com.mojang.authlib.minecraft;

import com.jerrycraft.skinagent.util.MiniJson;
import com.mojang.authlib.GameProfile;
import com.mojang.authlib.SignatureState;
import com.mojang.authlib.properties.Property;
import com.mojang.authlib.yggdrasil.TextureUrlChecker;

import java.nio.charset.StandardCharsets;
import java.util.Base64;
import java.util.Collection;
import java.util.EnumMap;
import java.util.Map;

/**
 * Mimics authlib 6+ packed textures: getPackedTextures returns the raw
 * textures property, unpackTextures verifies the whitelist, parses the JSON
 * and returns an (unsigned, in this fake) MinecraftProfileTextures.
 */
public class FakeModernSessionService {
    public Property getPackedTextures(GameProfile profile) {
        Collection<Property> properties = profile.getProperties().get("textures");
        for (Property property : properties) {
            return property;
        }
        return null;
    }

    public MinecraftProfileTextures unpackTextures(Property property) {
        if (property == null) {
            return MinecraftProfileTextures.EMPTY;
        }
        Map<String, Object> payload;
        try {
            payload = MiniJson.parseObject(new String(
                    Base64.getDecoder().decode(property.getValue()), StandardCharsets.UTF_8));
        } catch (RuntimeException invalid) {
            return MinecraftProfileTextures.EMPTY;
        }
        Object texturesObject = payload.get("textures");
        if (!(texturesObject instanceof Map)) {
            return MinecraftProfileTextures.EMPTY;
        }
        Map<MinecraftProfileTexture.Type, MinecraftProfileTexture> parsed =
                new EnumMap<MinecraftProfileTexture.Type, MinecraftProfileTexture>(MinecraftProfileTexture.Type.class);
        for (Map.Entry<?, ?> entry : ((Map<?, ?>) texturesObject).entrySet()) {
            if (!(entry.getValue() instanceof Map)) {
                return MinecraftProfileTextures.EMPTY;
            }
            Object url = ((Map<?, ?>) entry.getValue()).get("url");
            if (!(url instanceof String)) {
                return MinecraftProfileTextures.EMPTY;
            }
            if (!TextureUrlChecker.isAllowedTextureDomain((String) url)) {
                return MinecraftProfileTextures.EMPTY;
            }
            MinecraftProfileTexture.Type type;
            try {
                type = MinecraftProfileTexture.Type.valueOf(String.valueOf(entry.getKey()));
            } catch (IllegalArgumentException unknownType) {
                continue;
            }
            parsed.put(type, new MinecraftProfileTexture((String) url, null));
        }
        if (parsed.isEmpty()) {
            return MinecraftProfileTextures.EMPTY;
        }
        return new MinecraftProfileTextures(
                parsed.get(MinecraftProfileTexture.Type.SKIN),
                parsed.get(MinecraftProfileTexture.Type.CAPE),
                parsed.get(MinecraftProfileTexture.Type.ELYTRA),
                SignatureState.UNSIGNED);
    }

    public MinecraftProfileTextures getTextures(GameProfile profile) {
        Property packed = getPackedTextures(profile);
        return packed == null ? MinecraftProfileTextures.EMPTY : unpackTextures(packed);
    }
}
