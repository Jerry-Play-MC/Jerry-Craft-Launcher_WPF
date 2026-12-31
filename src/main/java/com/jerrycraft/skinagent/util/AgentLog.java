package com.jerrycraft.skinagent.util;

import java.io.BufferedWriter;
import java.io.PrintWriter;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.StandardOpenOption;
import java.time.LocalDateTime;
import java.time.format.DateTimeFormatter;

/**
 * Minimal logger.  The agent must never pull in a logging framework: the game
 * already has its own and the premain class loader is a shared, fragile place.
 *
 * <p>Some launchers start javaw.exe without a console and never capture the
 * agent's stderr.  When a log file is configured, every line is therefore also
 * appended there (one file per process).</p>
 */
public final class AgentLog {
    private static final Object FILE_LOCK = new Object();
    private static final DateTimeFormatter FILE_TIME = DateTimeFormatter.ofPattern("yyyy-MM-dd HH:mm:ss.SSS");
    private static volatile boolean debug = Boolean.getBoolean("skinagent.debug");
    private static PrintWriter fileWriter;

    private AgentLog() {
    }

    public static void setDebug(boolean enabled) {
        debug = enabled;
    }

    public static boolean isDebug() {
        return debug;
    }

    /** Adds a per-process mirror of the log.  Pass null to close the current file. */
    public static void setLogFile(Path path) {
        synchronized (FILE_LOCK) {
            if (fileWriter != null) {
                fileWriter.close();
                fileWriter = null;
            }
            if (path == null) {
                return;
            }
            try {
                if (path.getParent() != null) {
                    Files.createDirectories(path.getParent());
                }
                BufferedWriter writer = Files.newBufferedWriter(path, StandardCharsets.UTF_8,
                        StandardOpenOption.CREATE, StandardOpenOption.APPEND);
                fileWriter = new PrintWriter(writer, true);
            } catch (Throwable ignored) {
                fileWriter = null;
            }
        }
    }

    public static void info(String message) {
        emit("[SkinAgent] " + message, true);
    }

    public static void info(String format, Object... args) {
        info(format(format, args));
    }

    public static void warn(String message) {
        emit("[SkinAgent][WARN] " + message, true);
    }

    public static void warn(String message, Throwable error) {
        emit("[SkinAgent][WARN] " + message + ": " + error, true);
        if (debug) {
            error.printStackTrace(System.err);
        }
    }

    public static void debug(String message) {
        if (debug) {
            emit("[SkinAgent][DEBUG] " + message, true);
        }
    }

    public static void debug(String format, Object... args) {
        if (debug) {
            debug(format(format, args));
        }
    }

    private static void emit(String line, boolean toErr) {
        if (toErr) {
            System.err.println(line);
        }
        synchronized (FILE_LOCK) {
            if (fileWriter != null) {
                try {
                    fileWriter.println("[" + LocalDateTime.now().format(FILE_TIME) + "] " + line);
                    fileWriter.flush();
                } catch (Throwable ignored) {
                    // Logging must never break gameplay.
                }
            }
        }
    }

    private static String format(String format, Object... args) {
        if (args == null || args.length == 0) {
            return format;
        }
        try {
            return String.format(format, args);
        } catch (RuntimeException ignored) {
            return format;
        }
    }
}
