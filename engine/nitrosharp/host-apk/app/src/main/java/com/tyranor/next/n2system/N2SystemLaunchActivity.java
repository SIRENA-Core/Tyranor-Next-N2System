package com.tyranor.next.n2system;

import android.app.Activity;
import android.content.Intent;
import android.net.Uri;
import android.os.Bundle;
import android.os.Environment;
import android.provider.Settings;
import android.widget.Toast;
import java.io.File;
import java.io.IOException;

public final class N2SystemLaunchActivity extends Activity {
    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        if (state == null) launch(true);
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code == 1) launch(false);
    }

    private void launch(boolean requestAccess) {
        try {
            Intent source = getIntent();
            Bundle extras = source.getExtras();
            String raw = LaunchRequest.parse(source.getAction(), k -> extras == null ? null : extras.get(k));
            if (!Environment.isExternalStorageManager()) {
                if (!requestAccess) throw new IOException("N2System needs access to the game directory");
                startActivityForResult(new Intent(Settings.ACTION_MANAGE_APP_ALL_FILES_ACCESS_PERMISSION,
                        Uri.parse("package:" + getPackageName())), 1);
                return;
            }
            File root = LaunchRequest.resolve(raw);
            if (!root.isDirectory() || !root.canRead()) throw new IOException("Cannot read game directory");
            String settings = LaunchSettings.bounded(extras.get(LaunchSettings.EXTRA));
            startActivity(new Intent(this, N2SystemActivity.class)
                    .putExtra("root", root.getPath()).putExtra(LaunchSettings.EXTRA, settings));
        } catch (IOException | RuntimeException ex) {
            Toast.makeText(this, ex.getMessage(), Toast.LENGTH_LONG).show();
        }
        finish();
    }
}
