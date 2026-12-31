package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.transform.AuthlibTransformer;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;

/**
 * Loads only com.mojang.authlib.* test fakes itself, feeding every class
 * through the real authlib transformer before defining it.  Authlib hook
 * classes and helper utilities come from the parent (normal test classpath).
 */
final class TransformingClassLoader extends ClassLoader {
    private final AuthlibTransformer transformer;

    TransformingClassLoader(AuthlibTransformer transformer) {
        super(TransformingClassLoader.class.getClassLoader());
        this.transformer = transformer;
    }

    @Override
    protected Class<?> loadClass(String name, boolean resolve) throws ClassNotFoundException {
        if (!name.startsWith("com.mojang.authlib.")) {
            return super.loadClass(name, resolve);
        }
        synchronized (getClassLoadingLock(name)) {
            Class<?> loaded = findLoadedClass(name);
            if (loaded == null) {
                byte[] original = readClassBytes(name);
                byte[] transformed;
                try {
                    transformed = transformer.transformBytes(this, name, original);
                } catch (Exception e) {
                    throw new ClassNotFoundException("transformation failed for " + name, e);
                }
                byte[] bytecode = transformed != null ? transformed : original;
                loaded = defineClass(name, bytecode, 0, bytecode.length);
            }
            if (resolve) {
                resolveClass(loaded);
            }
            return loaded;
        }
    }

    private byte[] readClassBytes(String name) throws ClassNotFoundException {
        String resource = name.replace('.', '/') + ".class";
        InputStream stream = getParent().getResourceAsStream(resource);
        if (stream == null) {
            throw new ClassNotFoundException(name);
        }
        try (InputStream input = stream) {
            ByteArrayOutputStream out = new ByteArrayOutputStream();
            byte[] buffer = new byte[8192];
            int count;
            while ((count = input.read(buffer)) >= 0) {
                out.write(buffer, 0, count);
            }
            return out.toByteArray();
        } catch (IOException e) {
            throw new ClassNotFoundException(name, e);
        }
    }
}
