// LAST BELL - Android native shim
//
// This compiles into libraylib.so together with static raylib 6.0 and the NDK's
// android_native_app_glue. raylib's android_main() (in rcore_android.c) calls the
// app's main(); we define main() here and use it as the hand-off point to the
// .NET runtime: the C# MainActivity registers the managed game entry via
// raylib_android_set_game_main(), and main() blocks on the android_main thread
// (the thread raylib requires InitWindow to be called from) until that happens.

#include <unistd.h>

typedef void (*game_main_fn)(void);

static volatile game_main_fn g_game_main = 0;

// Called from C# (Marshal.GetFunctionPointerForDelegate) before the native thread starts.
void raylib_android_set_game_main(game_main_fn fn)
{
    g_game_main = fn;
}

// Called by raylib's android_main() once the native activity is up.
int main(int argc, char **argv)
{
    (void)argc; (void)argv;

    // Wait for the .NET runtime (started by MonoRuntimeProvider before any
    // activity) to hand over the game entry point. Timeout after ~3 minutes.
    int waited_ms = 0;
    while (!g_game_main)
    {
        usleep(5000);          // 5 ms
        waited_ms += 5;
        if (waited_ms > 180000) return 1;
    }

    g_game_main();             // runs InitWindow + the game loop + CloseWindow
    return 0;
}
