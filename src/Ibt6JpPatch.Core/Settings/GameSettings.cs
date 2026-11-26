using System.Globalization;
using System.Text;

namespace Ibt6JpPatch.Core.Settings;

/// <summary>
/// The game's own settings.ini (%APPDATA%\_12ibt6\settings.ini). The selected language is
/// <c>[game] text="N.000000"</c> where N-1 is the CSV column (2 = English).
/// Only the value of that one key is ever changed. Every other byte of the file (BOM, encoding, line endings,
/// spacing, letter case, the other keys and sections) is written back exactly as it was.
/// </summary>
public sealed class GameSettings
{
    // Latin-1 maps every byte to one char and back, so a rewrite keeps bytes that are not valid UTF-8 (e.g. Shift_JIS).
    // The names and values this class looks at are ASCII.
    private static readonly Encoding Bytes = Encoding.Latin1;

    public GameSettings(string path) => FilePath = path;

    public string FilePath { get; }

    public static string DefaultPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), GameInfo.SaveFolderName, GameInfo.SettingsFileName);

    public static GameSettings Default() => new(DefaultPath);

    public bool Exists => File.Exists(FilePath);

    /// <summary>Raw value of [game] text (e.g. "6.000000", without quotes), or null when the file or the key is absent.</summary>
    public string? ReadLanguageRaw()
    {
        if (!Exists)
        {
            return null;
        }

        string text = Bytes.GetString(File.ReadAllBytes(FilePath));
        return FindLanguageValue(text) is { } v ? text.Substring(v.Start, v.Length) : null;
    }

    public int? ReadLanguage() => ParseLanguage(ReadLanguageRaw());

    /// <summary>The language number of a raw value ("2.000000" → 2); null when it is not a number the game could have written.</summary>
    public static int? ParseLanguage(string? raw) =>
        raw is not null && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out double v) && Math.Abs(v) <= 1_000_000
            ? (int)Math.Round(v)
            : null;

    public static string FormatValue(int language) => language.ToString("0.000000", CultureInfo.InvariantCulture);

    /// <summary>
    /// Replaces the value of the existing [game] text key. Returns false and changes nothing when the file or the key
    /// does not exist (the game then asks for a language on its first start; this tool never adds the key).
    /// </summary>
    public bool WriteLanguageRaw(string rawValue)
    {
        if (rawValue.Length == 0 || !rawValue.All(c => c is (>= '0' and <= '9') or '.' or '-' or '+'))
        {
            throw new ArgumentException($"言語の値として使えない文字列です: {rawValue}", nameof(rawValue));
        }

        if (!Exists)
        {
            return false;
        }

        string text = Bytes.GetString(File.ReadAllBytes(FilePath));
        if (FindLanguageValue(text) is not { } v)
        {
            return false;
        }

        string updated = string.Concat(text.AsSpan(0, v.Start), rawValue, text.AsSpan(v.Start + v.Length));
        Util.FileUtil.WriteAllBytesAtomic(FilePath, Bytes.GetBytes(updated));
        if (ReadLanguageRaw() != rawValue)
        {
            throw new IOException($"設定ファイルの言語の値を書き換えられませんでした: {FilePath}");
        }

        return true;
    }

    /// <summary>
    /// Position of the value of the first "text" key inside a [game] section (the same one the reader uses, so a write
    /// always changes the value that is read). Lines may end with CRLF, LF or CR; a UTF-8 BOM before the first line is skipped.
    /// </summary>
    private static (int Start, int Length)? FindLanguageValue(string text)
    {
        bool inGame = false;
        int pos = text.StartsWith("ï»¿", StringComparison.Ordinal) ? 3 : 0;
        while (pos <= text.Length)
        {
            int end = text.IndexOfAny(['\r', '\n'], pos);
            if (end < 0)
            {
                end = text.Length;
            }

            var line = text.AsSpan(pos, end - pos);
            var trimmed = line.Trim(" \t");
            if (trimmed.Length >= 2 && trimmed[0] == '[' && trimmed[^1] == ']')
            {
                inGame = trimmed[1..^1].Trim(" \t").Equals("game", StringComparison.OrdinalIgnoreCase);
            }
            else if (inGame && line.IndexOf('=') is int eq and > 0 && line[..eq].Trim(" \t").Equals("text", StringComparison.OrdinalIgnoreCase))
            {
                int start = eq + 1;
                while (start < line.Length && line[start] is ' ' or '\t')
                {
                    start++;
                }

                int stop;
                if (start < line.Length && line[start] == '"')
                {
                    start++;
                    stop = line[start..].IndexOf('"') is int q and >= 0 ? start + q : line.TrimEnd(" \t").Length;
                }
                else
                {
                    stop = line.TrimEnd(" \t").Length;
                }

                return (pos + start, Math.Max(0, stop - start));
            }

            if (end >= text.Length)
            {
                break;
            }

            pos = end + (text[end] == '\r' && end + 1 < text.Length && text[end + 1] == '\n' ? 2 : 1);
        }

        return null;
    }
}
