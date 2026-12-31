package com.jerrycraft.skinagent.tests;

import com.jerrycraft.skinagent.transform.AuthlibTransformer;

import java.io.ByteArrayOutputStream;
import java.io.IOException;
import java.io.InputStream;
import java.net.URL;
import java.net.URLClassLoader;

/**
 * Isolated loader for manual real-authlib checks: authlib classes are
 * transformed before being defined (just like -javaagent would do), their
 * third-party dependencies load normally from the supplied JAR URLs.
 */
final class RealTransformingClassLoader extends URLClassLoader {
    private final AuthlibTransformer transformer;

    RealTransformingClassLoader(URL[] urls, AuthlibTransformer transformer) {
        // Parent exposes the agent's own hook classes (and nothing else that
        // matters); authlib itself is always read from this loader's URLs via
        // findResource, never from the test classpath's fake classes.
        super(urls, RealTransformingClassLoader.class.getClassLoader());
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
                byte[] original;
                java.net.URL resource = findResource(name.replace('.', '/') + ".class");
                if (resource == null) {
                    throw new ClassNotFoundException(name);
                }
                try (InputStream in = resource.openStream()) {
                    ByteArrayOutputStream out = new ByteArrayOutputStream();
                    byte[] buffer = new byte[8192];
                    int count;
                    while ((count = in.read(buffer)) >= 0) {
                        out.write(buffer, 0, count);
                    }
                    original = out.toByteArray();
                } catch (IOException e) {
                    throw new ClassNotFoundException(name, e);
                }
                byte[] changed;
                try {
                    changed = transformer.transformBytes(this, name, original);
                } catch (Exception e) {
                    throw new ClassNotFoundException("transformation failed for " + name, e);
                }
                byte[] bytecode = changed != null ? changed : original;
                loaded = defineClass(name, bytecode, 0, bytecode.length);
            }
            if (resolve) {
                resolveClass(loaded);
            }
            return loaded;
        }
    }
}
