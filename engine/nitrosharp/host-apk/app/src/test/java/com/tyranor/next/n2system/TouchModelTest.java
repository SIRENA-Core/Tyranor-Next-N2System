package com.tyranor.next.n2system;

import org.junit.Test;
import static org.junit.Assert.assertEquals;
import static org.junit.Assert.assertTrue;

import java.util.HashSet;
import java.util.Set;

/**
 * The parts of the on-screen controls that need no Android runtime: the key catalogue, page cycling and value
 * clamping. The catalogue is checked against the codes the engine really binds, so a button cannot silently do
 * nothing.
 */
public class TouchModelTest {
    @Test public void pagesHaveKeysWithUniqueLabels() {
        assertTrue(TouchKeys.PAGES.length >= 2);
        for (TouchKeys.Page page : TouchKeys.PAGES) {
            assertTrue(page.keys.length > 0);
            Set<String> labels = new HashSet<>();
            for (TouchKeys.Key key : page.keys) {
                assertTrue("duplicate label " + key.label, labels.add(key.label));
            }
        }
    }

    @Test public void everyKeySendsAKeyCodeTheEngineBinds() {
        // The engine binds Return, Space, KeypadEnter (advance), Escape and Backspace (back), the four arrows
        // (menu movement and SYSTEM_x360_* variables). The letters are script shortcuts (SetShortcut).
        Set<Integer> bound = new HashSet<>();
        for (int code : new int[] {TouchKeys.RETURN, TouchKeys.SPACE, TouchKeys.KEYPAD_ENTER,
                TouchKeys.ESCAPE, TouchKeys.BACKSPACE, TouchKeys.UP, TouchKeys.DOWN,
                TouchKeys.LEFT, TouchKeys.RIGHT,
                TouchKeys.M, TouchKeys.S, TouchKeys.L, TouchKeys.B, TouchKeys.A, TouchKeys.N,
                TouchKeys.Q, TouchKeys.P, TouchKeys.C}) {
            bound.add(code);
        }
        for (TouchKeys.Page page : TouchKeys.PAGES) {
            for (TouchKeys.Key key : page.keys) {
                assertTrue(key.label + " sends " + key.code + ", which the engine does not use",
                        bound.contains(key.code));
            }
        }
    }

    @Test public void theKeysATouchPlayerCannotOtherwiseReachAreOnTheFirstPage() {
        Set<Integer> first = new HashSet<>();
        for (TouchKeys.Key key : TouchKeys.PAGES[0].keys) {
            first.add(key.code);
        }
        for (int needed : new int[] {TouchKeys.RETURN, TouchKeys.ESCAPE, TouchKeys.M}) {
            assertTrue("key code " + needed + " missing from the first page", first.contains(needed));
        }
    }

    @Test public void everyScriptShortcutHasAKeyOnTheMenuPage() {
        Set<Integer> menu = new HashSet<>();
        for (TouchKeys.Key key : TouchKeys.PAGES[1].keys) {
            menu.add(key.code);
            assertTrue(key.label + " has no hint", key.hint != 0);
        }
        // SDL3 scancodes of A B C L M N P Q S.
        for (int code : new int[] {4, 5, 6, 15, 16, 17, 19, 20, 22}) {
            assertTrue("key code " + code + " missing from the menu page", menu.contains(code));
        }
    }

    @Test public void codesCoverEveryPageSoAPauseCanReleaseThem() {
        Set<Integer> all = new HashSet<>();
        for (int code : TouchKeys.CODES) {
            all.add(code);
        }
        for (TouchKeys.Page page : TouchKeys.PAGES) {
            for (TouchKeys.Key key : page.keys) {
                assertTrue("code " + key.code + " is not released", all.contains(key.code));
            }
        }
        assertEquals(all.size(), TouchKeys.CODES.length);
    }

    @Test public void clampPullsValuesIntoRangeAndRepairsNaN() {
        assertEquals(0.2f, TouchPrefs.clamp(-5f, 0.2f, 1f, 0.85f), 0f);
        assertEquals(1f, TouchPrefs.clamp(7f, 0.2f, 1f, 0.85f), 0f);
        assertEquals(0.5f, TouchPrefs.clamp(0.5f, 0.2f, 1f, 0.85f), 0f);
        assertEquals(0.85f, TouchPrefs.clamp(Float.NaN, 0.2f, 1f, 0.85f), 0f);
    }

    @Test public void pagesCycleAndNeverLeaveTheCatalogue() {
        TouchPrefs prefs = new TouchPrefs(new FakeStore());
        assertEquals(0, prefs.page);
        for (int i = 1; i <= TouchKeys.PAGES.length * 2; i++) {
            int page = prefs.nextPage();
            assertEquals(i % TouchKeys.PAGES.length, page);
            assertTrue(page >= 0 && page < TouchKeys.PAGES.length);
        }
    }

    /** A store that only remembers nothing: enough for defaults, page cycling and clamping. */
    private static final class FakeStore implements android.content.SharedPreferences {
        @Override public java.util.Map<String, ?> getAll() { return java.util.Map.of(); }
        @Override public String getString(String k, String d) { return d; }
        @Override public Set<String> getStringSet(String k, Set<String> d) { return d; }
        @Override public int getInt(String k, int d) { return d; }
        @Override public long getLong(String k, long d) { return d; }
        @Override public float getFloat(String k, float d) { return d; }
        @Override public boolean getBoolean(String k, boolean d) { return d; }
        @Override public boolean contains(String k) { return false; }
        @Override public Editor edit() { return new NoopEditor(); }
        @Override public void registerOnSharedPreferenceChangeListener(OnSharedPreferenceChangeListener l) { }
        @Override public void unregisterOnSharedPreferenceChangeListener(OnSharedPreferenceChangeListener l) { }
    }

    private static final class NoopEditor implements android.content.SharedPreferences.Editor {
        @Override public android.content.SharedPreferences.Editor putString(String k, String v) { return this; }
        @Override public android.content.SharedPreferences.Editor putStringSet(String k, Set<String> v) { return this; }
        @Override public android.content.SharedPreferences.Editor putInt(String k, int v) { return this; }
        @Override public android.content.SharedPreferences.Editor putLong(String k, long v) { return this; }
        @Override public android.content.SharedPreferences.Editor putFloat(String k, float v) { return this; }
        @Override public android.content.SharedPreferences.Editor putBoolean(String k, boolean v) { return this; }
        @Override public android.content.SharedPreferences.Editor remove(String k) { return this; }
        @Override public android.content.SharedPreferences.Editor clear() { return this; }
        @Override public boolean commit() { return true; }
        @Override public void apply() { }
    }
}
