using System.Text;

namespace Ibt6JpPatch.Core.Csv;

/// <summary>
/// The game's localization.csv: UTF-8 (no BOM), CRLF lines, cells separated by ';' with no quoting.
/// The game's csv_load() treats line N (0-based) as row N and scr_translate(id) reads row id-1.
/// Edits replace single cells; everything else is written back byte-for-byte.
/// </summary>
public sealed class LocalizationCsv
{
    private const string LineSeparator = "\r\n";
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    private readonly List<string> _lines;

    private LocalizationCsv(List<string> lines) => _lines = lines;

    public int LineCount => _lines.Count;

    public static LocalizationCsv Parse(byte[] data)
    {
        if (data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF)
        {
            throw new InvalidDataException("localization.csv に BOM が付いています（想定外の形式です）。");
        }

        string text;
        try
        {
            text = Utf8NoBom.GetString(data);
        }
        catch (DecoderFallbackException ex)
        {
            throw new InvalidDataException("localization.csv が UTF-8 として読めません（想定外の形式です）。", ex);
        }

        // Splitting at CRLF and joining with CRLF always gives the bytes back, so check the lines themselves:
        // a lone CR or LF would make the row numbers differ from the game's own csv_load().
        string[] lines = text.Split(LineSeparator);
        if (lines.Any(l => l.AsSpan().IndexOfAny('\r', '\n') >= 0))
        {
            throw new InvalidDataException("localization.csv に CRLF 以外の改行があります（想定外の形式です）。");
        }

        return new LocalizationCsv([.. lines]);
    }

    /// <summary>Cell text for a scr_translate id (1-based row id), or null if the row/column does not exist.</summary>
    public string? GetCell(int id, int column)
    {
        int lineIndex = id - 1;
        if (lineIndex < 0 || lineIndex >= _lines.Count)
        {
            return null;
        }

        string[] cells = _lines[lineIndex].Split(';');
        return column < cells.Length ? cells[column] : null;
    }

    public void SetCell(int id, int column, string value)
    {
        if (value.IndexOfAny([';', '\r', '\n']) >= 0)
        {
            throw new ArgumentException($"id {id}: セルに使えない文字（; または改行）が含まれています。", nameof(value));
        }

        int lineIndex = id - 1;
        if (lineIndex < 0 || lineIndex >= _lines.Count)
        {
            throw new ArgumentOutOfRangeException(nameof(id), $"id {id} は CSV の範囲外です。");
        }

        string[] cells = _lines[lineIndex].Split(';');
        if (column >= cells.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(column), $"id {id} に列 {column} がありません。");
        }

        cells[column] = value;
        _lines[lineIndex] = string.Join(';', cells);
    }

    public byte[] ToBytes() => Utf8NoBom.GetBytes(string.Join(LineSeparator, _lines));
}
