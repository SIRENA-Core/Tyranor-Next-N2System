package com.tyranor.next.n2system;

import org.junit.Test;
import static org.junit.Assert.*;
import java.util.Arrays;

public class LaunchSettingsTest {
    private static final String CUSTOM =
            "{\"fpsLimit\":30,\"stretch\":true,\"swapConfirmCancel\":true,\"renderBackend\":\"gles\"}";

    private static void defaults(Object raw) {
        LaunchSettings s = LaunchSettings.parse(raw);
        assertEquals(60, s.fpsLimit);
        assertFalse(s.stretch);
        assertFalse(s.swapConfirmCancel);
        assertFalse(s.preferGles);
    }

    @Test public void oldCallersAndNonStrings() {
        assertEquals("com.tyranor.next.extra.SETTINGS_JSON", LaunchSettings.EXTRA);
        for (Object raw : new Object[]{null, true, 3, new StringBuilder(CUSTOM), "", " ", "null", "{}", "[]"})
            defaults(raw);
    }

    @Test public void malformedDocumentCannotApplyPartialSettings() {
        for (String raw : new String[]{CUSTOM + " {}", CUSTOM + "!", "{stretch:true}", "{'stretch':true}",
                "{\"stretch\":true,}", "{\"stretch\":true,\"x\":", "{\"stretch\":true,\"x\":\"\\uZZZZ\"}",
                "{\"stretch\":true,\"x\":NaN}", "{\"stretch\":TRUE}", "[{\"stretch\":true}]"})
            defaults(raw);
    }

    @Test public void inputIsBoundedBeforeForwarding() {
        char[] spaces = new char[4096 - CUSTOM.length()];
        Arrays.fill(spaces, ' ');
        String exact = CUSTOM + new String(spaces);
        assertTrue(LaunchSettings.parse(LaunchSettings.bounded(exact)).preferGles);
        assertEquals("{}", LaunchSettings.bounded(exact + " "));
        defaults(exact + " ");
    }

    @Test public void fieldsDoNotCoerceOrSelectProfiles() {
        defaults("{\"stretch\":1,\"swapConfirmCancel\":\"true\",\"renderBackend\":\"GLES\",\"fpsLimit\":\"30\"}");
        defaults("{\"stretch\":null,\"swapConfirmCancel\":{},\"renderBackend\":true,\"fpsLimit\":[30]}");
        for (String bad : new String[]{"-15","0","24","61","30.0","3e1","2147483678","null","false"})
            defaults("{\"fpsLimit\":" + bad + "}");
        LaunchSettings s = LaunchSettings.parse(
                "{\"profileId\":\"other\",\"nested\":[{\"stretch\":true}],\"renderBackend\":\"vulkan\",\"fpsLimit\":45}");
        assertFalse(s.stretch);
        assertFalse(s.preferGles);
        assertEquals(45, s.fpsLimit);
    }

    @Test public void appliesToViewportFrameDelayAndButtons() {
        for (String raw : new String[]{"{}", CUSTOM, "{}"}) {
            LaunchSettings s = LaunchSettings.parse(LaunchSettings.bounded(raw));
            boolean custom = raw.equals(CUSTOM);
            int[] viewport = s.viewport(2340, 1080, 1280, 720);
            assertArrayEquals(new int[]{custom ? 2340 : 1920, 1080}, viewport);
            assertArrayEquals(new int[]{1920, custom ? 1200 : 1080}, s.viewport(1920, 1200, 1280, 720));
            assertEquals(custom ? 28 : 11, s.delayMillis(5_000_000));
            assertEquals(1, s.delayMillis(100_000_000));
            assertEquals(custom ? 41 : 40, s.gamepadKey(true));
            assertEquals(custom ? 40 : 41, s.gamepadKey(false));
            assertEquals(custom, s.preferGles);
            System.out.println(s + " viewport=" + Arrays.toString(viewport) + " delayAfter5ms="
                    + s.delayMillis(5_000_000) + " A/B=" + s.gamepadKey(true) + "/" + s.gamepadKey(false));
        }
    }

    @Test public void allFrameRates() {
        for (int fps : new int[]{15,30,45,60}) {
            LaunchSettings s = LaunchSettings.parse("{\"fpsLimit\":" + fps + "}");
            assertEquals(fps, s.fpsLimit);
            assertEquals(1000 / fps, s.delayMillis(0));
        }
    }
}
