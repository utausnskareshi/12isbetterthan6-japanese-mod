namespace Ibt6JpPatch.Core;

/// <summary>
/// Facts about the supported game build (Steam App 410110, build 3612466, last updated 2019-03-03).
/// Only file names and hashes are recorded here — never any of the game's own content.
/// </summary>
public static class GameInfo
{
    public const int SteamAppId = 410110;
    public const string Title = "12 is Better Than 6";

    /// <summary>Folders launched by the two Steam launch options (High / Low Resolution).</summary>
    public static readonly IReadOnlyList<string> VariantDirectories = ["12ibt6Hi", "12ibt6Low"];

    public const string ExecutableName = "12ibt6.exe";
    public const string ProcessName = "12ibt6";
    public const string LocalizationFileName = "localization.csv";

    /// <summary>The game loads this exact file name with font_add(); the patch puts a Japanese font under this name.</summary>
    public const string FontFileName = "NotoSerifCJKsc-Regular.otf";

    /// <summary>Column index of English in localization.csv (0 = Russian). The patch writes Japanese here.</summary>
    public const int EnglishColumn = 1;

    /// <summary>Value of <c>[game] text</c> in settings.ini that selects the English column.</summary>
    public const int EnglishLanguageNumber = 2;

    /// <summary>The game's language menu offers 7 languages (values 1–7); an empty column falls back to English.</summary>
    public const int SelectableLanguageCount = 7;

    /// <summary>The game's save folder under %APPDATA% (verified on the real game).</summary>
    public const string SaveFolderName = "_12ibt6";
    public const string SettingsFileName = "settings.ini";

    /// <summary>Name of the folder (inside the game root) where the patcher keeps backups and its state file.</summary>
    public const string BackupFolderName = "_JapanesePatchBackup";

    public static GameFingerprint OriginalFingerprint { get; } = new(
        CsvSha256: "C3FA89FDC7B94611D2A912771719FFEFA1C43FEB40E6308904F3E4F4BBDCD42D",
        CsvSize: 843_502,
        FontSha256: "EFA5E49879A789C1ECAD8F07E1813C7F9AA6C4B951FDBB5791D85D67345632D7",
        FontSize: 23_613_224);
}

/// <summary>Expected hashes of the unmodified files (injectable for tests).</summary>
public sealed record GameFingerprint(string CsvSha256, long CsvSize, string FontSha256, long FontSize);
