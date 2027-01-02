package com.jerrycraft.skinagent.transform;

import com.jerrycraft.skinagent.util.AgentLog;

import org.objectweb.asm.ClassReader;
import org.objectweb.asm.ClassVisitor;
import org.objectweb.asm.ClassWriter;
import org.objectweb.asm.Label;
import org.objectweb.asm.MethodVisitor;
import org.objectweb.asm.Opcodes;

import java.lang.instrument.ClassFileTransformer;
import java.lang.instrument.IllegalClassFormatException;
import java.security.ProtectionDomain;
import java.util.concurrent.atomic.AtomicInteger;

/**
 * Bytecode hooks in unobfuscated authlib.  Matching is by method name and
 * descriptor only, never by authlib version or Minecraft version:
 *
 * <ul>
 *   <li>entry of {@code getTextures(GameProfile, boolean)} (old generations;
 *       injects into the mutable profile PropertyMap before the original runs)</li>
 *   <li>entry of {@code getPackedTextures(GameProfile)} (packed-texture
 *       generations; returns a synthetic Property before the original runs,
 *       because authlib 9+ PropertyMap is immutable)</li>
 *   <li>{@code ARETURN} of {@code unpackTextures(Property)} (mark local result SIGNED)</li>
 *   <li>entry of authlib's texture-domain checks (allow only our loopback URLs)</li>
 *   <li>when explicitly enabled for an offline 1.16.4/1.16.5 session, the
 *       three privilege getters of
 *       {@code YggdrasilSocialInteractionsService} return true (the normal
 *       offline fallback behaviour); see
 *       {@link com.jerrycraft.skinagent.agent.OfflineSocialFix}</li>
 *   <li>when explicitly enabled for a clearly offline 1.12.2 client session,
 *       client {@code joinServer} returns immediately and server-side
 *       {@code hasJoinedServer} returns null so Minecraft takes its normal
 *       offline LAN fallback without waiting for Mojang timeouts; see
 *       {@link com.jerrycraft.skinagent.agent.OfflineLanAuthFix}</li>
 * </ul>
 */
public final class AuthlibTransformer implements ClassFileTransformer {
    private static final String HOOK_OWNER = "com/jerrycraft/skinagent/hook/AuthlibHooks";
    private static final String SOCIAL_SERVICE_OWNER =
            "com/mojang/authlib/yggdrasil/YggdrasilSocialInteractionsService";
    private static final String SESSION_SERVICE_OWNER =
            "com/mojang/authlib/yggdrasil/YggdrasilMinecraftSessionService";
    private static final String JOIN_SERVER_DESC =
            "(Lcom/mojang/authlib/GameProfile;Ljava/lang/String;Ljava/lang/String;)V";
    private static final String HAS_JOINED_SERVER_DESC =
            "(Lcom/mojang/authlib/GameProfile;Ljava/lang/String;Ljava/net/InetAddress;)"
                    + "Lcom/mojang/authlib/GameProfile;";
    private static final String LOOKUP_DESC =
            "(Lcom/mojang/authlib/GameProfile;Z)Ljava/util/Map;";
    private static final String PACKED_DESC =
            "(Lcom/mojang/authlib/GameProfile;)Lcom/mojang/authlib/properties/Property;";
    private static final String UNPACK_DESC =
            "(Lcom/mojang/authlib/properties/Property;)Lcom/mojang/authlib/minecraft/MinecraftProfileTextures;";
    private static final String DOMAIN_CHECK_DESC = "(Ljava/lang/String;)Z";
    private static final String SECURE_PROPERTY_DESC =
            "(Lcom/mojang/authlib/properties/Property;)Ljava/lang/String;";

    private final AtomicInteger hookedClasses = new AtomicInteger();
    private final AtomicInteger hookedMethods = new AtomicInteger();
    private final boolean offlineSocialFix;
    private final boolean offlineLanAuthFix;
    private final boolean localSkinEnabled;

    public AuthlibTransformer() {
        this(false, false);
    }

    /**
     * @param offlineSocialFix when true, an offline 1.16.4/1.16.5 social
     *                         service reports multiplayer, Realms and chat as
     *                         allowed instead of its buggy online-check
     *                         result; online sessions must not enable this.
     */
    public AuthlibTransformer(boolean offlineSocialFix) {
        this(offlineSocialFix, false);
    }

    /**
     * @param offlineSocialFix when true, an offline 1.16.4/1.16.5 social
     *                         service reports multiplayer, Realms and chat as
     *                         allowed instead of its buggy online-check
     *                         result; online sessions must not enable this
     * @param offlineLanAuthFix when true, a clearly offline 1.12.2 client
     *                          skips joinServer's network call and its LAN
     *                          host reports hasJoinedServer as unverified, so
     *                          vanilla's normal offline LAN fallback is used
     */
    public AuthlibTransformer(boolean offlineSocialFix, boolean offlineLanAuthFix) {
        this(offlineSocialFix, offlineLanAuthFix, true);
    }

    /**
     * @param localSkinEnabled when false, no texture lookup, unpack, domain
     *                         or signature-relaxation hooks are installed;
     *                         premium/online sessions must pass false
     */
    public AuthlibTransformer(boolean offlineSocialFix, boolean offlineLanAuthFix,
                              boolean localSkinEnabled) {
        this.offlineSocialFix = offlineSocialFix;
        this.offlineLanAuthFix = offlineLanAuthFix;
        this.localSkinEnabled = localSkinEnabled;
    }

    @Override
    public byte[] transform(ClassLoader loader, String className, Class<?> classBeingRedefined,
                            ProtectionDomain protectionDomain, byte[] classfileBuffer)
            throws IllegalClassFormatException {
        if (className == null || !className.startsWith("com/mojang/authlib/")) {
            return null;
        }
        try {
            ClassReader reader = new ClassReader(classfileBuffer);
            ClassWriter writer = new SafeClassWriter(reader,
                    ClassWriter.COMPUTE_FRAMES | ClassWriter.COMPUTE_MAXS, loader);
            HookClassVisitor visitor = new HookClassVisitor(
                    writer, className, offlineSocialFix, offlineLanAuthFix, localSkinEnabled);
            reader.accept(visitor, 0);
            if (visitor.changed == 0) {
                return null;
            }
            hookedClasses.incrementAndGet();
            hookedMethods.addAndGet(visitor.changed);
            AgentLog.debug("authlib hooks installed in %s (%d methods)", className.replace('/', '.'), visitor.changed);
            return writer.toByteArray();
        } catch (Throwable error) {
            // Never break game startup because an unexpected authlib build did
            // not fit the transformer.  Leaving the class untouched preserves
            // vanilla behaviour (our HTTP server and sync still run).
            AgentLog.warn("could not transform authlib class " + className.replace('/', '.'), error);
            return null;
        }
    }

    public int hookedClasses() {
        return hookedClasses.get();
    }

    public int hookedMethods() {
        return hookedMethods.get();
    }

    /** Test/diagnostic entry point with no Instrumentation involved. */
    public byte[] transformBytes(ClassLoader loader, String dottedClassName, byte[] bytes)
            throws IllegalClassFormatException {
        String internalName = dottedClassName.replace('.', '/');
        return transform(loader, internalName, null, null, bytes);
    }

    private static final class HookClassVisitor extends ClassVisitor {
        private final String className;
        private final boolean offlineSocialFix;
        private final boolean offlineLanAuthFix;
        private final boolean localSkinEnabled;
        private int changed;

        private HookClassVisitor(ClassVisitor delegate, String className, boolean offlineSocialFix,
                                 boolean offlineLanAuthFix, boolean localSkinEnabled) {
            super(Opcodes.ASM9, delegate);
            this.className = className;
            this.offlineSocialFix = offlineSocialFix;
            this.offlineLanAuthFix = offlineLanAuthFix;
            this.localSkinEnabled = localSkinEnabled;
        }

        @Override
        public MethodVisitor visitMethod(int access, String name, String descriptor,
                                         String signature, String[] exceptions) {
            MethodVisitor base = super.visitMethod(access, name, descriptor, signature, exceptions);
            if ((access & (Opcodes.ACC_ABSTRACT | Opcodes.ACC_NATIVE)) != 0) {
                return base;
            }
            boolean instance = (access & Opcodes.ACC_STATIC) == 0;
            boolean offlineSocialPrivilege = offlineSocialFix
                    && SOCIAL_SERVICE_OWNER.equals(className)
                    && instance
                    && "()Z".equals(descriptor)
                    && ("serversAllowed".equals(name)
                    || "realmsAllowed".equals(name)
                    || "chatAllowed".equals(name));
            if (offlineSocialPrivilege) {
                changed++;
                return new AllowOfflineSocialMethodVisitor(base);
            }
            boolean offlineJoinServer = offlineLanAuthFix
                    && SESSION_SERVICE_OWNER.equals(className)
                    && instance
                    && "joinServer".equals(name)
                    && JOIN_SERVER_DESC.equals(descriptor);
            boolean offlineHasJoinedServer = offlineLanAuthFix
                    && SESSION_SERVICE_OWNER.equals(className)
                    && instance
                    && "hasJoinedServer".equals(name)
                    && HAS_JOINED_SERVER_DESC.equals(descriptor);
            if (offlineJoinServer || offlineHasJoinedServer) {
                changed++;
                return new OfflineLanAuthMethodVisitor(base, offlineHasJoinedServer);
            }
            boolean oldLookup = localSkinEnabled && instance
                    && "getTextures".equals(name) && LOOKUP_DESC.equals(descriptor);
            boolean packedLookup = localSkinEnabled && instance
                    && "getPackedTextures".equals(name) && PACKED_DESC.equals(descriptor);
            boolean unpack = localSkinEnabled && instance
                    && "unpackTextures".equals(name) && UNPACK_DESC.equals(descriptor);
            // The check moved between authlib generations: 1.5.x has
            // isWhitelistedDomain in YggdrasilMinecraftSessionService, 3.x–9.x
            // use TextureUrlChecker or the session service, and 10.x delegates
            // to MinecraftServicesDiscoveryService.isAllowedTextureDomain.
            // Hook every authlib method with this name and (String)Z shape.
            boolean domainCheck = localSkinEnabled && DOMAIN_CHECK_DESC.equals(descriptor)
                    && ("isAllowedTextureDomain".equals(name) || "isWhitelistedDomain".equals(name));
            // authlib 3.5.41 through 5.x require a signed ProfileProperty for
            // getTextures(profile, true).  Allow only the unsigned property
            // generated in this process for our loopback textures; all other
            // properties keep the normal signature validation.
            boolean secureProperty = localSkinEnabled && instance
                    && "getSecurePropertyValue".equals(name)
                    && SECURE_PROPERTY_DESC.equals(descriptor);
            if (!oldLookup && !packedLookup && !unpack && !domainCheck && !secureProperty) {
                return base;
            }
            changed++;
            return new HookMethodVisitor(base, oldLookup, packedLookup, unpack, domainCheck, secureProperty, access);
        }
    }

    /**
     * Matches OfflineSocialInteractions for these getters: the original
     * checkPrivileges result is irrelevant for an offline 1.16.4/1.16.5
     * launch.  Only installed when OfflineSocialFix.shouldApply allowed it.
     */
    private static final class AllowOfflineSocialMethodVisitor extends MethodVisitor {
        private AllowOfflineSocialMethodVisitor(MethodVisitor delegate) {
            super(Opcodes.ASM9, delegate);
        }

        @Override
        public void visitCode() {
            super.visitCode();
            super.visitInsn(Opcodes.ICONST_1);
            super.visitInsn(Opcodes.IRETURN);
        }
    }

    /**
     * authlib 1.5.25's client joinServer call is a blocking HTTP POST, and the
     * integrated server's hasJoinedServer call is a blocking HTTP GET.  For an
     * explicitly offline 1.12.2 client, skip the former and make the latter
     * return null (not a forged verified profile).  Minecraft 1.12.2 then
     * follows its original "Failed to verify username but will let them in
     * anyway" LAN fallback immediately.
     */
    private static final class OfflineLanAuthMethodVisitor extends MethodVisitor {
        private final boolean returnUnverified;

        private OfflineLanAuthMethodVisitor(MethodVisitor delegate, boolean returnUnverified) {
            super(Opcodes.ASM9, delegate);
            this.returnUnverified = returnUnverified;
        }

        @Override
        public void visitCode() {
            super.visitCode();
            if (returnUnverified) {
                super.visitInsn(Opcodes.ACONST_NULL);
                super.visitInsn(Opcodes.ARETURN);
            } else {
                super.visitInsn(Opcodes.RETURN);
            }
        }
    }

    private static final class HookMethodVisitor extends MethodVisitor {
        private final boolean oldLookup;
        private final boolean packedLookup;
        private final boolean unpack;
        private final boolean domainCheck;
        private final boolean secureProperty;
        private final int argumentLocal;
        private final Label originalCode = new Label();
        private final Label packedContinue = new Label();
        private final Label secureContinue = new Label();
        private final Label oldLookupContinue = new Label();

        private HookMethodVisitor(MethodVisitor delegate, boolean oldLookup, boolean packedLookup,
                                  boolean unpack, boolean domainCheck, boolean secureProperty, int access) {
            super(Opcodes.ASM9, delegate);
            this.oldLookup = oldLookup;
            this.packedLookup = packedLookup;
            this.unpack = unpack;
            this.domainCheck = domainCheck;
            this.secureProperty = secureProperty;
            this.argumentLocal = (access & Opcodes.ACC_STATIC) != 0 ? 0 : 1;
        }

        @Override
        public void visitCode() {
            super.visitCode();
            if (domainCheck) {
                super.visitVarInsn(Opcodes.ALOAD, argumentLocal);
                super.visitMethodInsn(Opcodes.INVOKESTATIC, HOOK_OWNER, "shouldAllowTextureUrl",
                        "(Ljava/lang/String;)Z", false);
                super.visitJumpInsn(Opcodes.IFEQ, originalCode);
                super.visitInsn(Opcodes.ICONST_1);
                super.visitInsn(Opcodes.IRETURN);
                super.visitLabel(originalCode);
            }
            if (secureProperty) {
                // Property p = getSecurePropertyValue(property);
                //   String local = unsignedLocalTexturesValue(property);
                //   if (local != null) return local;
                //   original signature validation runs otherwise.
                super.visitVarInsn(Opcodes.ALOAD, 1);
                super.visitMethodInsn(Opcodes.INVOKESTATIC, HOOK_OWNER, "unsignedLocalTexturesValue",
                        "(Ljava/lang/Object;)Ljava/lang/String;", false);
                super.visitInsn(Opcodes.DUP);
                super.visitJumpInsn(Opcodes.IFNULL, secureContinue);
                super.visitInsn(Opcodes.ARETURN);
                super.visitLabel(secureContinue);
                super.visitInsn(Opcodes.POP);
            }
            if (oldLookup) {
                // Instance method: local 1 is the GameProfile argument.
                super.visitVarInsn(Opcodes.ALOAD, 1);
                super.visitMethodInsn(Opcodes.INVOKESTATIC, HOOK_OWNER, "onTexturesLookup",
                        "(Ljava/lang/Object;)V", false);
                // Older generations check the signature inline inside
                // getTextures(profile, requireSecure).  The same decision
                // also clears requireSecure (local 2) for our unsigned local
                // property; signed or external profiles stay on the original
                // secure path.
                super.visitVarInsn(Opcodes.ALOAD, 1);
                super.visitMethodInsn(Opcodes.INVOKESTATIC, HOOK_OWNER, "shouldRelaxOldTextureSecurity",
                        "(Ljava/lang/Object;)Z", false);
                super.visitJumpInsn(Opcodes.IFEQ, oldLookupContinue);
                super.visitInsn(Opcodes.ICONST_0);
                super.visitVarInsn(Opcodes.ISTORE, 2);
                super.visitLabel(oldLookupContinue);
            }
            if (packedLookup) {
                // Property hook(Object profile):
                //   Object p = packedTexturesFallback(profile);
                //   if (p != null) return (Property) p;
                //   original method runs unchanged otherwise.
                super.visitVarInsn(Opcodes.ALOAD, 1);
                super.visitMethodInsn(Opcodes.INVOKESTATIC, HOOK_OWNER, "packedTexturesFallback",
                        "(Ljava/lang/Object;)Ljava/lang/Object;", false);
                super.visitInsn(Opcodes.DUP);
                super.visitJumpInsn(Opcodes.IFNULL, packedContinue);
                super.visitTypeInsn(Opcodes.CHECKCAST, "com/mojang/authlib/properties/Property");
                super.visitInsn(Opcodes.ARETURN);
                super.visitLabel(packedContinue);
                super.visitInsn(Opcodes.POP);
            }
        }

        @Override
        public void visitInsn(int opcode) {
            if (unpack && opcode == Opcodes.ARETURN) {
                super.visitMethodInsn(Opcodes.INVOKESTATIC, HOOK_OWNER, "onUnpackedTextures",
                        "(Ljava/lang/Object;)Ljava/lang/Object;", false);
                super.visitTypeInsn(Opcodes.CHECKCAST, "com/mojang/authlib/minecraft/MinecraftProfileTextures");
            }
            super.visitInsn(opcode);
        }
    }

    /**
     * ClassWriter's default frame merging uses the agent's own class loader.
     * That is wrong for game classes; resolve the hierarchy through the loader
     * that is defining the transformed class instead.
     */
    private static final class SafeClassWriter extends ClassWriter {
        private final ClassLoader loader;

        private SafeClassWriter(ClassReader reader, int flags, ClassLoader loader) {
            super(reader, flags);
            this.loader = loader;
        }

        @Override
        protected String getCommonSuperClass(String type1, String type2) {
            ClassLoader effective = loader != null ? loader : ClassLoader.getSystemClassLoader();
            try {
                Class<?> first = Class.forName(type1.replace('/', '.'), false, effective);
                Class<?> second = Class.forName(type2.replace('/', '.'), false, effective);
                if (first.isAssignableFrom(second)) {
                    return type1;
                }
                if (second.isAssignableFrom(first)) {
                    return type2;
                }
                if (first.isInterface() || second.isInterface()) {
                    return "java/lang/Object";
                }
                do {
                    first = first.getSuperclass();
                } while (first != null && !first.isAssignableFrom(second));
                return first == null ? "java/lang/Object" : first.getName().replace('.', '/');
            } catch (Throwable error) {
                return "java/lang/Object";
            }
        }
    }
}
