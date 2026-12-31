package com.jerrycraft.skinagent.tools;

import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.PngSkinInspector;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.skin.SkinModel;

import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.LinkedHashMap;
import java.util.Map;

/**
 * Small manual helper for trying the prototype without Minecraft:
 *
 * <pre>
 * java -cp dist/skin-agent.jar com.jerrycraft.skinagent.tools.SkinTool \
 *      import --user Steve --file Steve.png [--kind skin|cape] [--cache DIR]
 * java -cp dist/skin-agent.jar com.jerrycraft.skinagent.tools.SkinTool list [--cache DIR]
 * </pre>
 */
public final class SkinTool {
    private SkinTool() {
    }

    public static void main(String[] args) throws Exception {
        if (args.length == 0) {
            usage();
            System.exit(2);
        }
        String command = args[0];
        Map<String, String> options = new LinkedHashMap<String, String>();
        for (int i = 1; i < args.length; i++) {
            String arg = args[i];
            if (!arg.startsWith("--") || i + 1 >= args.length) {
                usage();
                System.exit(2);
            }
            options.put(arg.substring(2), args[++i]);
        }
        // The agent's cache is an auto-deleted version-local temporary dir;
        // this manual CLI therefore always needs an explicit directory.
        Path cache = Paths.get(required(options, "cache"));
        SkinCatalog catalog = new SkinCatalog(cache);
        if ("import".equals(command)) {
            String username = required(options, "user");
            String file = required(options, "file");
            AssetKind kind = options.containsKey("kind") ? AssetKind.fromWireName(options.get("kind")) : AssetKind.SKIN;
            if (kind == null) {
                throw new IllegalArgumentException("--kind must be 'skin' or 'cape'");
            }
            byte[] png = Files.readAllBytes(Paths.get(file));
            String hash = catalog.importAsset(kind, username, png);
            System.out.println("imported " + kind.wireName() + " for " + username);
            System.out.println("sha256=" + hash);
            System.out.println("blob=" + catalog.blobPath(kind, hash));
            if (kind == AssetKind.SKIN) {
                SkinModel model = PngSkinInspector.detectModel(png);
                System.out.println("model=" + model);
            }
        } else if ("list".equals(command)) {
            System.out.println("cache=" + catalog.root());
            for (AssetKind kind : AssetKind.values()) {
                System.out.println(kind.wireName() + ":");
                for (Map.Entry<String, String> entry : catalog.snapshot(kind).entrySet()) {
                    System.out.println("  " + entry.getKey() + " -> " + entry.getValue()
                            + " (blob " + (catalog.hasBlob(kind, entry.getValue()) ? "present" : "missing") + ")");
                }
            }
        } else {
            usage();
            System.exit(2);
        }
    }

    private static String required(Map<String, String> options, String key) {
        String value = options.get(key);
        if (value == null || value.isEmpty()) {
            throw new IllegalArgumentException("missing --" + key);
        }
        return value;
    }

    private static void usage() {
        System.err.println("usage:");
        System.err.println("  SkinTool import --cache <dir> --user <name> --file <png> [--kind skin|cape]");
        System.err.println("  SkinTool list --cache <dir>");
    }
}
