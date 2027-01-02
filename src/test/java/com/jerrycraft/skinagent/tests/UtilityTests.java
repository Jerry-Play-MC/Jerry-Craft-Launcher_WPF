package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.agent.AgentConfig;
import com.jerrycraft.skinagent.agent.AgentContext;
import com.jerrycraft.skinagent.agent.AgentMain;
import com.jerrycraft.skinagent.agent.AgentVersion;
import com.jerrycraft.skinagent.agent.LocalSkinPolicy;
import com.jerrycraft.skinagent.agent.OfflineLanAuthFix;
import com.jerrycraft.skinagent.agent.OfflineSocialFix;
import com.jerrycraft.skinagent.agent.SkinAgent;
import com.jerrycraft.skinagent.hook.AuthlibHooks;
import com.jerrycraft.skinagent.mapping.MappingLocator;
import com.jerrycraft.skinagent.mapping.MappingResolver;
import com.jerrycraft.skinagent.mapping.MojangMappingDownloader;
import com.jerrycraft.skinagent.mapping.ProguardMapping;
import com.jerrycraft.skinagent.refresh.RefreshPlanner;
import com.jerrycraft.skinagent.skin.AssetKind;
import com.jerrycraft.skinagent.skin.HashUtil;
import com.jerrycraft.skinagent.skin.PngSkinInspector;
import com.jerrycraft.skinagent.skin.SkinCatalog;
import com.jerrycraft.skinagent.skin.SkinModel;
import com.jerrycraft.skinagent.util.MiniJson;
import com.jerrycraft.skinagent.version.DeobfuscationPolicy;
import com.jerrycraft.skinagent.version.GameVersion;
import com.jerrycraft.skinagent.version.VanillaVersion;
import com.jerrycraft.skinagent.version.VersionProbe;

import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.io.ByteArrayOutputStream;
import java.io.PrintStream;
import java.util.Arrays;
import java.util.Collections;
import java.util.List;
import java.util.Map;

import static com.jerrycraft.skinagent.tests.TestSupport.check;
import static com.jerrycraft.skinagent.tests.TestSupport.equal;
import static com.jerrycraft.skinagent.tests.TestSupport.expectThrows;

final class UtilityTests {
    private UtilityTests() {
    }

    static void miniJsonRoundTrip() {
        String text = "{\"a\":1,\"b\":[true,false,null,\"x\\n\\u4e2d\"],\"c\":{\"n\":-2.5e2}}";
        Map<String, Object> root = MiniJson.parseObject(text);
        equal(1L, root.get("a"), "integer parse");
        List<?> list = (List<?>) root.get("b");
        equal(Boolean.TRUE, list.get(0), "bool");
        equal("x\n中", list.get(3), "escape + unicode");
        Map<?, ?> c = (Map<?, ?>) root.get("c");
        equal(-250.0, c.get("n"), "floating parse");
        String serialized = MiniJson.stringify(root);
        Map<String, Object> again = MiniJson.parseObject(serialized);
        equal("x\n中", ((List<?>) again.get("b")).get(3), "round trip");
        check(MiniJson.stringify("a\"b\\c").equals("\"a\\\"b\\\\c\""), "string escaping");
        expectThrows(RuntimeException.class, () -> MiniJson.parse("{bad"), "invalid JSON rejected");
    }

    static void proguardBidirectionalMapping() {
        List<String> lines = Arrays.asList(
                "# Mojang style client mapping",
                "net.minecraft.client.multiplayer.PlayerInfo -> cbb:",
                "    java.lang.String field_123 -> a",
                "    public void method_456(net.minecraft.client.Minecraft, int) -> b",
                "    int plainField -> field_99 # trailing comment",
                "com.example.Other -> d.e:",
                "    boolean flag -> z"
        );
        ProguardMapping mapping = ProguardMapping.parseLines(lines);
        equal(2, mapping.classCount(), "class count");
        equal(1, mapping.methodCount(), "method count");
        equal(3, mapping.fieldCount(), "field count");
        equal("cbb", mapping.obfuscatedClass("net.minecraft.client.multiplayer.PlayerInfo"), "readable -> obfuscated");
        equal("net.minecraft.client.multiplayer.PlayerInfo", mapping.readableClass("cbb"), "obfuscated -> readable");
        ProguardMapping.ClassMapping playerInfo = mapping.readable("net.minecraft.client.multiplayer.PlayerInfo");
        equal("a", playerInfo.fieldToObfuscated("field_123"), "field forward");
        equal("field_123", playerInfo.fieldToReadable("a"), "field reverse");
        equal("b", playerInfo.methodToObfuscated("method_456"), "method forward");
        equal("method_456", playerInfo.methodToReadable("b"), "method reverse");
        equal("field_99", playerInfo.fieldToObfuscated("plainField"), "plain field");
        equal("d.e", mapping.obfuscatedClass("com.example.Other"), "second class");
        equal(null, mapping.obfuscatedClass("does.not.Exist"), "unknown class");
    }

    static void mappingResolverModes() {
        ProguardMapping mapping = ProguardMapping.parseLines(Arrays.asList(
                "net.minecraft.client.multiplayer.PlayerInfo -> cbb:",
                "    void reload() -> q"
        ));
        MappingResolver obf = MappingResolver.proguard(mapping);
        equal("cbb", obf.resolveClass("net.minecraft.client.multiplayer.PlayerInfo").orElse(null), "proguard class");
        equal("q", obf.resolveMethod("net.minecraft.client.multiplayer.PlayerInfo", "reload").orElse(null), "proguard method");
        MappingResolver deobf = MappingResolver.deobfuscated();
        equal("net.minecraft.client.multiplayer.PlayerInfo",
                deobf.resolveClass("net.minecraft.client.multiplayer.PlayerInfo").orElse(null), "deobf identity");
        MappingResolver none = MappingResolver.authlibOnly();
        check(!none.resolveClass("net.minecraft.client.multiplayer.PlayerInfo").isPresent(), "missing mapping unavailable");
        check(!none.canResolveClientClasses(), "authlib-only cannot resolve client classes");
    }

    static void versionProbeFromArgumentsAndClasspath() throws Exception {
        Path gameDir = Files.createTempDirectory("skin-agent-version-test");
        try {
            Path versionDir = gameDir.resolve("versions").resolve("1.21.11");
            Files.createDirectories(versionDir);
            Files.write(versionDir.resolve("client.txt"), "a.B -> c:\n".getBytes(StandardCharsets.UTF_8));
            String cp = versionDir.resolve("1.21.11.jar").toString() + java.io.File.pathSeparator
                    + gameDir.resolve("libraries").resolve("some-library.jar");
            GameVersion version = VersionProbe.probe(
                    Arrays.asList("--username", "Steve", "--version", "1.21.11", "--assetIndex", "17"), cp);
            equal("1.21.11", version.id(), "id from --version");
            equal("--version", version.source(), "source");
            check(!version.deobfuscated(), "1.21.11 is obfuscated");
            check(!version.labyMod(), "not LabyMod");

            GameVersion fromClasspath = VersionProbe.probe(Collections.<String>emptyList(), cp);
            equal("1.21.11", fromClasspath.id(), "id from classpath");
            equal("classpath", fromClasspath.source(), "classpath source");
            check(fromClasspath.versionDirectory() != null, "version dir from classpath");

            GameVersion fromAssetIndex = VersionProbe.probe(
                    Arrays.asList("--assetIndex", "1.19.4"), "");
            equal("1.19.4", fromAssetIndex.id(), "fallback asset index");
            equal("--assetIndex", fromAssetIndex.source(), "asset index source");

            GameVersion noMapping = VersionProbe.probe(
                    Arrays.asList("--version", "1.16.5"), "");
            check(!noMapping.deobfuscated(), "no mapping is still obfuscated");

            GameVersion modern = VersionProbe.probe(
                    Arrays.asList("--version", "26.2", "--assetIndex", "30"), cp);
            check(modern.deobfuscated(), "26.2 is deobfuscated");

            GameVersion labyMod = VersionProbe.probe(
                    Arrays.asList("--version", "LabyMod-4-26.2-production"), "");
            check(labyMod.labyMod(), "LabyMod detected from version id");
            check(labyMod.deobfuscated(), "LabyMod 26.2 still deobfuscated");
        } finally {
            TestSupport.deleteRecursively(gameDir);
        }
    }

    static void deobfuscationBoundary() {
        check(!DeobfuscationPolicy.isDeobfuscated("1.21.11"), "1.21.11 old");
        check(!DeobfuscationPolicy.isDeobfuscated("25.9"), "25.9 old");
        check(!DeobfuscationPolicy.isDeobfuscated("26.0"), "26.0 old");
        check(DeobfuscationPolicy.isDeobfuscated("26.1"), "26.1 boundary");
        check(DeobfuscationPolicy.isDeobfuscated("26.1.1"), "26.1.1");
        check(DeobfuscationPolicy.isDeobfuscated("26.2"), "26.2");
        check(DeobfuscationPolicy.isDeobfuscated("26.2-forge-65.1.1"), "loader suffix");
        check(DeobfuscationPolicy.isDeobfuscated("LabyMod-4-26.2-production"), "labymod version");
        check(!DeobfuscationPolicy.isDeobfuscated("26w45a"), "unrecognised snapshot id stays obfuscated");
        check(!DeobfuscationPolicy.isDeobfuscated("unknown"), "unknown");
    }

    static void versionedMappingFileNameUsesVanillaGameVersion() throws Exception {
        Path gameRoot = Files.createTempDirectory("skin-agent-vanilla-version-test-");
        try {
            String forgeId = "1.21.11-61.2.6";
            Path forgeDir = gameRoot.resolve("versions").resolve(forgeId);
            Files.createDirectories(forgeDir);
            Files.write(forgeDir.resolve(forgeId + ".json"), Collections.singletonList(
                    "{\"id\":\"" + forgeId + "\",\"mainClass\":\"net.minecraftforge.bootstrap.ForgeBootstrap\","
                            + "\"libraries\":[{\"name\":\"net.minecraftforge:forge:" + forgeId + ":universal\"}]}"),
                    StandardCharsets.UTF_8);
            GameVersion forge = VersionProbe.probe(Arrays.asList(
                    "--version", forgeId, "--gameDir", gameRoot.toString()), "");
            equal(forgeId, forge.id(), "instance id keeps the Forge build");
            equal("1.21.11", forge.vanillaVersion(), "Forge instance resolves to the vanilla game version");
            equal("1.21.11.txt", MappingLocator.mappingFileName(forge.vanillaVersion()),
                    "mapping file is named after the vanilla version");

            String fabricId = "fabric-loader-0.16.14-1.21.11";
            Path fabricDir = gameRoot.resolve("versions").resolve(fabricId);
            Files.createDirectories(fabricDir);
            Files.write(fabricDir.resolve(fabricId + ".json"), Collections.singletonList(
                    "{\"id\":\"" + fabricId + "\",\"inheritsFrom\":\"1.21.11\"}"), StandardCharsets.UTF_8);
            GameVersion fabric = VersionProbe.probe(Arrays.asList(
                    "--version", fabricId, "--gameDir", gameRoot.toString()), "");
            equal("1.21.11", fabric.vanillaVersion(), "version JSON inheritsFrom supplies the vanilla version");

            equal("1.21.11", VanillaVersion.extractFromVersionName("fabric-loader-0.16.14-1.21.11"),
                    "loader segments are stripped when no JSON metadata is available");
            equal("1.21.11-pre1", VanillaVersion.extractFromVersionName("1.21.11-pre1-forge-61.2.6"),
                    "pre-release suffix is retained");
            equal("25w45a", VanillaVersion.extractFromVersionName("25w45a-forge-52.0.1"),
                    "snapshot id is retained");
            equal(null, VanillaVersion.extractFromVersionName("unknown"),
                    "unknown ids never invent a version");
            equal(null, MappingLocator.mappingFileName("../1.21.11"),
                    "path-like mapping names are rejected");
        } finally {
            TestSupport.deleteRecursively(gameRoot);
        }
    }

    static void pngModelAndAlphaInspection() throws Exception {
        byte[] classic = TestSupport.classicSkin(0x336699);
        byte[] slim = TestSupport.slimSkin(0x996633);
        byte[] legacy = TestSupport.legacySkin(0x112233);
        equal(SkinModel.CLASSIC, PngSkinInspector.detectModel(classic), "classic detection");
        equal(SkinModel.SLIM, PngSkinInspector.detectModel(slim), "slim detection");
        equal(SkinModel.CLASSIC, PngSkinInspector.detectModel(legacy), "64x32 always classic");
        PngSkinInspector.PngImage image = PngSkinInspector.decode(slim);
        equal(64, image.width(), "width");
        equal(64, image.height(), "height");
        equal(0, image.alphaAt(54, 20), "fourth arm column transparent");
        equal(255, image.alphaAt(55, 20), "next column opaque");
        equal(255, PngSkinInspector.decode(classic).alphaAt(54, 20), "classic column opaque");
        // A single opaque pixel in the column means the 4th-column padding is used.
        byte[] mostlySlim = TestSupport.slimSkin(0x123456);
        java.awt.image.BufferedImage modified = javax.imageio.ImageIO.read(new java.io.ByteArrayInputStream(mostlySlim));
        modified.setRGB(54, 25, 0xffffffff);
        java.io.ByteArrayOutputStream out = new java.io.ByteArrayOutputStream();
        javax.imageio.ImageIO.write(modified, "png", out);
        equal(SkinModel.CLASSIC, PngSkinInspector.detectModel(out.toByteArray()), "one opaque pixel marks classic");
        expectThrows(IllegalArgumentException.class,
                () -> PngSkinInspector.detectModel(TestSupport.skinPng(32, 32, 0, false)),
                "unsupported dimensions rejected");
        expectThrows(IllegalArgumentException.class,
                () -> PngSkinInspector.detectModel("not a png".getBytes(StandardCharsets.UTF_8)),
                "garbage rejected");

        // Palette-indexed PNGs (color type 3, PLTE + tRNS) are common for skins.
        java.awt.image.BufferedImage source = javax.imageio.ImageIO.read(
                new java.io.ByteArrayInputStream(classic));
        java.awt.image.BufferedImage indexed = new java.awt.image.BufferedImage(
                source.getWidth(), source.getHeight(), java.awt.image.BufferedImage.TYPE_BYTE_INDEXED);
        java.awt.Graphics2D graphics = indexed.createGraphics();
        graphics.setComposite(java.awt.AlphaComposite.Src);
        graphics.drawImage(source, 0, 0, null);
        graphics.dispose();
        java.io.ByteArrayOutputStream indexedOut = new java.io.ByteArrayOutputStream();
        javax.imageio.ImageIO.write(indexed, "png", indexedOut);
        byte[] indexedBytes = indexedOut.toByteArray();
        equal(3, indexedBytes[25] & 0xff, "palette fixture is PNG colour type 3");
        equal(SkinModel.CLASSIC, PngSkinInspector.detectModel(indexedBytes), "palette PNG is decoded");
    }

    static void positionalAgentArguments() {
        Path tmp = Paths.get(System.getProperty("java.io.tmpdir"), "skin agent test");
        Path skinPath = tmp.resolve("my=skin.png");
        Path capePath = tmp.resolve("my cape.png");
        Path cachePath = tmp.resolve(".JCLSkinAgent");

        AgentConfig cacheOnly = AgentConfig.fromAgentArgs(cachePath.toString());
        equal(cachePath.toAbsolutePath().normalize(), cacheOnly.cacheDir(), "first positional argument is the cache path");
        equal(null, cacheOnly.skinFile(), "cache-only: no skin path");
        equal(null, cacheOnly.capeFile(), "cache-only: no cape path");
        check(cacheOnly.temporaryCacheDir(), "positional cache is auto-managed");
        check(cacheOnly.syncEnabled(), "cache-only: LAN sync still enabled");
        check(cacheOnly.downloadMappings(), "official mapping auto-download is on by default");
        equal(MojangMappingDownloader.DEFAULT_VERSION_MANIFEST_URL, cacheOnly.mappingManifestUrl(),
                "official Mojang version manifest is the default source");

        AgentConfig allThree = AgentConfig.fromAgentArgs(cachePath + "|" + skinPath + "|" + capePath);
        equal(cachePath.toAbsolutePath().normalize(), allThree.cacheDir(), "pipe: cache path first");
        equal(skinPath.toAbsolutePath().normalize(), allThree.skinFile(), "pipe: skin path second");
        equal(capePath.toAbsolutePath().normalize(), allThree.capeFile(), "pipe: cape path third");
        check(allThree.temporaryCacheDir(), "three positional paths keep temporary cache");

        AgentConfig semicolon = AgentConfig.fromAgentArgs("  \"" + cachePath + ";" + skinPath + "\"  ");
        equal(cachePath.toAbsolutePath().normalize(), semicolon.cacheDir(), "semicolon/quoted: cache first");
        equal(skinPath.toAbsolutePath().normalize(), semicolon.skinFile(), "semicolon: skin second");
        equal(null, semicolon.capeFile(), "omitted third: cape null");

        AgentConfig emptySkin = AgentConfig.fromAgentArgs(cachePath + "||" + capePath);
        equal(cachePath.toAbsolutePath().normalize(), emptySkin.cacheDir(), "empty skin slot: cache");
        equal(null, emptySkin.skinFile(), "empty skin slot leaves skin unset");
        equal(capePath.toAbsolutePath().normalize(), emptySkin.capeFile(), "cape can be supplied with empty skin slot");

        AgentConfig legacy = AgentConfig.fromAgentArgs("cacheDir=" + cachePath + ";sync=false");
        check(!legacy.syncEnabled(), "legacy key=value debugging form still works");
        equal(cachePath.toAbsolutePath().normalize(), legacy.cacheDir(), "legacy cacheDir value");
        check(!legacy.temporaryCacheDir(), "legacy cacheDir stays a persistent override");

        equal(null, AgentConfig.defaults().skinFile(), "no skin file unless supplied");
        equal(null, AgentConfig.defaults().capeFile(), "no cape file unless supplied");
        expectThrows(IllegalArgumentException.class, () -> AgentConfig.fromAgentArgs(null),
                "no arguments is invalid: cache directory is required");
        expectThrows(IllegalArgumentException.class, () -> AgentConfig.fromAgentArgs(""),
                "empty arguments is invalid: cache directory is required");
        expectThrows(IllegalArgumentException.class, () -> AgentConfig.fromAgentArgs("|" + skinPath),
                "empty first slot is invalid");
        expectThrows(IllegalArgumentException.class,
                () -> AgentConfig.fromAgentArgs(cachePath + "|" + skinPath + "|" + capePath + "|extra"),
                "more than three positional arguments is invalid");

        Map<String, String> options = VersionProbe.parseOptions(
                Arrays.asList("--username", "Steve", "--version", "26.2"));
        equal("Steve", options.get("--username"), "--username is read from game arguments");
    }

    static void legacyOfflineSocialFixPolicyAndConfig() {
        Path cachePath = Paths.get(System.getProperty("java.io.tmpdir"), "skin agent test", ".JCLSkinAgent");
        equal(OfflineSocialFix.MODE_AUTO, AgentConfig.fromAgentArgs(cachePath.toString()).offlineSocialFix(),
                "offline social fix defaults to automatic");
        equal(OfflineSocialFix.MODE_FORCE,
                AgentConfig.fromAgentArgs("cacheDir=" + cachePath + ";offlineSocialFix=true").offlineSocialFix(),
                "true enables forced offline social fix for 1.16.4/1.16.5");
        equal(OfflineSocialFix.MODE_OFF,
                AgentConfig.fromAgentArgs("cacheDir=" + cachePath + ";offlineSocialFix=false").offlineSocialFix(),
                "false disables the offline social fix");
        expectThrows(IllegalArgumentException.class,
                () -> AgentConfig.fromAgentArgs("cacheDir=" + cachePath + ";offlineSocialFix=maybe"),
                "invalid offline social fix mode is rejected");

        check(OfflineSocialFix.isAffectedVersion("1.16.4"), "1.16.4 is affected");
        check(OfflineSocialFix.isAffectedVersion("1.16.5"), "1.16.5 is affected");
        check(!OfflineSocialFix.isAffectedVersion("1.16.3"), "1.16.3 predates social interactions");
        check(!OfflineSocialFix.isAffectedVersion("1.16.6"), "unknown patch release is not targeted");
        check(!OfflineSocialFix.isAffectedVersion("1.17"), "1.17 ships fixed authlib");
        check(!OfflineSocialFix.isAffectedVersion("1.21.11"), "modern versions are not targeted");
        check(!OfflineSocialFix.isAffectedVersion("26.2"), "26.x is not targeted");
        check(!OfflineSocialFix.isAffectedVersion(null), "unknown version is not targeted");

        List<String> placeholder = Arrays.asList("--accessToken", "0", "--userType", "legacy");
        List<String> noToken = Arrays.asList("--username", "Steve", "--version", "1.16.5");
        List<String> online = Arrays.asList("--accessToken", "eyJhbGciOiJIUzI1NiJ9.payload.signature",
                "--userType", "msa");
        check(OfflineSocialFix.isOfflineSession(placeholder), "token 0 is an offline placeholder");
        check(OfflineSocialFix.isOfflineSession(noToken), "absent token is offline");
        check(!OfflineSocialFix.isOfflineSession(online), "real-looking online token is not offline");
        check(OfflineSocialFix.shouldApply("auto", "1.16.5", placeholder), "auto mode fixes offline 1.16.5");
        check(!OfflineSocialFix.shouldApply("auto", "1.16.5", online), "auto mode leaves online 1.16.5 alone");
        check(OfflineSocialFix.shouldApply("force", "1.16.5", online),
                "force mode supports offline launchers that use a fake non-placeholder token");
        check(!OfflineSocialFix.shouldApply("force", "1.17", placeholder),
                "force mode still never targets unaffected game versions");
        check(!OfflineSocialFix.shouldApply("off", "1.16.5", placeholder), "off mode disables the fix");
        check(!OfflineSocialFix.shouldApply("auto", "1.16.3", placeholder), "1.16.3 is never targeted");
    }

    static void legacyOfflineLanAuthPolicyAndConfig() {
        Path cachePath = Paths.get(System.getProperty("java.io.tmpdir"), "skin agent test", ".JCLSkinAgent");
        check(AgentConfig.defaults().offlineLanAuthFix(),
                "offline LAN authentication fallback is enabled by default");
        check(!AgentConfig.fromAgentArgs("cacheDir=" + cachePath + ";offlineLanAuthFix=false")
                        .offlineLanAuthFix(),
                "offlineLanAuthFix=false disables the LAN fast-fallback");

        List<String> offlineClient = Arrays.asList(
                "--username", "TestBot_12345", "--accessToken", "0",
                "--userType", "legacy", "--version", "1.12.2");
        List<String> noTokenClient = Arrays.asList(
                "--username", "TestBot_12345", "--version", "1.12.2");
        List<String> onlineClient = Arrays.asList(
                "--username", "TestBot_12345",
                "--accessToken", "eyJhbGciOiJIUzI1NiJ9.payload.signature",
                "--userType", "msa", "--version", "1.12.2");
        List<String> dedicatedServer = Arrays.asList(
                "--accessToken", "0", "--gameDir", ".", "nogui");

        check(OfflineLanAuthFix.isAffectedVersion("1.12.2"), "1.12.2 is targeted");
        check(!OfflineLanAuthFix.isAffectedVersion("1.16.5"), "1.16.5 is not targeted");
        check(!OfflineLanAuthFix.isAffectedVersion(null), "unknown version is not targeted");
        check(OfflineLanAuthFix.shouldApply(true, "1.12.2", offlineClient),
                "clearly offline 1.12.2 client gets the LAN fast-fallback");
        check(OfflineLanAuthFix.shouldApply(true, "1.12.2", noTokenClient),
                "missing token offline 1.12.2 client gets the LAN fast-fallback");
        check(!OfflineLanAuthFix.shouldApply(true, "1.12.2", onlineClient),
                "online-token 1.12.2 client keeps the original verification path");
        check(!OfflineLanAuthFix.shouldApply(false, "1.12.2", offlineClient),
                "explicitly disabled LAN fast-fallback stays off");
        check(!OfflineLanAuthFix.shouldApply(true, "1.16.5", offlineClient),
                "other game versions are never targeted");
        check(!OfflineLanAuthFix.shouldApply(true, "1.12.2", dedicatedServer),
                "dedicated-server launch without --username is never targeted");
        check(!OfflineLanAuthFix.shouldApply(true, null, offlineClient),
                "unknown vanilla version is never targeted");
    }

    static void agentVersionCli() throws Exception {
        String shortFlag = captureVersionOutput("-version");
        equal(AgentVersion.VERSION + System.lineSeparator(), shortFlag,
                "-version prints only the internal version and a newline");
        equal(AgentVersion.VERSION, shortFlag.trim(), "short flag version value");

        String longFlag = captureVersionOutput("--version");
        equal(shortFlag, longFlag, "--version behaves like -version");
        check(AgentVersion.VERSION.matches("[0-9]+(\\.[0-9]+)+"),
                "internal version has a dotted numeric form");
    }

    private static String captureVersionOutput(String flag) throws Exception {
        PrintStream oldOut = System.out;
        ByteArrayOutputStream bytes = new ByteArrayOutputStream();
        PrintStream capture = new PrintStream(bytes, true, "UTF-8");
        try {
            System.setOut(capture);
            equal(0, AgentMain.run(new String[] { flag }), "version query exit code");
            capture.flush();
        } finally {
            System.setOut(oldOut);
            capture.close();
        }
        return new String(bytes.toByteArray(), StandardCharsets.UTF_8);
    }

    static void localSkinPolicyAllowsOnlyOfflineLegacySessions() {
        check(LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "0", "--userType", "legacy")),
                "placeholder token + legacy user type is clearly offline");
        check(LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "0")),
                "placeholder token without user type keeps offline compatibility");
        check(LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList("--username", "Steve")),
                "missing token without user type keeps the existing legacy offline behavior");

        check(!LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "msa-live-token", "--userType", "msa")),
                "Microsoft account token always disables local skins");
        check(!LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "real-token", "--userType", "legacy")),
                "real session token disables local skins even with legacy user type");
        check(!LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "0", "--userType", "msa")),
                "msa user type disables local skins even if the token looks like a placeholder");
        check(!LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "0", "--userType", "MSA")),
                "user type comparison is case-insensitive");
        check(!LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "0", "--userType", "mojang")),
                "Mojang premium user type disables local skins");
        check(!LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--accessToken", "0", "--userType", "future-online-type")),
                "unknown user types fail closed");
        check(!LocalSkinPolicy.isLocalSkinAllowed(Arrays.asList(
                        "--username", "Steve", "--session", "real-session-token", "--userType", "legacy")),
                "non-placeholder --session token disables local skins");
    }

    static void bootstrapBindsSkinAndCapeToLaunchUsername() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-bind-test-");
        Path skinFile = dir.resolve("my skin.png");
        Path capeFile = dir.resolve("my cape.png");
        Path cacheDir = dir.resolve("cache");
        byte[] skin = TestSupport.classicSkin(0x336699);
        byte[] cape = TestSupport.slimSkin(0x123456);
        Files.write(skinFile, skin);
        Files.write(capeFile, cape);
        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        System.setProperty("sun.java.command",
                "net.minecraft.client.main.Main --username Steve --version 26.2 --accessToken 0 --userType legacy");
        System.clearProperty("skinagent.cacheDir");
        System.setProperty("skinagent.sync", "false");
        System.setProperty("skinagent.version", "26.2");
        AgentContext context = null;
        try {
            // Positional arguments: cacheDir | skin | cape; the username comes from --username.
            context = SkinAgent.bootstrap(cacheDir + "|" + skinFile + "|" + capeFile, null);
            String expectedSkinHash = HashUtil.sha256Hex(skin);
            String expectedCapeHash = HashUtil.sha256Hex(cape);
            equal(cacheDir.toAbsolutePath().normalize(), context.catalog().root(), "first argument is the cache directory");
            check(context.config().temporaryCacheDir(), "positional cache is hidden temporary cache");
            equal(expectedSkinHash, context.catalog().hashFor(AssetKind.SKIN, "Steve"),
                    "second positional argument is bound as the launch user's skin");
            equal(expectedCapeHash, context.catalog().hashFor(AssetKind.CAPE, "Steve"),
                    "third positional argument is bound as the launch user's cape");
            check(context.catalog().hasBlob(AssetKind.SKIN, expectedSkinHash), "imported skin blob exists");
            check(context.catalog().hasBlob(AssetKind.CAPE, expectedCapeHash), "imported cape blob exists");
            equal(null, context.catalog().hashFor(AssetKind.SKIN, "Alex"), "no username argument was needed");
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            TestSupport.deleteRecursively(dir);
        }
    }

    static void bootstrapUsesFirstPositionalCacheDirectory() throws Exception {
        Path gameRoot = Files.createTempDirectory("skin-agent-first-arg-test-");
        Path versionDir = gameRoot.resolve("versions").resolve("26.2");
        Files.createDirectories(versionDir);
        Path skinFile = gameRoot.resolve("my skin.png");
        byte[] skin = TestSupport.classicSkin(0x336699);
        Files.write(skinFile, skin);
        Path customCache = gameRoot.resolve("custom location").resolve(".JCLSkinAgent");
        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        System.setProperty("sun.java.command",
                "net.minecraft.client.main.Main --username Steve --version 26.2 --gameDir \"" + gameRoot
                        + "\" --accessToken 0 --userType legacy");
        System.clearProperty("skinagent.cacheDir");
        System.setProperty("skinagent.sync", "false");
        System.clearProperty("skinagent.version");
        AgentContext context = null;
        try {
            context = SkinAgent.bootstrap(customCache + "|" + skinFile, null);
            equal(customCache.toAbsolutePath().normalize(), context.catalog().root(),
                    "first positional argument selects the cache directory");
            check(context.config().temporaryCacheDir(), "first argument cache remains auto-managed");
            check(!Files.exists(versionDir.resolve(".JCLSkinAgent")),
                    "a different implicit cache is not created");
            equal(HashUtil.sha256Hex(skin), context.catalog().hashFor(AssetKind.SKIN, "Steve"),
                    "skin bound in the custom temporary cache");
            if (System.getProperty("os.name", "").toLowerCase().contains("win")) {
                equal(Boolean.TRUE, Files.getAttribute(customCache, "dos:hidden", java.nio.file.LinkOption.NOFOLLOW_LINKS),
                        "custom temporary cache is marked hidden");
            }
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            TestSupport.deleteRecursively(gameRoot);
        }
    }

    static void bootstrapCacheOnlyStartsWithoutLocalAssetImport() throws Exception {
        Path gameRoot = Files.createTempDirectory("skin-agent-cache-only-test-");
        Path versionDir = gameRoot.resolve("versions").resolve("26.2");
        Files.createDirectories(versionDir);
        Path cacheDir = versionDir.resolve(".JCLSkinAgent");
        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        System.setProperty("sun.java.command",
                "net.minecraft.client.main.Main --username Alice --version 26.2 --gameDir \"" + gameRoot
                        + "\" --accessToken 0 --userType legacy");
        System.clearProperty("skinagent.cacheDir");
        System.setProperty("skinagent.sync", "false");
        System.clearProperty("skinagent.version");
        AgentContext context = null;
        try {
            // Cache directory is the only (required) positional argument.
            context = SkinAgent.bootstrap(cacheDir.toString(), null);
            equal(cacheDir.toAbsolutePath().normalize(), context.catalog().root(),
                    "first argument selects the cache directory");
            equal(null, context.config().skinFile(), "cache-only: skinFile is null");
            equal(null, context.config().capeFile(), "cache-only: capeFile is null");
            check(context.catalog().snapshot(AssetKind.SKIN).isEmpty(), "no local skin is imported");
            check(context.catalog().snapshot(AssetKind.CAPE).isEmpty(), "no local cape is imported");
            if (System.getProperty("os.name", "").toLowerCase().contains("win")) {
                equal(Boolean.TRUE, Files.getAttribute(context.catalog().root(), "dos:hidden",
                        java.nio.file.LinkOption.NOFOLLOW_LINKS), "cache-only cache is hidden");
            }
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            TestSupport.deleteRecursively(gameRoot);
        }
    }

    static void bootstrapIgnoresSkinFilesForPremiumSession() throws Exception {
        Path dir = Files.createTempDirectory("skin-agent-premium-bootstrap-test-");
        Path skinFile = dir.resolve("premium skin.png");
        Path capeFile = dir.resolve("premium cape.png");
        Path cacheDir = dir.resolve("cache");
        Files.write(skinFile, TestSupport.classicSkin(0x778899));
        Files.write(capeFile, TestSupport.slimSkin(0x445566));

        // A shared cache can still contain assets from an earlier offline
        // launch; a premium launch must neither import the new files nor use
        // those cached assets.
        SkinCatalog cached = new SkinCatalog(cacheDir);
        String cachedSkinHash = cached.importAsset(AssetKind.SKIN, "Steve",
                TestSupport.classicSkin(0x112233));
        String cachedCapeHash = cached.importAsset(AssetKind.CAPE, "Steve",
                TestSupport.slimSkin(0x123123));
        byte[] newSkin = Files.readAllBytes(skinFile);

        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        System.setProperty("sun.java.command",
                "net.minecraft.client.main.Main --username Steve --version 26.2 "
                        + "--accessToken premium-live-token --userType msa");
        System.clearProperty("skinagent.cacheDir");
        System.setProperty("skinagent.sync", "true");
        System.setProperty("skinagent.version", "26.2");
        AgentContext context = null;
        try {
            context = SkinAgent.bootstrap(cacheDir + "|" + skinFile + "|" + capeFile, null);
            check(!context.localSkinEnabled(), "premium session marks local skin rendering disabled");
            equal(skinFile.toAbsolutePath().normalize(), context.config().skinFile(),
                    "the skin file argument really was supplied");
            equal(capeFile.toAbsolutePath().normalize(), context.config().capeFile(),
                    "the cape file argument really was supplied");
            equal(cachedSkinHash, context.catalog().hashFor(AssetKind.SKIN, "Steve"),
                    "premium session does not replace the cached skin with the supplied file");
            equal(cachedCapeHash, context.catalog().hashFor(AssetKind.CAPE, "Steve"),
                    "premium session does not replace the cached cape with the supplied file");
            check(!HashUtil.sha256Hex(newSkin).equals(cachedSkinHash),
                    "the supplied skin differs from the cached asset");
            equal(null, context.http(), "premium session does not start a local texture HTTP server");
            equal(null, context.assetUrl(AssetKind.SKIN, cachedSkinHash),
                    "premium session does not expose cached local textures by URL");
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            TestSupport.deleteRecursively(dir);
        }
    }

    static void mappingInCacheSubfolderInfersRefreshInjectionTargets() throws Exception {
        Path gameRoot = Files.createTempDirectory("skin-agent-mapping-cache-test-");
        Path versionDir = gameRoot.resolve("versions").resolve("1.21.11");
        Files.createDirectories(versionDir);
        Path cacheDir = versionDir.resolve(".JCLSkinAgent");
        Path mappingFile = cacheDir.resolve("mappings").resolve("1.21.11.txt");
        Files.createDirectories(mappingFile.getParent());
        Files.write(mappingFile, Arrays.asList(
                "net.minecraft.client.multiplayer.PlayerInfo -> cbb:",
                "    void tick() -> a",
                "net.minecraft.client.player.AbstractClientPlayer -> ccd:",
                "    void tick() -> b"
        ), StandardCharsets.UTF_8);
        // Unversioned and wrong-version files must never win over the matching version.
        Files.write(mappingFile.getParent().resolve("client.txt"),
                Arrays.asList("net.minecraft.client.multiplayer.PlayerInfo -> old:"), StandardCharsets.UTF_8);
        Files.write(mappingFile.getParent().resolve("1.21.10.txt"),
                Arrays.asList("net.minecraft.client.multiplayer.PlayerInfo -> old:"), StandardCharsets.UTF_8);
        // A decoy at the old version-directory location must not override the cache mapping.
        Files.write(versionDir.resolve("client.txt"),
                Arrays.asList("net.minecraft.client.multiplayer.PlayerInfo -> zzz:"), StandardCharsets.UTF_8);
        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        System.setProperty("sun.java.command",
                "net.minecraft.client.main.Main --username Steve --version 1.21.11 --gameDir \"" + gameRoot
                        + "\" --accessToken 0 --userType legacy");
        System.clearProperty("skinagent.cacheDir");
        System.setProperty("skinagent.sync", "false");
        System.clearProperty("skinagent.version");
        AgentContext context = null;
        try {
            context = SkinAgent.bootstrap(cacheDir.toString(), null);
            equal("1.21.11", context.version().vanillaVersion(), "bootstrap resolved the vanilla version");
            equal(mappingFile.toAbsolutePath().normalize(),
                    MappingLocator.find(context.catalog().root(), context.version().vanillaVersion()),
                    "canonical mapping path is <cacheDir>\\mappings\\1.21.11.txt");
            equal(MappingResolver.Mode.PROGUARD, context.mappings().mode(), "mapping from the first-argument cache subfolder is loaded");
            RefreshPlanner.Plan plan = RefreshPlanner.plan(context.mappings());
            check(plan.available(), "refresh injection targets are inferred");
            equal("cbb", plan.playerInfoClass(), "PlayerInfo mapped to runtime class");
            equal("net.minecraft.client.multiplayer.PlayerInfo", plan.playerInfoReadable(), "PlayerInfo readable name");
            equal("ccd", plan.playerClass(), "player class mapped to runtime class");
            equal("net.minecraft.client.player.AbstractClientPlayer", plan.playerReadable(), "player readable name");
            check(plan.describe().contains("net.minecraft.client.multiplayer.PlayerInfo -> cbb"),
                    "plan describes readable -> obfuscated inference");
            equal("a", context.mappings().resolveMethod("net.minecraft.client.multiplayer.PlayerInfo", "tick").orElse(null),
                    "method mapping from the same file");
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            TestSupport.deleteRecursively(gameRoot);
        }
    }

    static void wrongOrUnversionedCacheMappingDegrades() throws Exception {
        Path gameRoot = Files.createTempDirectory("skin-agent-mapping-missing-test-");
        Path versionDir = gameRoot.resolve("versions").resolve("1.21.11");
        Files.createDirectories(versionDir);
        Path cacheDir = versionDir.resolve(".JCLSkinAgent");
        // Legacy version-directory mapping alone is no longer read.
        Files.write(versionDir.resolve("client.txt"),
                Arrays.asList("net.minecraft.client.multiplayer.PlayerInfo -> zzz:"), StandardCharsets.UTF_8);
        Path mappingsDir = cacheDir.resolve("mappings");
        Files.createDirectories(mappingsDir);
        Files.write(mappingsDir.resolve("client.txt"),
                Arrays.asList("net.minecraft.client.multiplayer.PlayerInfo -> old:"), StandardCharsets.UTF_8);
        Files.write(mappingsDir.resolve("1.21.10.txt"),
                Arrays.asList("net.minecraft.client.multiplayer.PlayerInfo -> old:"), StandardCharsets.UTF_8);
        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        String oldDownload = System.getProperty("skinagent.downloadMappings");
        System.setProperty("sun.java.command",
                "net.minecraft.client.main.Main --username Steve --version 1.21.11 --gameDir \"" + gameRoot
                        + "\" --accessToken 0 --userType legacy");
        System.clearProperty("skinagent.cacheDir");
        System.setProperty("skinagent.sync", "false");
        // This case exercises the graceful no-mapping fallback without touching the network.
        System.setProperty("skinagent.downloadMappings", "false");
        System.clearProperty("skinagent.version");
        AgentContext context = null;
        try {
            context = SkinAgent.bootstrap(cacheDir.toString(), null);
            equal(null, MappingLocator.find(context.catalog().root(), context.version().vanillaVersion()),
                    "unversioned client.txt and another version's mapping are ignored");
            equal(MappingResolver.Mode.AUTH_LIB_ONLY, context.mappings().mode(),
                    "missing exact-version mapping degrades to authlib-only");
            check(!RefreshPlanner.plan(context.mappings()).available(), "no refresh injection targets without mapping");
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            restoreSystemProperty("skinagent.downloadMappings", oldDownload);
            TestSupport.deleteRecursively(gameRoot);
        }
    }

    static void deobfuscatedVersionSkipsCacheMappingTable() throws Exception {
        Path gameRoot = Files.createTempDirectory("skin-agent-mapping-deobf-test-");
        Path versionDir = gameRoot.resolve("versions").resolve("26.2");
        Files.createDirectories(versionDir);
        Path cacheDir = versionDir.resolve(".JCLSkinAgent");
        Path mappingFile = cacheDir.resolve("mappings").resolve("26.2.txt");
        Files.createDirectories(mappingFile.getParent());
        Files.write(mappingFile, Arrays.asList("net.minecraft.client.multiplayer.PlayerInfo -> zzz:"), StandardCharsets.UTF_8);
        String oldCommand = System.getProperty("sun.java.command");
        String oldCache = System.getProperty("skinagent.cacheDir");
        String oldSync = System.getProperty("skinagent.sync");
        String oldVersion = System.getProperty("skinagent.version");
        System.setProperty("sun.java.command",
                "net.minecraft.client.main.Main --username Steve --version 26.2 --gameDir \"" + gameRoot
                        + "\" --accessToken 0 --userType legacy");
        System.clearProperty("skinagent.cacheDir");
        System.setProperty("skinagent.sync", "false");
        System.clearProperty("skinagent.version");
        AgentContext context = null;
        try {
            context = SkinAgent.bootstrap(cacheDir.toString(), null);
            equal(MappingResolver.Mode.DEOBFUSCATED, context.mappings().mode(),
                    "26.1+ skips the cache mapping table even when present");
            equal("net.minecraft.client.multiplayer.PlayerInfo", RefreshPlanner.plan(context.mappings()).playerInfoClass(),
                    "deobfuscated version uses readable injection class name directly");
        } finally {
            if (context != null) {
                AgentContext.uninstall(context);
                context.close();
                AuthlibHooks.clearTrackedProfiles();
            }
            restoreSystemProperty("sun.java.command", oldCommand);
            restoreSystemProperty("skinagent.cacheDir", oldCache);
            restoreSystemProperty("skinagent.sync", oldSync);
            restoreSystemProperty("skinagent.version", oldVersion);
            TestSupport.deleteRecursively(gameRoot);
        }
    }

    private static void restoreSystemProperty(String key, String value) {
        if (value == null) {
            System.clearProperty(key);
        } else {
            System.setProperty(key, value);
        }
    }
}
