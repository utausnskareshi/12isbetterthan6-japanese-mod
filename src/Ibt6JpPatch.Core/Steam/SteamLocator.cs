using System.Diagnostics.CodeAnalysis;
using System.Runtime.Versioning;
using Microsoft.Win32;

namespace Ibt6JpPatch.Core.Steam;

/// <summary>
/// Finds the Steam installation of the game.
/// Order: every Steam library listed in libraryfolders.vdf → appmanifest_410110.acf → steamapps/common/&lt;installdir&gt;,
/// then the "Steam App 410110" uninstall entry, then the default folder name in each library.
/// The app list inside libraryfolders.vdf is deliberately NOT trusted (it can be stale).
/// </summary>
public sealed class SteamLocator
{
    private readonly Func<IEnumerable<string>> _steamRoots;
    private readonly Func<IEnumerable<string>> _uninstallLocations;

    public SteamLocator(Func<IEnumerable<string>> steamRoots, Func<IEnumerable<string>> uninstallLocations)
    {
        _steamRoots = steamRoots;
        _uninstallLocations = uninstallLocations;
    }

    /// <summary>Locator that reads the Windows registry.</summary>
    [SupportedOSPlatform("windows")]
    public static SteamLocator CreateForWindows() => new(WindowsRegistry.SteamRoots, WindowsRegistry.UninstallLocations);

    public IReadOnlyList<string> GetLibraryFolders()
    {
        var result = new List<string>();
        foreach (string root in _steamRoots().Where(IsAbsolute))
        {
            string normalizedRoot = Normalize(root);
            if (!Directory.Exists(normalizedRoot))
            {
                continue;
            }

            AddDistinct(result, normalizedRoot);
            foreach (string vdfPath in new[]
                     {
                         Path.Combine(normalizedRoot, "steamapps", "libraryfolders.vdf"),
                         Path.Combine(normalizedRoot, "config", "libraryfolders.vdf"),
                     })
            {
                if (!File.Exists(vdfPath))
                {
                    continue;
                }

                try
                {
                    var lib = Vdf.ParseFile(vdfPath)["libraryfolders"];
                    if (lib is null)
                    {
                        continue;
                    }

                    foreach (var (_, node) in lib.Children)
                    {
                        // New format: "0" { "path" "D:\\SteamLibrary" ... }   Old format: "1" "D:\\SteamLibrary"
                        // Steam always writes absolute paths. Anything else (old-format values such as "TimeNextStatsReport",
                        // relative paths) would be resolved against the folder the patcher happened to be started from.
                        string? path = node.Value ?? node.GetString("path");
                        if (IsAbsolute(path) && Directory.Exists(path))
                        {
                            AddDistinct(result, Normalize(path));
                        }
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // unreadable vdf: ignore, other sources may still work
                }
            }
        }

        return result;
    }

    public GameInstallation? FindGame()
    {
        var libraries = GetLibraryFolders();

        foreach (string lib in libraries)
        {
            string manifest = Path.Combine(lib, "steamapps", $"appmanifest_{GameInfo.SteamAppId}.acf");
            if (!File.Exists(manifest))
            {
                continue;
            }

            string installDir = GameInfo.Title;
            try
            {
                installDir = Vdf.ParseFile(manifest)["AppState"]?.GetString("installdir") ?? installDir;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
            }

            // Steam installs every app in <library>\steamapps\common\<installdir>, a single folder name.
            // A rooted path or ".." (a damaged or edited manifest) would lead outside the library.
            if (!IsFolderName(installDir))
            {
                installDir = GameInfo.Title;
            }

            var game = GameInstallation.TryCreate(Path.Combine(lib, "steamapps", "common", installDir), "Steamライブラリ");
            if (game is not null)
            {
                return game;
            }
        }

        foreach (string location in _uninstallLocations())
        {
            var game = GameInstallation.TryCreate(location, "アンインストール情報");
            if (game is not null)
            {
                return game;
            }
        }

        foreach (string lib in libraries)
        {
            var game = GameInstallation.TryCreate(Path.Combine(lib, "steamapps", "common", GameInfo.Title), "既定のフォルダ");
            if (game is not null)
            {
                return game;
            }
        }

        return null;
    }

    /// <summary>Full path without a trailing separator, except for a drive root ("D:\" must not become the relative "D:").</summary>
    internal static string Normalize(string path)
    {
        try
        {
            return Path.TrimEndingDirectorySeparator(Path.GetFullPath(path.Replace('/', Path.DirectorySeparatorChar)));
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return path;
        }
    }

    private static bool IsAbsolute([NotNullWhen(true)] string? path) => !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path);

    private static bool IsFolderName(string name) =>
        !string.IsNullOrWhiteSpace(name) && name is not ("." or "..")
        && name.IndexOfAny(['\\', '/', ':']) < 0 && name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;

    private static void AddDistinct(List<string> list, string path)
    {
        if (!list.Contains(path, StringComparer.OrdinalIgnoreCase))
        {
            list.Add(path);
        }
    }

    [SupportedOSPlatform("windows")]
    private static class WindowsRegistry
    {
        public static IEnumerable<string> SteamRoots()
        {
            var list = new List<string>();
            Add(list, RegistryHive.CurrentUser, RegistryView.Default, @"Software\Valve\Steam", "SteamPath");
            Add(list, RegistryHive.LocalMachine, RegistryView.Registry32, @"SOFTWARE\Valve\Steam", "InstallPath");
            Add(list, RegistryHive.LocalMachine, RegistryView.Registry64, @"SOFTWARE\Valve\Steam", "InstallPath");
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(pf86))
            {
                list.Add(Path.Combine(pf86, "Steam"));
            }

            return list;
        }

        public static IEnumerable<string> UninstallLocations()
        {
            var list = new List<string>();
            string key = $@"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\Steam App {GameInfo.SteamAppId}";
            Add(list, RegistryHive.LocalMachine, RegistryView.Registry64, key, "InstallLocation");
            Add(list, RegistryHive.LocalMachine, RegistryView.Registry32, key, "InstallLocation");
            return list;
        }

        private static void Add(List<string> list, RegistryHive hive, RegistryView view, string subKey, string valueName)
        {
            try
            {
                using var baseKey = RegistryKey.OpenBaseKey(hive, view);
                using var key = baseKey.OpenSubKey(subKey);
                if (key?.GetValue(valueName) is string s && !string.IsNullOrWhiteSpace(s))
                {
                    list.Add(s);
                }
            }
            catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or IOException)
            {
            }
        }
    }
}
