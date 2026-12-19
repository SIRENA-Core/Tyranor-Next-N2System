package com.tyranor.next.n2system;

import java.io.File;
import java.io.IOException;
import java.nio.charset.StandardCharsets;
import java.util.UUID;
import java.util.function.Function;

final class LaunchRequest {
    static final String ACTION = "com.tyranor.next.n2system.action.RUN";
    static final String PREFIX = "com.tyranor.next.extra.";

    static String parse(String action, Function<String, Object> read) {
        if (!ACTION.equals(action)) throw new IllegalArgumentException("Invalid N2System action");
        Object version = read.apply(PREFIX + "PROTOCOL_VERSION");
        if (!Integer.valueOf(1).equals(version))
            throw new IllegalArgumentException(version instanceof Integer && (Integer) version > 1
                    ? "Update the N2System host" : "Invalid protocol version");
        if (!"n2system".equals(read.apply(PREFIX + "ENGINE")))
            throw new IllegalArgumentException("Wrong engine");
        Object dir = read.apply(PREFIX + "GAME_DIR");
        if (!(dir instanceof String) || !((String) dir).startsWith("/"))
            throw new IllegalArgumentException("Missing game path");
        return (String) dir;
    }

    static File resolve(String raw) throws IOException {
        File root = new File(raw).getCanonicalFile();
        validate(root.getPath());
        return root;
    }

    static void validate(String canonical) {
        String path = canonical.toLowerCase(java.util.Locale.ROOT) + "/";
        if (!path.startsWith("/storage/") || path.contains("/android/data/") || path.contains("/android/obb/")
                || path.contains("/../") || path.equals("/storage/") || path.equals("/storage/emulated/0/"))
            throw new IllegalArgumentException("Choose a shared storage directory");
    }

    static String key(String path) {
        return UUID.nameUUIDFromBytes(path.getBytes(StandardCharsets.UTF_8)).toString();
    }
}
