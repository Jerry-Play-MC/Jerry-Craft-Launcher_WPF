package com.jerrycraft.skinagent.tests;

/**
 * Zero-dependency test runner.  Run scripts/test.ps1 (uses JDK 8 javac/java).
 */
public final class AllTests {
    private static int passed;
    private static int failed;

    private AllTests() {
    }

    public static void main(String[] args) {
        System.setProperty("java.awt.headless", "true");
        run("MiniJson parse/round-trip", UtilityTests::miniJsonRoundTrip);
        run("ProGuard mapping bidirectional index", UtilityTests::proguardBidirectionalMapping);
        run("MappingResolver modes", UtilityTests::mappingResolverModes);
        run("Official mapping auto-download uses vanilla-versioned file", MappingDownloadTests::downloadsMissingMappingIntoVersionedFile);
        run("Mapping download integrity failures leave no file", MappingDownloadTests::downloadIntegrityFailuresLeaveNoMapping);
        run("Temporary cache cleanup preserves mappings", MappingDownloadTests::temporaryCacheCleanupPreservesMappings);
        run("Mapping download progress is throttled to about once per second", MappingDownloadTests::downloadProgressIsLoggedAboutOncePerSecond);
        run("VersionProbe args/classpath/version directory", UtilityTests::versionProbeFromArgumentsAndClasspath);
        run("Agent main JAR -version CLI", UtilityTests::agentVersionCli);
        run("Local skin policy allows only offline legacy sessions", UtilityTests::localSkinPolicyAllowsOnlyOfflineLegacySessions);
        run("26.1 deobfuscation boundary", UtilityTests::deobfuscationBoundary);
        run("Versioned mapping file uses vanilla Minecraft version", UtilityTests::versionedMappingFileNameUsesVanillaGameVersion);
        run("PNG-only skin model detection", UtilityTests::pngModelAndAlphaInspection);
        run("SkinCatalog import/persist/verify", CatalogHttpTests::catalogImportPersistenceAndRemoteValidation);
        run("Local HTTP hash URLs/loopback", CatalogHttpTests::httpServesHashedAssetsOnLoopbackOnly);
        run("Authlib old-generation hooks + secure texture signature bypass", AuthlibHookTests::oldAuthlibInjectionAndWhitelistBypass);
        run("Authlib 2.1.28-style inline texture signature bypass", AuthlibHookTests::inlineLegacyTextureSignatureBypass);
        run("Remote agent loopback textures are replaced locally", AuthlibHookTests::remoteAgentLoopbackTexturesAreReplacedLocally);
        run("Authlib packed textures hooks + SIGNED + refresh", AuthlibHookTests::packedAuthlibInjectionSignedAndRefresh);
        run("Premium context never injects cached local textures", AuthlibHookTests::premiumContextNeverInjectsCachedLocalTextures);
        run("Premium transformer installs no texture hooks", AuthlibHookTests::premiumTransformerInstallsNoTextureHooks);
        run("Offline 1.16.x social-interactions authlib hook", AuthlibHookTests::offlineSocialInteractionsFixOnlyWhenEnabled);
        run("1.12.2 offline LAN authentication authlib hooks", AuthlibHookTests::offlineLanAuthFastFallbackOnlyWhenEnabled);
        run("TCP asset transfer + hash verification", SyncTests::tcpServerAndFetcherVerifyContentHash);
        run("Terracotta TCP DIGEST returns catalog hashes", TerracottaTests::digestOverTcpReturnsCatalogHashes);
        run("Terracotta UDP digest + fragmented asset round-trip", TerracottaTests::digestAndLargeAssetOverUdp);
        run("Terracotta guest upload through host UDP relay", TerracottaTests::uploadsFragmentedAssetThroughExistingUdpPath);
        run("Terracotta host selects only whitelisted UDP ports", TerracottaTests::selectsOnlyWhitelistedHostPorts);
        run("EasyTier peers/whitelist/port-forward JSON parsing", TerracottaTests::parsesEasyTierPeerWhitelistAndForwardJson);
        run("UDP presence/digest + TCP pull end-to-end", SyncTests::multicastPresenceDigestAndPullEndToEnd);
        run("Positional arguments: cache, skin, cape", UtilityTests::positionalAgentArguments);
        run("Legacy 1.16.4/1.16.5 offline social policy and config", UtilityTests::legacyOfflineSocialFixPolicyAndConfig);
        run("Legacy 1.12.2 offline LAN auth policy and config", UtilityTests::legacyOfflineLanAuthPolicyAndConfig);
        run("Bootstrap binds positional skin and cape using --username", UtilityTests::bootstrapBindsSkinAndCapeToLaunchUsername);
        run("Shared catalog refreshes from another instance", CatalogHttpTests::sharedCatalogSeesAnotherInstancesLaterWrites);
        run("First positional argument selects a temporary hidden cache", UtilityTests::bootstrapUsesFirstPositionalCacheDirectory);
        run("Cache-only first argument starts without local asset import", UtilityTests::bootstrapCacheOnlyStartsWithoutLocalAssetImport);
        run("Premium bootstrap ignores skin/cape files and cached assets", UtilityTests::bootstrapIgnoresSkinFilesForPremiumSession);
        run("Versioned mapping in cache subfolder infers refresh injection targets", UtilityTests::mappingInCacheSubfolderInfersRefreshInjectionTargets);
        run("Missing or wrong-version mapping degrades even if unversioned file exists", UtilityTests::wrongOrUnversionedCacheMappingDegrades);
        run("Deobfuscated versions skip the cache mapping table", UtilityTests::deobfuscatedVersionSkipsCacheMappingTable);

        System.out.println();
        System.out.println("TESTS PASSED: " + passed + ", FAILED: " + failed);
        if (failed > 0) {
            System.exit(1);
        }
    }

    private static void run(String name, TestBody body) {
        long start = System.nanoTime();
        try {
            body.run();
            passed++;
            System.out.println("[PASS] " + name + " (" + ((System.nanoTime() - start) / 1_000_000L) + " ms)");
        } catch (Throwable error) {
            failed++;
            System.out.println("[FAIL] " + name);
            error.printStackTrace(System.out);
        }
    }

    private interface TestBody {
        void run() throws Throwable;
    }
}
