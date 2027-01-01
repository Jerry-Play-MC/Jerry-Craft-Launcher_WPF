package com.jerrycraft.skinagent.agent;

/**
 * Single source of truth for the Skin Agent's internal version.
 *
 * <p>The build script reads {@link #VERSION} for the JAR manifest, and the
 * host launcher can query it with {@code java -jar skin-agent.jar -version}.
 * Keep the root latest.json {@code version} field in sync when releasing.</p>
 */
public final class AgentVersion {
    public static final String VERSION = "1.0.0";

    private AgentVersion() {
    }
}
