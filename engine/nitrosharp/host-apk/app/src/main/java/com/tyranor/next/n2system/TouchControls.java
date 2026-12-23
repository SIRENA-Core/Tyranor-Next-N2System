package com.tyranor.next.n2system;

import android.content.Context;
import android.graphics.Canvas;
import android.graphics.Color;
import android.graphics.Insets;
import android.graphics.Paint;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.os.Handler;
import android.os.Looper;
import android.text.SpannableString;
import android.text.Spanned;
import android.text.style.ForegroundColorSpan;
import android.text.style.RelativeSizeSpan;
import android.text.style.StyleSpan;
import android.util.TypedValue;
import android.view.Gravity;
import android.view.HapticFeedbackConstants;
import android.view.MotionEvent;
import android.view.View;
import android.view.ViewConfiguration;
import android.view.ViewGroup;
import android.view.WindowInsets;
import android.widget.CompoundButton;
import android.widget.FrameLayout;
import android.widget.HorizontalScrollView;
import android.widget.LinearLayout;
import android.widget.ScrollView;
import android.widget.SeekBar;
import android.widget.Switch;
import android.widget.TextView;

/**
 * The host's own overlay over the game: a floating ball that opens a strip of keys, a settings panel, and —
 * only when the player explicitly turns it on — a debug readout of values this host actually measures.
 *
 * <p>The engine maps only a handful of keys ({@link TouchKeys}), so the strip offers exactly those: a
 * touch-only player can reach advance, back, the arrows and the checkpoint save without a keyboard, and no
 * button claims a function the host cannot deliver. A press is queued into the game's input queue, which the
 * engine drains one event per tick, and its release is queued a few ticks later, so the press is always seen
 * and never left down; {@link #release()} covers a pause that falls between the two.
 *
 * <p>Only these views take touches. The game's SurfaceView keeps receiving everything else, and the overlay
 * never covers the game with a full-screen transparent layer.
 */
final class TouchControls {
    /** Where presses go: the host activity's serialized input queue. */
    interface Sink {
        /** One key press: down now, up on a later tick. */
        void tap(int code);

        /** Release every key the strip can send; used when the game pauses or ends. */
        void releaseAll();
    }

    /** Real measured state for the debug readout; never a guess or an animation of fake numbers. */
    interface DebugInfo {
        /** Lines of measured facts, or {@code null} when nothing is known yet. */
        String snapshot();
    }

    private static final long TAP_MS = 80;
    private static final long FOLD_MS = 6000;
    private static final long FADE_MS = 2500;
    private static final long DEBUG_MS = 500;

    private static final int COLLAPSED = 0;
    private static final int KEYS = 1;
    private static final int SETTINGS = 2;

    private final Context context;
    private final FrameLayout parent;
    private final Sink sink;
    private final DebugInfo debugInfo;
    private final TouchPrefs prefs;
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final float density;
    private final int edge;

    private final Fab fab;
    private final FrameLayout stripHost;
    private final FrameLayout settingsHost;
    private final TextView debugView;
    private int mode = COLLAPSED;
    private boolean debugOn;

    private final Runnable fold = new Runnable() {
        @Override
        public void run() {
            if (mode == KEYS) {
                setMode(COLLAPSED);
            }
        }
    };
    private final Runnable fadeOut = new Runnable() {
        @Override
        public void run() {
            if (mode == COLLAPSED) {
                fab.animate().alpha(idleAlpha()).setDuration(400).start();
            }
        }
    };
    private final Runnable debugTick = new Runnable() {
        @Override
        public void run() {
            if (!debugOn) {
                return;
            }
            String text = debugInfo == null ? null : debugInfo.snapshot();
            debugView.setText(text == null ? context.getString(R.string.touch_debug_waiting) : text);
            // The view has a fixed size: fit it to the new text, or the readout stays clipped.
            placeDebug();
            handler.postDelayed(this, DEBUG_MS);
        }
    };

    static TouchControls attach(Context context, FrameLayout parent, Sink sink, DebugInfo debugInfo) {
        return new TouchControls(context, parent, sink, debugInfo);
    }

    private TouchControls(Context context, FrameLayout parent, Sink sink, DebugInfo debugInfo) {
        this.context = context;
        this.parent = parent;
        this.sink = sink;
        this.debugInfo = debugInfo;
        this.prefs = new TouchPrefs(context.getSharedPreferences(TouchPrefs.FILE, Context.MODE_PRIVATE));
        this.density = context.getResources().getDisplayMetrics().density;
        this.edge = dp(8);
        this.debugOn = context.getSharedPreferences(TouchPrefs.FILE, Context.MODE_PRIVATE)
                .getBoolean("debug", false);

        stripHost = newPopupHost();
        settingsHost = newPopupHost();
        debugView = new TextView(context);
        debugView.setTextColor(Color.WHITE);
        debugView.setTextSize(TypedValue.COMPLEX_UNIT_SP, 11);
        debugView.setTypeface(Typeface.MONOSPACE);
        debugView.setPadding(dp(8), dp(4), dp(8), dp(4));
        GradientDrawable debugBackground = new GradientDrawable();
        debugBackground.setColor(Color.argb(170, 0, 0, 0));
        debugBackground.setCornerRadius(dp(8));
        debugView.setBackground(debugBackground);
        debugView.setVisibility(View.GONE);

        fab = new Fab(context);
        // Bottom to top: the readout never covers the strip or the ball, and the ball stays reachable.
        parent.addView(debugView, overlayParams());
        parent.addView(stripHost, overlayParams());
        parent.addView(settingsHost, overlayParams());
        parent.addView(fab, overlayParams());

        buildStrip();
        buildSettings();
        applyAlpha();
        parent.addOnLayoutChangeListener(new View.OnLayoutChangeListener() {
            @Override
            public void onLayoutChange(View v, int l, int t, int r, int b, int ol, int ot, int or, int ob) {
                if (r - l != or - ol || b - t != ob - ot) {
                    place();
                }
            }
        });
        parent.post(new Runnable() {
            @Override
            public void run() {
                place();
                scheduleFade();
            }
        });
        syncDebug();
    }

    /** The window insets change when the game enters immersive mode; re-place after that settles. */
    void refresh() {
        Runnable replace = new Runnable() {
            @Override
            public void run() {
                place();
            }
        };
        parent.post(replace);
        parent.postDelayed(replace, 700);
        syncDebug();
    }

    /**
     * Folds the strip and lets go of anything it may have pressed; call when the game pauses or ends. A tap
     * already releases itself a few ticks later, so this only matters for a pause in between.
     */
    void release() {
        handler.removeCallbacks(fold);
        handler.removeCallbacks(fadeOut);
        sink.releaseAll();
        setMode(COLLAPSED);
        // Re-posted by refresh() when the game comes back; the readout must not run while it is paused.
        handler.removeCallbacks(debugTick);
    }

    // ---- sizes and alpha

    private int dp(float value) {
        return Math.round(TypedValue.applyDimension(TypedValue.COMPLEX_UNIT_DIP, value,
                context.getResources().getDisplayMetrics()));
    }

    private int fabSize() {
        return dp(44 * prefs.scale);
    }

    private float idleAlpha() {
        return prefs.fade ? Math.max(0.12f, prefs.opacity * 0.3f) : prefs.opacity;
    }

    private void applyAlpha() {
        stripHost.setAlpha(prefs.opacity);
        // The settings stay readable at the lowest opacity, or the slider could not be found again.
        settingsHost.setAlpha(Math.max(prefs.opacity, 0.75f));
        fab.animate().cancel();
        fab.setAlpha(mode == COLLAPSED ? idleAlpha() : prefs.opacity);
    }

    private FrameLayout.LayoutParams overlayParams() {
        return new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT,
                Gravity.TOP | Gravity.START);
    }

    // ---- the strip

    private FrameLayout newPopupHost() {
        FrameLayout host = new FrameLayout(context);
        GradientDrawable background = new GradientDrawable();
        background.setColor(Color.argb(225, 16, 16, 22));
        background.setCornerRadius(dp(18));
        host.setBackground(background);
        host.setPadding(dp(4), dp(3), dp(4), dp(3));
        host.setVisibility(View.GONE);
        return host;
    }

    private void buildStrip() {
        TouchKeys.Page page = TouchKeys.PAGES[prefs.page];
        LinearLayout row = new LinearLayout(context);
        row.setOrientation(prefs.vertical ? LinearLayout.VERTICAL : LinearLayout.HORIZONTAL);

        TextView pageButton = pill(context.getString(page.title) + " \u203a");
        pageButton.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                prefs.nextPage();
                prefs.save();
                buildStrip();
                setMode(KEYS);
            }
        });
        row.addView(pageButton, buttonParams());
        for (TouchKeys.Key key : page.keys) {
            row.addView(newKeyButton(key), buttonParams());
        }
        TextView settingsButton = pill(context.getString(R.string.touch_settings));
        settingsButton.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                setMode(SETTINGS);
            }
        });
        row.addView(settingsButton, buttonParams());

        stripHost.removeAllViews();
        ViewGroup scroller = prefs.vertical ? new ScrollView(context) : new HorizontalScrollView(context);
        scroller.setOverScrollMode(View.OVER_SCROLL_NEVER);
        scroller.addView(row);
        stripHost.addView(scroller, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
    }

    private LinearLayout.LayoutParams buttonParams() {
        LinearLayout.LayoutParams lp = new LinearLayout.LayoutParams(
                ViewGroup.LayoutParams.WRAP_CONTENT, ViewGroup.LayoutParams.WRAP_CONTENT);
        lp.setMargins(dp(1), dp(1), dp(1), dp(1));
        return lp;
    }

    private TextView baseButton() {
        TextView button = new TextView(context);
        button.setTextColor(Color.WHITE);
        button.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13 * prefs.scale);
        button.setGravity(Gravity.CENTER);
        button.setMinWidth(dp(40 * prefs.scale));
        button.setMinHeight(dp(38 * prefs.scale));
        button.setPadding(dp(7 * prefs.scale), 0, dp(7 * prefs.scale), 0);
        button.setSingleLine(false);
        return button;
    }

    /** A page or settings button: the same size as a key, with a lighter rounded background. */
    private TextView pill(String text) {
        TextView button = baseButton();
        button.setText(text);
        button.setTypeface(Typeface.DEFAULT_BOLD);
        GradientDrawable background = new GradientDrawable();
        background.setColor(Color.argb(70, 255, 255, 255));
        background.setCornerRadius(dp(14));
        button.setBackground(background);
        return button;
    }

    private TextView newKeyButton(final TouchKeys.Key key) {
        final TextView button = baseButton();
        SpannableString text;
        if (prefs.hints && key.hint != 0) {
            text = new SpannableString(key.label + "\n" + context.getString(key.hint));
            int split = key.label.length();
            text.setSpan(new StyleSpan(Typeface.BOLD), 0, split, Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
            text.setSpan(new RelativeSizeSpan(0.68f), split + 1, text.length(), Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
            text.setSpan(new ForegroundColorSpan(Color.argb(190, 255, 255, 255)), split + 1, text.length(),
                    Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
        } else {
            text = new SpannableString(key.label);
            text.setSpan(new StyleSpan(Typeface.BOLD), 0, text.length(), Spanned.SPAN_EXCLUSIVE_EXCLUSIVE);
        }
        button.setText(text);
        button.setOnTouchListener(new View.OnTouchListener() {
            @Override
            public boolean onTouch(View v, MotionEvent event) {
                switch (event.getActionMasked()) {
                    case MotionEvent.ACTION_DOWN:
                        v.setAlpha(0.45f);
                        v.performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
                        touched();
                        return true;
                    case MotionEvent.ACTION_UP:
                        v.setAlpha(1f);
                        // Only a release inside the button counts, so dragging off it cancels the press.
                        if (inside(v, event)) {
                            sink.tap(key.code);
                        }
                        touched();
                        return true;
                    case MotionEvent.ACTION_CANCEL:
                        // A scroll of the strip took the gesture over.
                        v.setAlpha(1f);
                        return true;
                    default:
                        return true;
                }
            }
        });
        return button;
    }

    private static boolean inside(View v, MotionEvent e) {
        return e.getX() >= 0 && e.getY() >= 0 && e.getX() <= v.getWidth() && e.getY() <= v.getHeight();
    }

    // ---- the settings panel

    private void buildSettings() {
        LinearLayout column = new LinearLayout(context);
        column.setOrientation(LinearLayout.VERTICAL);
        column.setLayoutParams(new ViewGroup.LayoutParams(dp(300), ViewGroup.LayoutParams.WRAP_CONTENT));
        column.setPadding(dp(10), dp(6), dp(10), dp(6));

        TextView title = new TextView(context);
        title.setText(R.string.touch_set_title);
        title.setTextColor(Color.WHITE);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        title.setTextSize(TypedValue.COMPLEX_UNIT_SP, 14);
        column.addView(title);

        column.addView(seekRow(R.string.touch_set_opacity, Math.round(TouchPrefs.OPACITY_MIN * 100),
                Math.round(TouchPrefs.OPACITY_MAX * 100), Math.round(prefs.opacity * 100),
                new SeekBar.OnSeekBarChangeListener() {
                    @Override
                    public void onProgressChanged(SeekBar bar, int progress, boolean fromUser) {
                        if (fromUser) {
                            prefs.opacity = TouchPrefs.clamp((progress + Math.round(TouchPrefs.OPACITY_MIN * 100))
                                    / 100f, TouchPrefs.OPACITY_MIN, TouchPrefs.OPACITY_MAX, TouchPrefs.OPACITY_DEFAULT);
                            applyAlpha();
                        }
                    }

                    @Override
                    public void onStartTrackingTouch(SeekBar bar) {
                    }

                    @Override
                    public void onStopTrackingTouch(SeekBar bar) {
                        prefs.save();
                    }
                }));
        column.addView(seekRow(R.string.touch_set_size, Math.round(TouchPrefs.SCALE_MIN * 100),
                Math.round(TouchPrefs.SCALE_MAX * 100), Math.round(prefs.scale * 100),
                new SeekBar.OnSeekBarChangeListener() {
                    private float pending = prefs.scale;

                    @Override
                    public void onProgressChanged(SeekBar bar, int progress, boolean fromUser) {
                        if (fromUser) {
                            pending = TouchPrefs.clamp((progress + Math.round(TouchPrefs.SCALE_MIN * 100)) / 100f,
                                    TouchPrefs.SCALE_MIN, TouchPrefs.SCALE_MAX, TouchPrefs.SCALE_DEFAULT);
                        }
                    }

                    @Override
                    public void onStartTrackingTouch(SeekBar bar) {
                    }

                    @Override
                    public void onStopTrackingTouch(SeekBar bar) {
                        // Rebuilding the keys while the finger is down would make the bar jump: apply on release.
                        prefs.scale = pending;
                        prefs.save();
                        buildStrip();
                        place();
                    }
                }));

        LinearLayout direction = new LinearLayout(context);
        direction.setOrientation(LinearLayout.HORIZONTAL);
        direction.setGravity(Gravity.CENTER_VERTICAL);
        direction.addView(label(R.string.touch_set_expand),
                new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        final TextView horizontal = segment(R.string.touch_set_horizontal);
        final TextView vertical = segment(R.string.touch_set_vertical);
        View.OnClickListener choose = new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                prefs.vertical = v == vertical;
                prefs.save();
                markSegments(horizontal, vertical);
                buildStrip();
                place();
            }
        };
        horizontal.setOnClickListener(choose);
        vertical.setOnClickListener(choose);
        markSegments(horizontal, vertical);
        direction.addView(horizontal);
        direction.addView(vertical);
        column.addView(direction);

        column.addView(switchRow(R.string.touch_set_hints, prefs.hints, new CompoundButton.OnCheckedChangeListener() {
            @Override
            public void onCheckedChanged(CompoundButton b, boolean checked) {
                prefs.hints = checked;
                prefs.save();
                buildStrip();
                place();
            }
        }));
        column.addView(switchRow(R.string.touch_set_fade, prefs.fade, new CompoundButton.OnCheckedChangeListener() {
            @Override
            public void onCheckedChanged(CompoundButton b, boolean checked) {
                prefs.fade = checked;
                prefs.save();
                applyAlpha();
            }
        }));
        column.addView(switchRow(R.string.touch_set_fold, prefs.fold, new CompoundButton.OnCheckedChangeListener() {
            @Override
            public void onCheckedChanged(CompoundButton b, boolean checked) {
                prefs.fold = checked;
                prefs.save();
            }
        }));
        // Debug stays off until the player turns it on here, and the choice is remembered.
        column.addView(switchRow(R.string.touch_set_debug, debugOn, new CompoundButton.OnCheckedChangeListener() {
            @Override
            public void onCheckedChanged(CompoundButton b, boolean checked) {
                debugOn = checked;
                context.getSharedPreferences(TouchPrefs.FILE, Context.MODE_PRIVATE)
                        .edit().putBoolean("debug", checked).apply();
                syncDebug();
            }
        }));

        LinearLayout buttons = new LinearLayout(context);
        buttons.setOrientation(LinearLayout.HORIZONTAL);
        buttons.setGravity(Gravity.END);
        TextView reset = pill(context.getString(R.string.touch_set_reset));
        reset.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                prefs.ballX = 1f;
                prefs.ballY = 0f;
                prefs.save();
                place();
            }
        });
        TextView done = pill(context.getString(R.string.touch_set_done));
        done.setOnClickListener(new View.OnClickListener() {
            @Override
            public void onClick(View v) {
                setMode(KEYS);
            }
        });
        buttons.addView(reset, buttonParams());
        buttons.addView(done, buttonParams());
        column.addView(buttons);

        settingsHost.removeAllViews();
        ScrollView scroller = new ScrollView(context);
        scroller.setOverScrollMode(View.OVER_SCROLL_NEVER);
        scroller.addView(column);
        settingsHost.addView(scroller, new FrameLayout.LayoutParams(
                ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT));
    }

    private TextView label(int res) {
        TextView label = new TextView(context);
        label.setText(res);
        label.setTextColor(Color.WHITE);
        label.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        return label;
    }

    private View seekRow(int labelRes, int min, int max, int value, SeekBar.OnSeekBarChangeListener listener) {
        LinearLayout row = new LinearLayout(context);
        row.setOrientation(LinearLayout.HORIZONTAL);
        row.setGravity(Gravity.CENTER_VERTICAL);
        row.addView(label(labelRes), new LinearLayout.LayoutParams(dp(80), ViewGroup.LayoutParams.WRAP_CONTENT));
        SeekBar bar = new SeekBar(context);
        bar.setMax(max - min);
        bar.setProgress(Math.max(0, Math.min(max - min, value - min)));
        bar.setOnSeekBarChangeListener(listener);
        row.addView(bar, new LinearLayout.LayoutParams(0, ViewGroup.LayoutParams.WRAP_CONTENT, 1f));
        return row;
    }

    private View switchRow(int labelRes, boolean checked, CompoundButton.OnCheckedChangeListener listener) {
        Switch toggle = new Switch(context);
        toggle.setText(labelRes);
        toggle.setTextColor(Color.WHITE);
        toggle.setTextSize(TypedValue.COMPLEX_UNIT_SP, 13);
        toggle.setChecked(checked);
        toggle.setOnCheckedChangeListener(listener);
        return toggle;
    }

    private TextView segment(int res) {
        TextView segment = baseButton();
        segment.setText(res);
        segment.setMinWidth(dp(56));
        return segment;
    }

    private void markSegments(TextView horizontal, TextView vertical) {
        horizontal.setBackground(segmentBackground(!prefs.vertical));
        vertical.setBackground(segmentBackground(prefs.vertical));
    }

    private GradientDrawable segmentBackground(boolean selected) {
        GradientDrawable background = new GradientDrawable();
        background.setColor(selected ? Color.argb(110, 255, 255, 255) : Color.argb(30, 255, 255, 255));
        background.setCornerRadius(dp(12));
        return background;
    }

    // ---- the debug readout

    private void syncDebug() {
        handler.removeCallbacks(debugTick);
        debugView.setVisibility(debugOn ? View.VISIBLE : View.GONE);
        if (debugOn) {
            handler.post(debugTick);
        }
    }

    // ---- placement

    /** The area this overlay may use: the parent minus margins, system bars and the display cutout. */
    private int[] safe() {
        int left = edge;
        int top = edge;
        int right = parent.getWidth() - edge;
        int bottom = parent.getHeight() - edge;
        WindowInsets insets = parent.getRootWindowInsets();
        if (insets != null) {
            Insets bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
            left += bars.left;
            top += bars.top;
            right -= bars.right;
            bottom -= bars.bottom;
        }
        return new int[] {left, top, Math.max(left, right), Math.max(top, bottom)};
    }

    /** Top-left corners the ball can take: {@code {left, top, right, bottom}} in parent coordinates. */
    private int[] bounds(int size) {
        int[] s = safe();
        return new int[] {s[0], s[1], Math.max(s[0], s[2] - size), Math.max(s[1], s[3] - size)};
    }

    private void place() {
        if (parent.getWidth() == 0 || parent.getHeight() == 0) {
            return;
        }
        int size = fabSize();
        int[] b = bounds(size);
        move(fab, b[0] + prefs.ballX * (b[2] - b[0]), b[1] + prefs.ballY * (b[3] - b[1]), size, size);
        placePopup();
        placeDebug();
    }

    /** Bottom-left of the safe area, so the readout never sits under the ball or the game's own top-left UI. */
    private void placeDebug() {
        if (!debugOn) {
            return;
        }
        int[] s = safe();
        debugView.measure(View.MeasureSpec.makeMeasureSpec(s[2] - s[0], View.MeasureSpec.AT_MOST),
                View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED));
        int w = Math.min(debugView.getMeasuredWidth(), s[2] - s[0]);
        int h = debugView.getMeasuredHeight();
        move(debugView, s[0], Math.max(s[1], s[3] - h), w, h);
    }

    /** FrameLayout places a child by gravity and margin, so the position is a margin, not a translation. */
    private void move(View v, float x, float y, int w, int h) {
        FrameLayout.LayoutParams lp = (FrameLayout.LayoutParams) v.getLayoutParams();
        if (lp == null) {
            lp = overlayParams();
        }
        lp.width = w;
        lp.height = h;
        lp.leftMargin = Math.round(x);
        lp.topMargin = Math.round(y);
        // Mutating the params in place does not request a layout; set them again to apply the new position.
        v.setLayoutParams(lp);
    }

    private void placePopup() {
        if (mode == KEYS) {
            fitAndPlace(stripHost);
        } else if (mode == SETTINGS) {
            fitAndPlace(settingsHost);
        }
    }

    /**
     * Sizes a popup to its content, capped to the room beside or above/below the ball (the content then
     * scrolls), and puts it next to the ball on whichever side has more room.
     */
    private void fitAndPlace(FrameLayout host) {
        int pw = parent.getWidth();
        int ph = parent.getHeight();
        if (pw == 0 || ph == 0) {
            return;
        }
        int size = fabSize();
        float gap = dp(6);
        int[] b = bounds(size);
        float ballX = b[0] + prefs.ballX * (b[2] - b[0]);
        float ballY = b[1] + prefs.ballY * (b[3] - b[1]);
        boolean sideways = !prefs.vertical;
        boolean toLeft = ballX + size / 2f > pw / 2f;
        boolean below = ballY + size / 2f < ph / 2f;
        int maxW;
        int maxH;
        if (sideways) {
            maxW = (int) (toLeft ? ballX - gap - edge : pw - ballX - size - gap - edge);
            maxH = ph - 2 * edge;
        } else {
            maxH = (int) (below ? ph - ballY - size - gap - edge : ballY - gap - edge);
            maxW = pw - 2 * edge;
        }
        maxW = Math.max(maxW, dp(120));
        maxH = Math.max(maxH, dp(80));

        View content = ((ViewGroup) host.getChildAt(0)).getChildAt(0);
        // A fixed width (the settings column) must be measured at that width, as its scroller will lay it out.
        ViewGroup.LayoutParams contentParams = content.getLayoutParams();
        int widthSpec = contentParams != null && contentParams.width > 0
                ? View.MeasureSpec.makeMeasureSpec(contentParams.width, View.MeasureSpec.EXACTLY)
                : View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED);
        content.measure(widthSpec, View.MeasureSpec.makeMeasureSpec(0, View.MeasureSpec.UNSPECIFIED));
        int w = Math.min(content.getMeasuredWidth() + host.getPaddingLeft() + host.getPaddingRight(), maxW);
        int h = Math.min(content.getMeasuredHeight() + host.getPaddingTop() + host.getPaddingBottom(), maxH);

        float x;
        float y;
        if (sideways) {
            x = toLeft ? ballX - gap - w : ballX + size + gap;
            y = ballY + (size - h) / 2f;
        } else {
            x = ballX + (size - w) / 2f;
            y = below ? ballY + size + gap : ballY - gap - h;
        }
        move(host, Math.max(edge, Math.min(x, pw - w - edge)), Math.max(edge, Math.min(y, ph - h - edge)), w, h);
    }

    private void setMode(int next) {
        handler.removeCallbacks(fold);
        mode = next;
        stripHost.setVisibility(next == KEYS ? View.VISIBLE : View.GONE);
        settingsHost.setVisibility(next == SETTINGS ? View.VISIBLE : View.GONE);
        placePopup();
        if (next == KEYS && prefs.fold) {
            handler.postDelayed(fold, FOLD_MS);
        }
        touched();
    }

    /** Any interaction: show the ball clearly, keep the strip open, and schedule the fade. */
    private void touched() {
        fab.animate().cancel();
        fab.setAlpha(prefs.opacity);
        if (mode == KEYS && prefs.fold) {
            handler.removeCallbacks(fold);
            handler.postDelayed(fold, FOLD_MS);
        }
        scheduleFade();
    }

    private void scheduleFade() {
        handler.removeCallbacks(fadeOut);
        if (prefs.fade) {
            handler.postDelayed(fadeOut, FADE_MS);
        }
    }

    // ---- the floating ball

    /** Round translucent ball with three dots: a tap opens or folds the strip, a drag moves it. */
    private final class Fab extends View {
        private final Paint fill = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint ring = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final Paint dot = new Paint(Paint.ANTI_ALIAS_FLAG);
        private final int slop;
        private float downRawX;
        private float downRawY;
        private float startX;
        private float startY;
        private boolean dragging;

        Fab(Context context) {
            super(context);
            slop = ViewConfiguration.get(context).getScaledTouchSlop();
            fill.setColor(Color.argb(150, 12, 12, 16));
            ring.setStyle(Paint.Style.STROKE);
            ring.setStrokeWidth(density * 1.5f);
            ring.setColor(Color.argb(210, 255, 255, 255));
            dot.setColor(Color.WHITE);
        }

        @Override
        protected void onDraw(Canvas canvas) {
            float cx = getWidth() / 2f;
            float cy = getHeight() / 2f;
            float r = getWidth() * 0.34f;
            canvas.drawCircle(cx, cy, r, fill);
            canvas.drawCircle(cx, cy, r, ring);
            float d = Math.max(1.5f, r / 7f);
            canvas.drawCircle(cx - 3.2f * d, cy, d, dot);
            canvas.drawCircle(cx, cy, d, dot);
            canvas.drawCircle(cx + 3.2f * d, cy, d, dot);
        }

        @Override
        public boolean onTouchEvent(MotionEvent e) {
            switch (e.getActionMasked()) {
                case MotionEvent.ACTION_DOWN:
                    downRawX = e.getRawX();
                    downRawY = e.getRawY();
                    startX = getX();
                    startY = getY();
                    dragging = false;
                    touched();
                    return true;
                case MotionEvent.ACTION_MOVE: {
                    float dx = e.getRawX() - downRawX;
                    float dy = e.getRawY() - downRawY;
                    if (!dragging && Math.hypot(dx, dy) > slop) {
                        dragging = true;
                    }
                    if (dragging) {
                        int size = fabSize();
                        int[] b = bounds(size);
                        float x = Math.max(b[0], Math.min(startX + dx, b[2]));
                        float y = Math.max(b[1], Math.min(startY + dy, b[3]));
                        prefs.ballX = b[2] > b[0] ? (x - b[0]) / (b[2] - b[0]) : 1f;
                        prefs.ballY = b[3] > b[1] ? (y - b[1]) / (b[3] - b[1]) : 0f;
                        place();
                        touched();
                    }
                    return true;
                }
                case MotionEvent.ACTION_UP:
                    if (dragging) {
                        prefs.save();
                    } else {
                        performHapticFeedback(HapticFeedbackConstants.VIRTUAL_KEY);
                        setMode(mode == COLLAPSED ? KEYS : COLLAPSED);
                    }
                    return true;
                case MotionEvent.ACTION_CANCEL:
                    return true;
                default:
                    return super.onTouchEvent(e);
            }
        }
    }
}
