# Devices, graphics settings and release builds

## What the engine does to fit the machine it runs on

| | what | where |
|---|---|---|
| Presets | Low, Medium, High, Ultra: shadow map 0 / 1024 / 2048 / 4096, MSAA off / off / on / on, the 3D scene drawn at 67 % / 85 % / 100 % / 100 % of the window's pixels, 60 fps cap (none on Ultra) | `Settings.Apply` |
| First run | starts on High (Medium on Android), measures the frame rate in the first fight and steps down one preset at a time while it is under 45 fps | `Settings.Tune` |
| Adaptive resolution | during a fight, when the frame rate falls under 88 % of its target the 3D scene is drawn at fewer pixels (down to 60 % of the chosen scale, in steps); it comes back when there is room. HUD and text stay sharp. | `Settings.Adapt` |
| Phones | 512-pixel environment textures instead of 1k, touch controls, landscape, the whole game compiled ahead of time through LLVM | `Gfx.TexSize`, `Touch.cs`, `android/` |
| No GPU at all | runs on Mesa's software OpenGL (how CI runs it) - for tests, not for play | |

The player's choices are kept in `lastbell_settings.txt` beside the game (`quality`, `shadows`, `msaa`, `vsync`,
`fullscreen`, `renderScale`, `fpsCap`, `autoTune`, `adaptive`). `adaptive=0` turns the adaptive resolution off.

Requirements: desktop OpenGL 3.3 (Windows, Linux, macOS 12+); Android 8.0+ on 64-bit ARM with OpenGL ES 3.

### What is not there, and what has not been tried

Said plainly, because "runs well on any device" is a claim only measurements on those devices can back:

- **Nothing here was run on a phone, or on a real graphics card, during this work.** The engine was built and
  measured on a machine without a GPU. CI builds the APK and checks what is in it (application id, name, version,
  the native library, the assets, the signature); it does not start it. Whether it plays well on a given phone is
  for you to try. Presets, first-run tuning and adaptive resolution are in the code and were exercised in software
  only.
- Characters loaded from model files have one level of detail: a crowd of 39k-triangle characters costs the same
  near and far. On a weak phone, use lighter models (the loader takes any triangle count) or the built-in body.
- Shadows on model-file characters are untested (the software renderer could not create the shadow map).
- 32-bit ARM, x86 Android, iOS, consoles and the web are not supported. iOS would need a raylib iOS port and an
  Apple toolchain; nothing in the repository does that.
- Adaptive resolution lowers pixels only. It does not drop shadows, lights or character detail under load.

## Desktop packages

    ./run publish win-x64        # or linux-x64, osx-arm64, osx-x64   ->  out/<rid>/

Self-contained: players do not install .NET. To ship a game of your own, copy its folder into the package as
`game` (`out/win-x64/game/game.json`). The "Build packages" workflow does all four desktop packages and wraps the
macOS one as an ad-hoc-signed `.app`; the builds are not code-signed, so Windows SmartScreen and macOS Gatekeeper
warn on first launch.

## Android

    ./run android                                           # the sample game
    ./run android starter com.yourname.backstreet "Back Street"   # games/starter, your id, your name

Needs the .NET `android` workload (`dotnet workload install android`), JDK 17, the Android SDK (platform 34,
build-tools 34) and NDK 27; `android/build_native.sh` builds raylib 6.0 for arm64 the first time. It is simpler to
let GitHub do it: **Actions > Build packages > Run workflow**, with the game folder, application id and name.

What sets a game apart on a phone:

| | how |
|---|---|
| the game itself | `-p:Game=<folder under games/>` - packed into the APK, started automatically |
| a game in its own repository | `-p:GameDir=<absolute path>` (`./run android <path> ...` does it): its `game.json`, data and assets are packed, not its repository or tools |
| application id | `-p:ApplicationId=com.yourname.yourgame` (two apps with the same id replace each other) |
| name under the icon | `-p:ApplicationTitle="Your Game"` |
| version | `-p:ApplicationVersion=10 -p:ApplicationDisplayVersion=1.1.0` - the first must go up with every release |
| icon | replace `android/Resources/mipmap-*/ic_launcher.png` |

**Signing.** Without a key the APK is signed with a debug key: fine for trying it on your own phone, not for a
store, and a later build signed differently will not install over it. For releases, create a keystore once and give
it to the workflow as repository secrets: `ANDROID_KEYSTORE_BASE64` (the keystore file, base64), 
`ANDROID_KEYSTORE_PASSWORD`, `ANDROID_KEY_ALIAS`. Keep the keystore safe: an app can only be updated by builds
signed with the same key.

**Google Play** wants an Android App Bundle (`.aab`) and a target API level that moves up every year; the project
builds an APK targeting API 34. For Play, add `-p:AndroidPackageFormat=aab` and raise `targetSdkVersion` in
`android/AndroidManifest.xml` to what Play currently asks for - neither was tried here.

## Releases

Pushing a tag `v*` runs "Build packages" and publishes a GitHub release with the four desktop packages, the APK
and their SHA-256 sums.
