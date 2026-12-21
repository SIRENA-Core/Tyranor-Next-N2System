package com.tyranor.next.n2system;

import android.content.SharedPreferences;

/**
 * The player's choices for the on-screen controls, kept per device: how the host draws its own overlay is a
 * property of the host, not of a game, so it must not be written into the game folder or the savedata.
 *
 * <p>Every stored value is repaired on read: a corrupt float falls back to its default and every fraction is
 * pulled into range, so a bad store can never place the ball off screen or make the strip unreadable.
 */
final class TouchPrefs {
    static final String FILE = "tyranor_touch_controls";
    static final float OPACITY_MIN = 0.2f;
    static final float OPACITY_MAX = 1f;
    static final float OPACITY_DEFAULT = 0.85f;
    static final float SCALE_MIN = 0.7f;
    static final float SCALE_MAX = 1.5f;
    static final float SCALE_DEFAULT = 1f;

    /** Position of the floating ball as a fraction of its free area; (1, 0) is the top-right corner. */
    float ballX = 1f;
    float ballY = 0f;
    /** Expand the key strip up/down instead of sideways. */
    boolean vertical;
    float opacity = OPACITY_DEFAULT;
    float scale = SCALE_DEFAULT;
    boolean hints = true;
    boolean fade = true;
    boolean fold = true;
    int page;

    private final SharedPreferences store;

    TouchPrefs(SharedPreferences store) {
        this.store = store;
        ballX = clamp(store.getFloat("ballX", ballX), 0f, 1f, 1f);
        ballY = clamp(store.getFloat("ballY", ballY), 0f, 1f, 0f);
        vertical = store.getBoolean("vertical", vertical);
        opacity = clamp(store.getFloat("opacity", opacity), OPACITY_MIN, OPACITY_MAX, OPACITY_DEFAULT);
        scale = clamp(store.getFloat("scale", scale), SCALE_MIN, SCALE_MAX, SCALE_DEFAULT);
        hints = store.getBoolean("hints", hints);
        fade = store.getBoolean("fade", fade);
        fold = store.getBoolean("fold", fold);
        int stored = store.getInt("page", 0);
        page = stored >= 0 && stored < TouchKeys.PAGES.length ? stored : 0;
    }

    void save() {
        store.edit()
                .putFloat("ballX", ballX).putFloat("ballY", ballY)
                .putBoolean("vertical", vertical)
                .putFloat("opacity", opacity).putFloat("scale", scale)
                .putBoolean("hints", hints).putBoolean("fade", fade).putBoolean("fold", fold)
                .putInt("page", page)
                .apply();
    }

    /** A value outside {@code [lo, hi]} is pulled in; NaN (a corrupt store) becomes {@code fallback}. */
    static float clamp(float value, float lo, float hi, float fallback) {
        if (Float.isNaN(value)) {
            return fallback;
        }
        return Math.max(lo, Math.min(hi, value));
    }

    /** Next page, wrapping: the strip is one row, so the page button cycles instead of listing them all. */
    int nextPage() {
        page = (page + 1) % TouchKeys.PAGES.length;
        return page;
    }
}
