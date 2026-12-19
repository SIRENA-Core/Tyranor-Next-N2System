#include <jni.h>
#include <android/native_window_jni.h>
#include <android/log.h>
#include <string.h>
#include "aether_n2system.h"

#define JNI(name) Java_com_tyranor_next_n2system_N2SystemActivity_##name
#define HANDLE ((void *)(intptr_t)id)

// Only the engine thread calls this bridge. Android paths arrive as UTF-8,
// not JNI modified UTF-8 (which splits supplementary characters).
JNIEXPORT jlong JNICALL JNI(create)(JNIEnv *env, jclass cls, jbyteArray dir, jbyteArray data) {
    if (aether_n2system_abi_version() != 1) return 0;
    jbyte *root = (*env)->GetByteArrayElements(env, dir, NULL);
    if (!root) return 0;
    jbyte *work = (*env)->GetByteArrayElements(env, data, NULL);
    void *handle = NULL;
    if (work) {
        int rc = aether_n2system_create((char *)root, (char *)work, 0, 0, &handle);
        (*env)->ReleaseByteArrayElements(env, data, work, JNI_ABORT);
        if (rc) handle = NULL;
    }
    (*env)->ReleaseByteArrayElements(env, dir, root, JNI_ABORT);
    return (jlong)(intptr_t)handle;
}

JNIEXPORT void JNICALL JNI(destroy)(JNIEnv *env, jclass cls, jlong id) {
    aether_n2system_destroy(HANDLE);
}

JNIEXPORT jint JNICALL JNI(pauseEngine)(JNIEnv *env, jclass cls, jlong id, jboolean paused) {
    return aether_n2system_pause(HANDLE, paused);
}

JNIEXPORT jint JNICALL JNI(input)(JNIEnv *env, jclass cls, jlong id, jint kind, jint code, jfloat x, jfloat y) {
    return aether_n2system_event(HANDLE, kind, code, x, y);
}

JNIEXPORT jbyteArray JNICALL JNI(error)(JNIEnv *env, jclass cls, jlong id) {
    const char *s = aether_n2system_last_error(HANDLE);
    if (!s) s = "N2 runtime error";
    __android_log_print(ANDROID_LOG_ERROR, "TYN-N2", "%s", s);
    jsize n = (jsize)strlen(s);
    jbyteArray bytes = (*env)->NewByteArray(env, n);
    if (bytes) (*env)->SetByteArrayRegion(env, bytes, 0, n, (const jbyte *)s);
    return bytes;
}

JNIEXPORT jint JNICALL JNI(size)(JNIEnv *env, jclass cls, jlong id) {
    aether_n2system_frame_info frame;
    if (aether_n2system_frame(HANDLE, &frame)) return 0;
    return (jint)((frame.width << 16) | frame.height);
}

// Keep the borrowed pixels on the native side. The compositor scales the
// buffer to the aspect-fitted SurfaceView; both strides may include padding.
JNIEXPORT jint JNICALL JNI(render)(JNIEnv *env, jclass cls, jlong id, jobject surface, jdouble dt) {
    if (aether_n2system_tick(HANDLE, dt)) return -1;
    int status = aether_n2system_status(HANDLE);
    if (status) return status;
    aether_n2system_frame_info f;
    if (aether_n2system_frame(HANDLE, &f) || !f.pixels || f.stride < f.width * 4) return -1;
    ANativeWindow *win = ANativeWindow_fromSurface(env, surface);
    if (!win) return 3;
    ANativeWindow_Buffer b;
    int rc = 3;
    if (ANativeWindow_lock(win, &b, NULL) == 0) {
        if (b.width == f.width && b.height == f.height && b.format == WINDOW_FORMAT_RGBA_8888) {
            for (uint32_t y = 0; y < f.height; y++)
                memcpy((uint8_t *)b.bits + y * b.stride * 4, f.pixels + y * f.stride, f.width * 4);
            rc = 0;
        }
        if (ANativeWindow_unlockAndPost(win)) rc = 3;
    }
    ANativeWindow_release(win);
    return rc;
}
