#!/bin/bash
# Builds libraylib.so (arm64-v8a) for LAST BELL: static raylib 6.0 (PLATFORM_ANDROID,
# GLES 3) + Android native_app_glue + our main shim, linked into one shared library.
# Works the same locally and in CI.
#
# Requires: ANDROID_NDK (path) and a raylib 6.0 source tree (RAYLIB_SRC, or it will
# clone tag 6.0 from github.com/raysan5/raylib).
set -euo pipefail

API=29                                   # raylib's recommended android API floor
HERE="$(cd "$(dirname "$0")" && pwd)"     # .../thelastbell/android

# ---------------------------------------------------------------- NDK
if [ -z "${ANDROID_NDK:-}" ]; then
    if [ -n "${ANDROID_SDK_ROOT:-}" ] && [ -d "$ANDROID_SDK_ROOT/ndk" ]; then
        ANDROID_NDK="$(ls -d "$ANDROID_SDK_ROOT"/ndk/* | sort -V | tail -1)"
    elif [ -n "${ANDROID_HOME:-}" ] && [ -d "$ANDROID_HOME/ndk" ]; then
        ANDROID_NDK="$(ls -d "$ANDROID_HOME"/ndk/* | sort -V | tail -1)"
    else
        echo "error: set ANDROID_NDK or ANDROID_SDK_ROOT" >&2; exit 1
    fi
fi
echo "Using NDK: $ANDROID_NDK"

case "$(uname -s)-$(uname -m)" in
    Linux-x86_64)  HOST_TAG="linux-x86_64" ;;
    Linux-aarch64) HOST_TAG="linux-arm64" ;;
    Darwin-*)      HOST_TAG="darwin-x86_64" ;;
    *)             HOST_TAG="linux-x86_64" ;;
esac
TOOL="$ANDROID_NDK/toolchains/llvm/prebuilt/$HOST_TAG/bin"
[ -d "$TOOL" ] || { echo "error: NDK toolchain dir not found under $ANDROID_NDK" >&2; exit 1; }
CC="$TOOL/clang --target=aarch64-linux-android${API}"
AR="$TOOL/llvm-ar"

# ---------------------------------------------------------------- raylib source
if [ -z "${RAYLIB_SRC:-}" ] || [ ! -d "$RAYLIB_SRC/src" ]; then
    RAYLIB_SRC="$(mktemp -d)/raylib-6.0"
    echo "Cloning raylib 6.0 source..."
    git clone --depth 1 --branch 6.0 https://github.com/raysan5/raylib.git "$RAYLIB_SRC"
fi
echo "Using raylib source: $RAYLIB_SRC"

# ---------------------------------------------------------------- compile
WORK="$(mktemp -d)"
trap 'rm -rf "$WORK"' EXIT

GLUE="$ANDROID_NDK/sources/android/native_app_glue"
CFLAGS="-O2 -c -mfix-cortex-a53-835769 -ffunction-sections -funwind-tables \
 -fstack-protector-strong -fPIC -Wa,--noexecstack -Wformat -no-canonical-prefixes \
 -D__ANDROID__ -DPLATFORM_ANDROID -DGRAPHICS_API_OPENGL_ES3 \
 -I$RAYLIB_SRC/src -I$GLUE"

cd "$RAYLIB_SRC/src"
for f in rcore rshapes rtextures rtext rmodels raudio; do
    echo "  CC $f.c"
    $CC $CFLAGS "$f.c" -o "$WORK/$f.o"
done

GLUE="$ANDROID_NDK/sources/android/native_app_glue"
echo "  CC android_native_app_glue.c"
$CC $CFLAGS -I"$GLUE" "$GLUE/android_native_app_glue.c" -o "$WORK/glue.o"

echo "  CC main_shim.c"
$CC $CFLAGS "$HERE/native/main_shim.c" -o "$WORK/shim.o"

# ---------------------------------------------------------------- link libraylib.so
OUT="$HERE/jniLibs/arm64-v8a/libraylib.so"
mkdir -p "$(dirname "$OUT")"
echo "  LD -> ${OUT#"$HERE/"}"
# --wrap=fopen: raylib's Android backend re-routes fopen to APK assets via __wrap_fopen;
# it must be applied at this final shared-object link (see rcore_android.c notes).
$TOOL/clang --target=aarch64-linux-android${API} -shared \
    -o "$OUT" \
    "$WORK"/rcore.o "$WORK"/rshapes.o "$WORK"/rtextures.o "$WORK"/rtext.o \
    "$WORK"/rmodels.o "$WORK"/raudio.o "$WORK"/glue.o "$WORK"/shim.o \
    -Wl,--wrap=fopen -Wl,--build-id -Wl,-z,noexecstack -Wl,-z,relro -Wl,-z,now \
    -llog -landroid -lEGL -lGLESv2 -lOpenSLES -lc -lm

# verify the exports the C# side needs
# (here-strings, not pipes: grep -q would close the pipe early and kill echo
# with SIGPIPE, which trips `pipefail` and fails the check)
SYM="$($TOOL/llvm-nm -D "$OUT")"
grep -q " T InitWindow" <<<"$SYM"                    || { echo "error: InitWindow not exported"; exit 1; }
grep -q " T android_main" <<<"$SYM"                  || { echo "error: android_main not exported"; exit 1; }
grep -q " T raylib_android_set_game_main" <<<"$SYM"  || { echo "error: shim export missing"; exit 1; }
echo "OK: $(du -h "$OUT" | cut -f1)  $OUT"
