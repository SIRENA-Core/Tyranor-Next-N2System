package com.tyranor.next.n2system;

import org.junit.Test;
import static org.junit.Assert.assertFalse;
import static org.junit.Assert.assertTrue;

import java.io.File;

/** The command stands in for getprop: a child JVM that prints the given value. */
public class DebugSwitchTest {
    public static final class Print {
        public static void main(String[] args) {
            System.out.println(args.length == 0 ? "" : args[0]);
        }
    }

    private static boolean read(String value) throws Exception {
        String java = new File(System.getProperty("java.home"), "bin/java").getPath();
        String classes = new File(Print.class.getProtectionDomain().getCodeSource().getLocation().toURI()).getPath();
        return DebugSwitch.isOn(java, "-cp", classes, Print.class.getName(), value);
    }

    @Test public void onlyOneTurnsItOn() throws Exception {
        assertTrue(read("1"));
        assertFalse(read("0"));
        assertFalse(read(""));
        assertFalse(read("true"));
        assertFalse(read("11"));
    }

    @Test public void anUnreadableSwitchIsOff() {
        assertFalse(DebugSwitch.isOn("/no/such/getprop", DebugSwitch.PROPERTY));
    }
}
