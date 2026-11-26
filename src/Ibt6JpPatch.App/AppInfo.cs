using System.Reflection;
using System.Security.Principal;
using System.Text;

namespace Ibt6JpPatch.App;

internal static class AppInfo
{
    public const string Title = "12 is Better Than 6 日本語化パッチ";

    /// <summary>File shipped in the release ZIP next to the exe.</summary>
    public const string FontRelativePath = @"data\NotoSerifCJKjp-Regular.otf";

    /// <summary>SHA-256 of Noto Serif CJK JP Regular 2.003 (notofonts/noto-cjk tag Serif2.003).</summary>
    public const string FontSha256 = "D9854C7A8EF170B5A7932558856FD64EB8DE0B007CD823FED6F9F514AD2803D3";

    public const string ReadmeFileName = "README.txt";

    public static string Version =>
        typeof(AppInfo).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? typeof(AppInfo).Assembly.GetName().Version?.ToString(3)
        ?? "1.0.0";

    public static string BaseDirectory => AppContext.BaseDirectory;

    public static string FontPath => Path.Combine(BaseDirectory, FontRelativePath);

    public static string LogPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "12ibt6-jp-patch", "patcher.log");

    public static bool IsElevated
    {
        get
        {
            using var identity = WindowsIdentity.GetCurrent();
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        }
    }

    /// <summary>
    /// Replaces the user's profile folder (which contains the Windows user name) with %USERPROFILE% in text that is
    /// logged or shown in a message, since users are asked to attach both when they report a problem.
    /// </summary>
    public static string Mask(string text)
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        return profile.Length < 3 ? text : text.Replace(profile, "%USERPROFILE%", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Version comparison for "v1.2.0" style tool versions; null when either cannot be read.</summary>
    public static int? CompareVersions(string a, string b) =>
        System.Version.TryParse(a.Split('-', '+')[0], out var va) && System.Version.TryParse(b.Split('-', '+')[0], out var vb) ? va.CompareTo(vb) : null;
}

internal static class Log
{
    public static void Write(string message)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(AppInfo.LogPath)!);
            if (!File.Exists(AppInfo.LogPath))
            {
                // With a BOM, every version of Notepad shows the Japanese text correctly.
                File.WriteAllText(AppInfo.LogPath, string.Empty, new UTF8Encoding(encoderShouldEmitUTF8Identifier: true));
            }

            // Invariant culture: Japanese-calendar systems would otherwise log "08-11-26" (令和8年).
            string time = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
            File.AppendAllText(AppInfo.LogPath, AppInfo.Mask($"{time} [{AppInfo.Version}] {message}") + Environment.NewLine);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}

/// <summary>
/// Only one copy of the tool at a time (a second one could interfere with an operation of the first; the Core
/// additionally locks the game folder during an operation).
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private const string MutexName = @"Local\12ibt6-jp-patch";
    private readonly Mutex _mutex;

    private SingleInstance(Mutex mutex) => _mutex = mutex;

    /// <param name="wait">How long to wait for another copy to exit (a copy restarted as administrator waits for its predecessor).</param>
    public static SingleInstance? TryAcquire(TimeSpan wait)
    {
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, MutexName);
        }
        catch (UnauthorizedAccessException)
        {
            return null; // created by a copy running as administrator
        }

        try
        {
            if (!mutex.WaitOne(wait))
            {
                mutex.Dispose();
                return null;
            }
        }
        catch (AbandonedMutexException)
        {
            // The previous copy was killed: the mutex is ours now.
        }

        return new SingleInstance(mutex);
    }

    public void Dispose()
    {
        try
        {
            _mutex.ReleaseMutex();
        }
        catch (ApplicationException)
        {
        }

        _mutex.Dispose();
    }
}

/// <summary>Command line of the copy that <see cref="MainForm"/> starts as administrator.</summary>
internal sealed record StartOptions(bool Elevated, string? SettingsPath)
{
    public const string ElevatedFlag = "--elevated";
    public const string SettingsOption = "--settings";

    public static StartOptions Parse(string[] args)
    {
        bool elevated = args.Contains(ElevatedFlag, StringComparer.OrdinalIgnoreCase);
        int i = Array.FindIndex(args, a => string.Equals(a, SettingsOption, StringComparison.OrdinalIgnoreCase));
        string? settings = i >= 0 && i + 1 < args.Length && IsGameSettingsPath(args[i + 1]) ? args[i + 1] : null;
        return new StartOptions(elevated, settings);
    }

    /// <summary>
    /// The player's own settings.ini, passed on to a copy that runs as administrator: it may run under another
    /// account (an administrator's password typed into the UAC prompt) whose %APPDATA% is not the player's.
    /// Only a path that names the game's settings file is accepted.
    /// </summary>
    private static bool IsGameSettingsPath(string path)
    {
        try
        {
            return Path.IsPathFullyQualified(path)
                   && string.Equals(Path.GetFileName(path), Core.GameInfo.SettingsFileName, StringComparison.OrdinalIgnoreCase)
                   && string.Equals(Path.GetFileName(Path.GetDirectoryName(path)), Core.GameInfo.SaveFolderName, StringComparison.OrdinalIgnoreCase);
        }
        catch (ArgumentException)
        {
            return false;
        }
    }
}
