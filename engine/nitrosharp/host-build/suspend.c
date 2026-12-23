// Linked into libn2system.so with --wrap=pthread_kill.
//
// NativeAOT interrupts threads for a GC with a real-time signal and rewrites
// their context. On x86 devices that run this ARM64 library through a binary
// translator, such as an Android emulator, that corrupts the interrupted
// thread: wrong results, access violations, or a thread spinning forever
// while the GC waits for it. There the signal is not sent, and threads stop at
// the next P/Invoke or allocation, which the runtime checks anyway.
#include <signal.h>
#include <string.h>
#include <pthread.h>
#include <sys/system_properties.h>

int __real_pthread_kill(pthread_t thread, int sig);

static int is_translated(void) {
    char abis[PROP_VALUE_MAX] = "", bridge[PROP_VALUE_MAX] = "";
    __system_property_get("ro.product.cpu.abilist", abis);
    __system_property_get("ro.dalvik.vm.native.bridge", bridge);
    return strstr(abis, "x86") || (bridge[0] && strcmp(bridge, "0"));
}

int __wrap_pthread_kill(pthread_t thread, int sig) {
    static int translated = -1; // Racing threads store the same value.
    int value = __atomic_load_n(&translated, __ATOMIC_RELAXED);
    if (value < 0) {
        value = is_translated();
        __atomic_store_n(&translated, value, __ATOMIC_RELAXED);
    }
    if (value && sig == SIGRTMIN) return 0;
    return __real_pthread_kill(thread, sig);
}
