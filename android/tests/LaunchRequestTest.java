package com.tyranor.next.n2system;

import java.util.HashMap;

public final class LaunchRequestTest {
    public static void main(String[] args) throws Exception {
        var values = new HashMap<String, Object>();
        values.put("ENGINE", "n2system");
        values.put("PROTOCOL_VERSION", 1);
        values.put("GAME_DIR", "/storage/emulated/0/游戏");
        values.put("SETTINGS_JSON", false);
        java.util.function.Function<String, Object> read =
                k -> values.get(k.substring(LaunchRequest.PREFIX.length()));
        LaunchRequest.validate(LaunchRequest.parse(LaunchRequest.ACTION, read));
        for (Object[] bad : new Object[][] {
            {"ENGINE", "minori"}, {"PROTOCOL_VERSION", "1"}, {"PROTOCOL_VERSION", 2},
            {"GAME_DIR", "/storage/emulated/0/Android/data/x"}, {"GAME_DIR", "/data/local/tmp"},
            {"GAME_DIR", null}, {"GAME_DIR", "../relative"}
        }) {
            Object original = values.put((String)bad[0], bad[1]);
            try {
                LaunchRequest.validate(LaunchRequest.parse(LaunchRequest.ACTION, read));
                throw new AssertionError(bad[0]);
            } catch (IllegalArgumentException expected) {
                values.put((String)bad[0], original);
            }
        }
        System.out.println("LaunchRequest: OK");
    }
}
