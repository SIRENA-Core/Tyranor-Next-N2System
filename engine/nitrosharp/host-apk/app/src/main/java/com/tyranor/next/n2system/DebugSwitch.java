package com.tyranor.next.n2system;

import java.io.IOException;
import java.io.InputStream;
import java.nio.charset.StandardCharsets;

/**
 * Debug mode is for developers working on compatibility. It is off for players and has no UI: only the
 * system property {@link #PROPERTY}, which {@code adb shell setprop} can write without root, turns it on.
 */
final class DebugSwitch {
    static final String PROPERTY = "debug.tyranor.n2system";

    private DebugSwitch() {}

    static boolean isOn() {
        return isOn("/system/bin/getprop", PROPERTY);
    }

    /** True only when the command prints exactly {@code 1}; any failure to read means off. */
    static boolean isOn(String... command) {
        try {
            Process process = new ProcessBuilder(command).start();
            try (InputStream out = process.getInputStream()) {
                byte[] value = new byte[16];
                int length = 0;
                for (int n; length < value.length && (n = out.read(value, length, value.length - length)) > 0; ) {
                    length += n;
                }
                return "1".equals(new String(value, 0, length, StandardCharsets.UTF_8).trim());
            } finally {
                process.destroy();
            }
        } catch (IOException | SecurityException e) {
            return false;
        }
    }
}
