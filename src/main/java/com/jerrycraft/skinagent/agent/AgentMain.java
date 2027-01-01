package com.jerrycraft.skinagent.agent;

/**
 * Command-line entry point when skin-agent.jar is launched as a normal main
 * JAR ({@code java -jar skin-agent.jar -version}) rather than as a Java agent.
 *
 * <p>The version query is read-only: it does not start HTTP, sync, authlib
 * transformation or any Minecraft integration.</p>
 */
public final class AgentMain {
    private AgentMain() {
    }

    public static void main(String[] args) {
        int exitCode = run(args);
        if (exitCode != 0) {
            System.exit(exitCode);
        }
    }

    /**
     * @return 0 when a version query was printed; 2 for missing/unknown arguments
     */
    public static int run(String[] args) {
        if (args != null) {
            for (String arg : args) {
                if ("-version".equals(arg) || "--version".equals(arg)) {
                    System.out.println(AgentVersion.VERSION);
                    System.out.flush();
                    return 0;
                }
            }
        }
        System.err.println("Jerry Craft Skin Agent " + AgentVersion.VERSION);
        System.err.println("Usage: java -jar skin-agent.jar -version");
        return 2;
    }
}
