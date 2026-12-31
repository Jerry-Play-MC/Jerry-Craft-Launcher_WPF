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
 * </ul>
 */
public final class AuthlibTransformer implements ClassFileTransformer {
    private static final String HOOK_OWNER = "com/jerrycraft/skinagent/hook/AuthlibHooks";
    private static final String LOOKUP_DESC =
            "(Lcom/mojang/authlib/GameProfile;Z)Ljava/util/Map;";
    private static final String PACKED_DESC =
            "(Lcom/mojang/authlib/GameProfile;)Lcom/mojang/authlib/properties/Property;";
    private static final String UNPACK_DESC =
            "(Lcom/mojang/authlib/properties/Property;)Lcom/mojang/authlib/minecraft/MinecraftProfileTextures;";
    private static final String DOMAIN_CHECK_DESC = "(Ljava/lang/String;)Z";

    private final AtomicInteger hookedClasses = new AtomicInteger();
    private final AtomicInteger hookedMethods = new AtomicInteger();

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
            HookClassVisitor visitor = new HookClassVisitor(writer, className);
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
        private int changed;

        private HookClassVisitor(ClassVisitor delegate, String className) {
            super(Opcodes.ASM9, delegate);
            this.className = className;
        }

        @Override
        public MethodVisitor visitMethod(int access, String name, String descriptor,
                                         String signature, String[] exceptions) {
            MethodVisitor base = super.visitMethod(access, name, descriptor, signature, exceptions);
            if ((access & (Opcodes.ACC_ABSTRACT | Opcodes.ACC_NATIVE)) != 0) {
                return base;
            }
            boolean instance = (access & Opcodes.ACC_STATIC) == 0;
            boolean oldLookup = instance && "getTextures".equals(name) && LOOKUP_DESC.equals(descriptor);
            boolean packedLookup = instance && "getPackedTextures".equals(name) && PACKED_DESC.equals(descriptor);
            boolean unpack = instance && "unpackTextures".equals(name) && UNPACK_DESC.equals(descriptor);
            // The check moved between authlib generations: 1.5.x has
            // isWhitelistedDomain in YggdrasilMinecraftSessionService, 3.x–9.x
            // use TextureUrlChecker or the session service, and 10.x delegates
            // to MinecraftServicesDiscoveryService.isAllowedTextureDomain.
            // Hook every authlib method with this name and (String)Z shape.
            boolean domainCheck = DOMAIN_CHECK_DESC.equals(descriptor)
                    && ("isAllowedTextureDomain".equals(name) || "isWhitelistedDomain".equals(name));
            if (!oldLookup && !packedLookup && !unpack && !domainCheck) {
                return base;
            }
            changed++;
            return new HookMethodVisitor(base, oldLookup, packedLookup, unpack, domainCheck, access);
        }
    }

    private static final class HookMethodVisitor extends MethodVisitor {
        private final boolean oldLookup;
        private final boolean packedLookup;
        private final boolean unpack;
        private final boolean domainCheck;
        private final int argumentLocal;
        private final Label originalCode = new Label();
        private final Label packedContinue = new Label();

        private HookMethodVisitor(MethodVisitor delegate, boolean oldLookup, boolean packedLookup,
                                  boolean unpack, boolean domainCheck, int access) {
            super(Opcodes.ASM9, delegate);
            this.oldLookup = oldLookup;
            this.packedLookup = packedLookup;
            this.unpack = unpack;
            this.domainCheck = domainCheck;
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
            if (oldLookup) {
                // Instance method: local 1 is the GameProfile argument.
                super.visitVarInsn(Opcodes.ALOAD, 1);
                super.visitMethodInsn(Opcodes.INVOKESTATIC, HOOK_OWNER, "onTexturesLookup",
                        "(Ljava/lang/Object;)V", false);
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
