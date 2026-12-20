package com.tyranor.next.n2system;

import com.google.gson.Strictness;
import com.google.gson.stream.JsonReader;
import com.google.gson.stream.JsonToken;
import java.io.IOException;
import java.io.StringReader;

/** Immutable per-launch settings. Never use a setting as a path or a profile selector. */
final class LaunchSettings {
    static final String EXTRA = LaunchRequest.PREFIX + "SETTINGS_JSON";
    private static final LaunchSettings DEFAULTS = new LaunchSettings(false, 60, false, false);
    final boolean stretch, swapConfirmCancel, preferGles;
    final int fpsLimit;

    private LaunchSettings(boolean stretch, int fpsLimit, boolean swap, boolean preferGles) {
        this.stretch = stretch;
        this.fpsLimit = fpsLimit;
        this.swapConfirmCancel = swap;
        this.preferGles = preferGles;
    }

    // Only forward a bounded String to :game, never the caller's Bundle.
    static String bounded(Object value) {
        return value instanceof String && ((String) value).length() <= 4096 ? (String) value : "{}";
    }

    static LaunchSettings parse(Object value) {
        boolean stretch = false, swap = false, gles = false;
        int fps = 60;
        try (JsonReader json = new JsonReader(new StringReader(bounded(value)))) {
            json.setStrictness(Strictness.STRICT);
            if (json.peek() != JsonToken.BEGIN_OBJECT) return DEFAULTS;
            json.beginObject();
            while (json.hasNext()) {
                String key = json.nextName();
                JsonToken type = json.peek();
                switch (key) {
                    case "stretch":
                        stretch = type == JsonToken.BOOLEAN && json.nextBoolean();
                        if (type != JsonToken.BOOLEAN) json.skipValue();
                        break;
                    case "swapConfirmCancel":
                        swap = type == JsonToken.BOOLEAN && json.nextBoolean();
                        if (type != JsonToken.BOOLEAN) json.skipValue();
                        break;
                    case "fpsLimit":
                        fps = 60;
                        if (type == JsonToken.NUMBER) {
                            switch (json.nextString()) {
                                case "15": fps = 15; break;
                                case "30": fps = 30; break;
                                case "45": fps = 45; break;
                            }
                        } else json.skipValue();
                        break;
                    case "renderBackend":
                        gles = type == JsonToken.STRING && "gles".equals(json.nextString());
                        if (type != JsonToken.STRING) json.skipValue();
                        break;
                    default: json.skipValue();
                }
            }
            json.endObject();
            if (json.peek() != JsonToken.END_DOCUMENT) return DEFAULTS;
            return new LaunchSettings(stretch, fps, swap, gles);
        } catch (IOException | IllegalStateException | NumberFormatException malformed) {
            return DEFAULTS;
        }
    }

    int[] viewport(int availableWidth, int availableHeight, int width, int height) {
        if (stretch) return new int[] {availableWidth, availableHeight};
        double scale = Math.min((double) availableWidth / width, (double) availableHeight / height);
        return new int[] {Math.max(1, (int) Math.round(width * scale)),
                          Math.max(1, (int) Math.round(height * scale))};
    }

    long delayMillis(long elapsedNanos) {
        // Keep the old 16 ms cadence at 60; account for the time spent rendering.
        return Math.max(1, 1000 / fpsLimit - elapsedNanos / 1_000_000);
    }

    int gamepadKey(boolean buttonA) {
        return buttonA != swapConfirmCancel ? 40 : 41; // Return, Escape
    }

    @Override public String toString() {
        return "stretch=" + stretch + " fpsLimit=" + fpsLimit + " swapConfirmCancel=" + swapConfirmCancel
                + " renderBackend=" + (preferGles ? "gles" : "auto");
    }
}
