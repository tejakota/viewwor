namespace Viewwor;

/// <summary>
/// Where the game's read/write files live: the assets folder, the settings file and the save file.
/// Desktop: beside the executable. Android: the app's private files directory, where
/// MainActivity unpacks the APK assets on first launch (== raylib's internalDataPath).
/// </summary>
public static class GamePaths
{
#if LASTBELL_ANDROID
    public static string Root =
        System.Environment.GetFolderPath(System.Environment.SpecialFolder.Personal) ?? "/data/local/tmp";
#else
    public static readonly string Root = System.AppContext.BaseDirectory;
#endif
}

/// <summary>
/// The phone's screen, as MainActivity measured it before the game window opened (Android only; zeros on desktop).
/// </summary>
public static class DeviceScreen
{
    /// <summary>Long side / short side of the whole physical screen (e.g. 2400x1080 = 2.22); 0 = unknown.</summary>
    public static volatile float Aspect;
    /// <summary>Strips at the left / right edge hidden by a camera notch, as fractions of the screen width.</summary>
    public static volatile float SafeLeft, SafeRight;
}
