package com.tyranor.next.n2system;

import java.util.TreeSet;

/**
 * The keys the on-screen strip can press, grouped into pages. Pure data, shared by every profile.
 *
 * <p>Only codes this host can really deliver are listed. Each one is an SDL3 scancode that
 * {@code NitroSharp.Rebuild/Input/InputContext.CreateDefaultMap} binds to an action (Return, Space and the
 * mouse buttons advance; Escape and Backspace go back; the arrows are exported to the
 * {@code SYSTEM_x360_*_button_down} variables scripts read). The letters are the shortcuts the
 * scripts register with {@code SetShortcut}; they open the game's own screens, nothing is drawn by the host. Keys the engine binds but never consumes or
 * exports (left/right Ctrl for Skip, the wheel, shoulders and NorthY on the null gamepad) are deliberately
 * absent: a button that presses them would look like a control while doing nothing.
 */
final class TouchKeys {
    private TouchKeys() {
    }

    /**
     * One button: a label, the scancode to send, and the string resource naming the action the engine binds to
     * it (0 when the key has no single action name). No key is held down: this engine samples input once per
     * frame and only exposes edge-triggered actions, so a held key would be indistinguishable from a tap.
     */
    static final class Key {
        final String label;
        final int code;
        final int hint;

        Key(String label, int code, int hint) {
            this.label = label;
            this.code = code;
            this.hint = hint;
        }
    }

    static final class Page {
        /** String resource of the page name. */
        final int title;
        final Key[] keys;

        Page(int title, Key... keys) {
            this.title = title;
            this.keys = keys;
        }
    }

    // SDL3 scancodes, the values the engine's default input map expects.
    static final int RETURN = 40;
    static final int ESCAPE = 41;
    static final int A = 4;
    static final int B = 5;
    static final int C = 6;
    static final int L = 15;
    static final int M = 16;
    static final int N = 17;
    static final int P = 19;
    static final int Q = 20;
    static final int S = 22;
    static final int BACKSPACE = 42;
    static final int SPACE = 44;
    static final int RIGHT = 79;
    static final int LEFT = 80;
    static final int DOWN = 81;
    static final int UP = 82;
    static final int KEYPAD_ENTER = 88;

    private static Key key(String label, int code) {
        return new Key(label, code, 0);
    }

    private static Key key(String label, int code, int hint) {
        return new Key(label, code, hint);
    }

    static final Page[] PAGES = {
            // What a touch-only player cannot reach otherwise: advance, back and the game's menu.
            new Page(R.string.touch_page_main,
                    key("Enter", RETURN, R.string.touch_hint_ok),
                    key("Space", SPACE, R.string.touch_hint_ok),
                    key("Esc", ESCAPE, R.string.touch_hint_back),
                    key("Bksp", BACKSPACE, R.string.touch_hint_back),
                    key("KP-Ent", KEYPAD_ENTER, R.string.touch_hint_ok),
                    key("M", M, R.string.touch_hint_menu)),
            new Page(R.string.touch_page_menu,
                    key("M", M, R.string.touch_hint_menu),
                    key("S", S, R.string.touch_hint_save),
                    key("L", L, R.string.touch_hint_load),
                    key("B", B, R.string.touch_hint_backlog),
                    key("A", A, R.string.touch_hint_auto),
                    key("N", N, R.string.touch_hint_skip),
                    key("Q", Q, R.string.touch_hint_quick_save),
                    key("P", P, R.string.touch_hint_quick_load),
                    key("C", C, R.string.touch_hint_config)),
            // The arrows: menus, choices and the script variables the engine exports from them.
            new Page(R.string.touch_page_nav,
                    key("\u2191", UP),
                    key("\u2193", DOWN),
                    key("\u2190", LEFT),
                    key("\u2192", RIGHT),
                    key("Enter", RETURN, R.string.touch_hint_ok),
                    key("Esc", ESCAPE, R.string.touch_hint_back)),
    };

    /** Every code any page can send, so a pause can release all of them. */
    static final int[] CODES = codes();

    private static int[] codes() {
        TreeSet<Integer> unique = new TreeSet<>();
        for (Page page : PAGES) {
            for (Key key : page.keys) {
                unique.add(key.code);
            }
        }
        int[] all = new int[unique.size()];
        int at = 0;
        for (int code : unique) {
            all[at++] = code;
        }
        return all;
    }
}
