package com.tyranor.next.n2system;

import android.app.Activity;
import android.content.Intent;
import android.graphics.PixelFormat;
import android.os.*;
import android.util.Log;
import android.view.*;
import android.widget.FrameLayout;
import android.widget.Toast;
import java.io.File;
import java.util.ArrayDeque;
import static java.nio.charset.StandardCharsets.UTF_8;

public final class N2SystemActivity extends Activity implements SurfaceHolder.Callback {
    private static native long create(byte[] root, byte[] writable, boolean preferGles);
    private static native int size(long id);
    private static native int render(long id, Surface surface, double delta);
    private static native int pauseEngine(long id, boolean paused);
    private static native int input(long id, int kind, int code, float x, float y);
    private static native byte[] error(long id);
    private static native void destroy(long id);

    // NativeAOT remains loaded until process exit. Serialize destruction and
    // creation even when Android recreates this activity for another game.
    private static final Handler engine;
    static {
        HandlerThread thread = new HandlerThread("N2System");
        thread.start();
        engine = new Handler(thread.getLooper());
    }
    private SurfaceView view;
    private FrameLayout container;
    private TouchControls controls;
    private int width, height;
    private boolean touching;
    private boolean debugOn; // re-read from DebugSwitch on every resume
    private volatile LaunchSettings settings; // published to the engine thread as one immutable snapshot

    // Measured on the engine thread, read by the debug readout on the UI thread. Only real numbers:
    // frames actually presented, the time render() took, and the real view and frame sizes.
    private volatile String timing;
    private long measuredSince, measuredFrames, measuredNanos;

    // Engine state and input queue are confined to the creating thread.
    private final ArrayDeque<Runnable> events = new ArrayDeque<>();
    private Surface surface;
    private boolean resumed, stopped;
    private volatile boolean running;
    private long handle, previous;
    private final Runnable frame = this::draw;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        container = new FrameLayout(this);
        setContentView(container);
        settings = LaunchSettings.parse(getIntent().getStringExtra(LaunchSettings.EXTRA));
        Log.i("TYN-N2", "Settings: " + settings);
        open(getIntent().getStringExtra("root"));
    }

    @Override protected void onNewIntent(Intent next) {
        super.onNewIntent(next);
        LaunchSettings updated = LaunchSettings.parse(next.getStringExtra(LaunchSettings.EXTRA));
        boolean sameGame = getIntent().getStringExtra("root").equals(next.getStringExtra("root"));
        setIntent(next);
        if (!sameGame || settings.preferGles != updated.preferGles) {
            // Device creation runs once per session; onDestroy queues disposal before open.
            recreate();
            return;
        }
        if (settings.swapConfirmCancel != updated.swapConfirmCancel) {
            // A held button must not leave its old mapping pressed.
            send(2, 40, 0, 0);
            send(2, 41, 0, 0);
        }
        settings = updated;
        Log.i("TYN-N2", "Settings: " + settings);
        if (view != null) fit();
    }

    private void open(String path) {
        File work = new File(getFilesDir(), "runtime/" + LaunchRequest.key(path));
        engine.post(() -> {
            try {
                clearScriptCache(work);
                System.loadLibrary("tyn_n2");
                handle = create((path + "\0").getBytes(UTF_8), (work + "\0").getBytes(UTF_8), settings.preferGles);
                if (handle == 0) { failed(); return; }
                int dimensions = size(handle);
                if (dimensions == 0) { failed(); return; }
                runOnUiThread(() -> attach(dimensions >>> 16, dimensions & 65535));
            } catch (LinkageError | RuntimeException e) {
                stop(e.toString());
            }
        });
    }

    // The script compiler creates a private scratch directory for each launch.
    // Never traverse links or persistent savedata.
    private static void clearScriptCache(File work) {
        File[] dirs = work.listFiles(f -> f.getName().matches("scripts-[0-9a-f]{32}"));
        if (dirs == null) return;
        for (File dir : dirs) {
            try (java.util.stream.Stream<java.nio.file.Path> files = java.nio.file.Files.walk(dir.toPath())) {
                files.sorted(java.util.Comparator.reverseOrder()).forEach(p -> {
                    if (!p.toFile().delete()) Log.w("TYN-N2", "Cannot remove a stale script cache file");
                });
            } catch (java.io.IOException | java.io.UncheckedIOException e) {
                Log.w("TYN-N2", "Script cache cleanup failed", e);
            }
        }
    }

    private void attach(int w, int h) {
        if (isDestroyed() || isFinishing()) return;
        width = w;
        height = h;
        view = new SurfaceView(this);
        SurfaceHolder holder = view.getHolder();
        holder.setFormat(PixelFormat.RGBA_8888);
        holder.setFixedSize(w, h);
        holder.addCallback(this);
        view.setOnTouchListener(this::touch);
        container.addView(view);
        container.addOnLayoutChangeListener((v,l,t,r,b,ol,ot,or,ob) -> fit());
        fit();
        // Added after the SurfaceView, so only the overlay's own views take its touches; the rest of the
        // screen still reaches the game. It presses keys through the same queue as real input.
        controls = TouchControls.attach(this, container, new TouchControls.Sink() {
            @Override public void tap(int code) {
                // Down now, up a few ticks later: the engine samples once per frame, so a press that ends in
                // the same tick would be missed. send() drops both when the game is not running.
                send(1, code, 0, 0);
                engine.postDelayed(() -> send(2, code, 0, 0), 80);
            }

            @Override public void releaseAll() {
                for (int code : TouchKeys.CODES) send(2, code, 0, 0);
            }
        }, this::debugSnapshot);
        controls.setDebug(debugOn);
    }

    /** The debug readout's content: facts this host measures, never a placeholder. */
    private String debugSnapshot() {
        String text = timing;
        if (text == null) return null;
        int[] size = view == null ? null : new int[] {view.getWidth(), view.getHeight()};
        return text + "\nview " + (size == null ? "-" : size[0] + "x" + size[1]) + " of "
                + container.getWidth() + "x" + container.getHeight()
                + "\n" + settings + (running ? " \u00b7 running" : " \u00b7 paused");
    }

    private void fit() {
        if (container.getWidth() <= 0 || container.getHeight() <= 0) return;
        int[] size = settings.viewport(container.getWidth(), container.getHeight(), width, height);
        view.setLayoutParams(new FrameLayout.LayoutParams(size[0], size[1], Gravity.CENTER));
    }

    @Override public void onWindowFocusChanged(boolean focus) {
        super.onWindowFocusChanged(focus);
        if (focus) {
            WindowInsetsController control = getWindow().getInsetsController();
            if (control != null) {
                control.setSystemBarsBehavior(WindowInsetsController.BEHAVIOR_SHOW_TRANSIENT_BARS_BY_SWIPE);
                control.hide(WindowInsets.Type.systemBars());
            }
            // The insets settle a moment after focus; re-place the overlay then.
            if (controls != null) controls.refresh();
        }
    }

    @Override public void surfaceCreated(SurfaceHolder holder) {}
    @Override public void surfaceChanged(SurfaceHolder holder, int format, int w, int h) {
        Surface target = holder.getSurface();
        engine.post(() -> { surface = target; sync(); });
    }
    @Override public void surfaceDestroyed(SurfaceHolder holder) {
        engine.post(() -> { surface = null; sync(); });
    }
    @Override protected void onResume() {
        super.onResume();
        debugOn = DebugSwitch.isOn();
        Log.i("TYN-N2", "Debug mode: " + (debugOn ? "on" : "off"));
        if (controls != null) controls.setDebug(debugOn);
        engine.post(() -> { resumed = true; sync(); });
    }
    @Override protected void onPause() {
        touching = false;
        if (controls != null) controls.release();
        engine.post(() -> { resumed = false; sync(); });
        super.onPause();
    }

    @Override protected void onDestroy() {
        engine.post(() -> {
            stopped = true;
            engine.removeCallbacks(frame);
            if (handle != 0) destroy(handle);
            handle = 0;
        });
        super.onDestroy();
    }

    private void sync() {
        if (stopped || handle == 0) return;
        boolean play = resumed && surface != null;
        if (play == running) return;
        running = play;
        if (!play) {
            engine.removeCallbacks(frame);
            events.clear();
            input(handle, 5, 1, 0, 0);
            for (int code : KEYS) input(handle, 2, code, 0, 0);
            for (int code : TouchKeys.CODES) input(handle, 2, code, 0, 0);
        }
        if (pauseEngine(handle, !play) != 0) { failed(); return; }
        if (play) {
            previous = 0;
            measuredSince = System.nanoTime();
            measuredFrames = 0;
            measuredNanos = 0;
            engine.post(frame);
        }
    }

    private void draw() {
        if (stopped || !running) return;
        long now = System.nanoTime();
        // Separate down/up by a tick even for very short taps.
        if (!events.isEmpty()) events.removeFirst().run();
        if (stopped) return;
        double delta = previous == 0 ? 1.0 / 60 : Math.min(0.1, (now - previous) * 1e-9);
        previous = now;
        int status = render(handle, surface, delta);
        if (status < 0) { failed(); return; }
        // Publish measured timing for the debug readout, at most a few times a second.
        measuredNanos += System.nanoTime() - now;
        if (++measuredFrames >= 30) {
            long span = System.nanoTime() - measuredSince;
            if (span > 0) {
                timing = String.format(java.util.Locale.ROOT, "%.1f fps \u00b7 %.1f ms tick \u00b7 %d queued",
                        measuredFrames * 1e9 / span, measuredNanos / 1e6 / measuredFrames, events.size());
            }
            measuredSince = System.nanoTime();
            measuredFrames = 0;
            measuredNanos = 0;
        }
        if (status == 2) { stop(null); return; }
        engine.postDelayed(frame, settings.delayMillis(System.nanoTime() - now));
    }

    private void failed() { stop(new String(error(handle), UTF_8)); }
    private void stop(String reason) {
        stopped = true;
        runOnUiThread(() -> {
            if (reason != null) {
                Log.e("TYN-N2", reason);
                Toast.makeText(this, "N2System: " + reason.split("\n", 2)[0], Toast.LENGTH_LONG).show();
            }
            finish();
        });
    }

    private void send(int kind, int code, float x, float y) {
        engine.post(() -> {
            if (!running || stopped) return;
            Runnable event = () -> { if (input(handle, kind, code, x, y) != 0) failed(); };
            if (kind == 3) event.run();
            else events.addLast(event);
        });
    }

    private boolean touch(View v, MotionEvent e) {
        float x = Math.max(0, Math.min(width - 1, e.getX() * width / v.getWidth()));
        float y = Math.max(0, Math.min(height - 1, e.getY() * height / v.getHeight()));
        switch (e.getActionMasked()) {
            case MotionEvent.ACTION_DOWN: touching = true; send(4, 1, x, y); break;
            case MotionEvent.ACTION_MOVE: if (touching) send(3, 0, x, y); break;
            case MotionEvent.ACTION_UP:
            case MotionEvent.ACTION_CANCEL:
                if (touching) send(5, 1, x, y);
                touching = false;
                break;
        }
        return true;
    }

    private static final int[] KEYS = {40, 41, 79, 80, 81, 82, 66};
    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        int code;
        switch (event.getKeyCode()) {
            case KeyEvent.KEYCODE_BUTTON_A: code = settings.gamepadKey(true); break;
            case KeyEvent.KEYCODE_BUTTON_B: code = settings.gamepadKey(false); break;
            case KeyEvent.KEYCODE_DPAD_CENTER:
            case KeyEvent.KEYCODE_ENTER: code = 40; break;
            case KeyEvent.KEYCODE_BACK:
            case KeyEvent.KEYCODE_ESCAPE: code = 41; break;
            case KeyEvent.KEYCODE_DPAD_RIGHT: code = 79; break;
            case KeyEvent.KEYCODE_DPAD_LEFT: code = 80; break;
            case KeyEvent.KEYCODE_DPAD_DOWN: code = 81; break;
            case KeyEvent.KEYCODE_DPAD_UP: code = 82; break;
            case KeyEvent.KEYCODE_BUTTON_R1:
            case KeyEvent.KEYCODE_F9: code = 66; break;
            default: return super.dispatchKeyEvent(event);
        }
        if (event.getRepeatCount() == 0) send(event.getAction() == KeyEvent.ACTION_DOWN ? 1 : 2, code, 0, 0);
        return true;
    }
}
