using System;
using System.IO;
using System.Runtime.InteropServices;
using Android.App;
using Android.Content;
using Android.Content.PM;
using Android.OS;
using Android.Views;

namespace Viewwor;

/// <summary>
/// Android entry point. Extends NativeActivity, which loads libraylib.so and runs
/// raylib's android_main on its own thread. The .NET runtime is already running by
/// then (MonoRuntimeProvider starts before any activity), so OnCreate only has to:
///   1. point GamePaths at the app's files dir,
///   2. unpack the APK assets there (the game reads files from disk),
///   3. hand the managed game entry to the native shim, which runs it on the
///      android_main thread - the thread raylib requires InitWindow to be called from.
/// </summary>
// (no Label here: the launcher shows the application's - the ApplicationTitle build property)
[Activity(MainLauncher = true,
    ScreenOrientation = ScreenOrientation.Landscape,
    Theme = "@android:style/Theme.NoTitleBar.Fullscreen",
    ConfigurationChanges = ConfigChanges.Orientation | ConfigChanges.KeyboardHidden | ConfigChanges.ScreenSize | ConfigChanges.SmallestScreenSize)]
[MetaData("android.app.lib_name", Value = "raylib")]
public class MainActivity : NativeActivity
{
    [DllImport("raylib", CallingConvention = CallingConvention.Cdecl)]
    private static extern void raylib_android_set_game_main(IntPtr fn);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void GameMainFn();

    private static GameMainFn _keepAlive;   // root the delegate so the GC never collects it

    protected override void OnCreate(Bundle savedInstanceState)
    {
        GamePaths.Root = FilesDir.AbsolutePath;   // == raylib's internalDataPath
        DeviceScreen.Aspect = MeasureAspect();     // read by Program.Main before InitWindow

        // draw edge to edge, including beside a camera notch (Android 9+); Touch keeps its buttons clear of it
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            var lp = Window.Attributes;
            lp.LayoutInDisplayCutoutMode = LayoutInDisplayCutoutMode.ShortEdges;
            Window.Attributes = lp;
        }
        _keepAlive = RunGame;
        raylib_android_set_game_main(Marshal.GetFunctionPointerForDelegate(_keepAlive));

        base.OnCreate(savedInstanceState);         // loads libraylib.so, starts android_main
        Window.AddFlags(WindowManagerFlags.KeepScreenOn);
        HideSystemBars();
    }

    // ---------------------------------------------------------------- full screen
    public override void OnWindowFocusChanged(bool hasFocus)
    {
        base.OnWindowFocusChanged(hasFocus);
        if (!hasFocus) return;
        HideSystemBars();          // they come back after a swipe, a dialog or returning to the app
        ReadNotch();
    }

    /// <summary>Hides the status and navigation bars (a swipe from the edge shows them briefly).</summary>
    private void HideSystemBars()
    {
        if (OperatingSystem.IsAndroidVersionAtLeast(30))
        {
            Window.SetDecorFitsSystemWindows(false);
            var c = Window.InsetsController;
            if (c != null)
            {
                c.Hide(WindowInsets.Type.SystemBars());
                c.SystemBarsBehavior = (int)WindowInsetsControllerBehavior.ShowTransientBarsBySwipe;
            }
        }
        else
        {
#pragma warning disable CS0618, CA1422 // the pre-Android-11 way
            Window.DecorView.SystemUiVisibility = (StatusBarVisibility)(
                SystemUiFlags.ImmersiveSticky | SystemUiFlags.Fullscreen | SystemUiFlags.HideNavigation |
                SystemUiFlags.LayoutStable | SystemUiFlags.LayoutFullscreen | SystemUiFlags.LayoutHideNavigation);
#pragma warning restore CS0618, CA1422
        }
    }

    /// <summary>Long side / short side of the whole physical screen, whatever way up the activity started.</summary>
    private float MeasureAspect()
    {
        try
        {
            int w, h;
            if (OperatingSystem.IsAndroidVersionAtLeast(30))
            {
                var b = WindowManager.MaximumWindowMetrics.Bounds;
                w = b.Width(); h = b.Height();
            }
            else
            {
#pragma warning disable CS0618, CA1422
                var dm = new Android.Util.DisplayMetrics();
                WindowManager.DefaultDisplay.GetRealMetrics(dm);
#pragma warning restore CS0618, CA1422
                w = dm.WidthPixels; h = dm.HeightPixels;
            }
            int lo = Math.Min(w, h), hi = Math.Max(w, h);
            return lo > 0 ? (float)hi / lo : 0f;
        }
        catch (Exception e)
        {
            Console.WriteLine("LastBell: could not measure the screen: " + e.Message);
            return 0f;
        }
    }

    /// <summary>Tells Touch how much of the left / right edge a camera notch covers.</summary>
    private void ReadNotch()
    {
        if (!OperatingSystem.IsAndroidVersionAtLeast(28)) return;
        var cut = Window.DecorView.RootWindowInsets?.DisplayCutout;
        int width = Window.DecorView.Width;
        if (cut == null || width <= 0) { DeviceScreen.SafeLeft = DeviceScreen.SafeRight = 0; return; }
        DeviceScreen.SafeLeft = (float)cut.SafeInsetLeft / width;
        DeviceScreen.SafeRight = (float)cut.SafeInsetRight / width;
    }

    /// <summary>Runs on the android_main thread, called by the native shim.</summary>
    private static void RunGame()
    {
        UnpackAssets();
        Program.Main(Array.Empty<string>());
        // after Program.Main returns, the native shim returns too and the activity finishes
    }

    // ---------------------------------------------------------------- first-launch asset unpack
    private const string UnpackStamp = "v1.0.8";   // bump when assets change (1.0.4: new kick clips, assets/env; 1.0.5: character kit, clothing; 1.0.6: side and jump kicks; 1.0.7: MMA side kick, jump kick clip only; 1.0.8: jump kick legs cleaned)
    private const string ApkAssetDir = "lastbell";   // see the AndroidAsset Link in Viewwor.Android.csproj

    private static void UnpackAssets()
    {
        try
        {
            var ctx = Application.Context;
            string dst = Path.Combine(GamePaths.Root, "assets");
            string stamp = Path.Combine(dst, ".unpacked");
            // (the stamp also carries when this app was installed or last updated, so every new build unpacks afresh:
            // with the version text alone, an update that changed only a game's models kept the old ones)
            string want = UnpackStamp;
            try { want += ":" + ctx.PackageManager.GetPackageInfo(ctx.PackageName, (PackageInfoFlags)0).LastUpdateTime; } catch (Exception) { }
            if (File.Exists(stamp) && File.ReadAllText(stamp) == want && File.Exists(Path.Combine(dst, "body.lbm"))) return;

            Console.WriteLine("LastBell: unpacking game assets to " + dst);
            CopyTree(ctx, ApkAssetDir, dst);
            Directory.CreateDirectory(dst);
            // only mark the unpack done if the character mesh really arrived, so a bad unpack retries next launch
            if (File.Exists(Path.Combine(dst, "body.lbm"))) File.WriteAllText(stamp, want);
            else Console.WriteLine("LastBell: asset unpack found no body.lbm in the APK's " + ApkAssetDir + "/ folder");
            Console.WriteLine("LastBell: asset unpack done");
        }
        catch (Exception e)
        {
            Console.WriteLine("LastBell: asset unpack failed: " + e);
        }
    }

    private static void CopyTree(Context ctx, string src, string dst)
    {
        Directory.CreateDirectory(dst);
        string[] entries = ctx.Assets.List(src);
        if (entries == null) return;
        foreach (string name in entries)
        {
            string rel = src + "/" + name;
            if (name.EndsWith("/"))
            {
                CopyTree(ctx, rel, Path.Combine(dst, name.TrimEnd('/')));
            }
            else
            {
                string[] sub = ctx.Assets.List(rel);   // directories list back non-empty
                if (sub != null && sub.Length > 0 && !HasExtension(name))
                {
                    CopyTree(ctx, rel, Path.Combine(dst, name));
                }
                else
                {
                    using var s = ctx.Assets.Open(rel);
                    using var o = File.Create(Path.Combine(dst, name));
                    s.CopyTo(o);
                }
            }
        }
    }

    private static bool HasExtension(string name) => name.Contains('.');
}
