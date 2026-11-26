using System.Text;

namespace Ibt6JpPatch.Core.Text;

/// <summary>
/// Line breaks for this tool's own Japanese messages (message boxes and the status label), put at natural places.
/// Windows breaks a message box line wherever it happens to be full, even inside a word (「置／き換え」「です／か？」,
/// seen on the real dialogs). Lines that already fit are never broken by Windows, so this breaks them first:
/// after 。！？, after 、）」 or before （「, at spaces, after a particle, after \ in a path; never against the basic
/// kinsoku rules, and inside a Latin word or a katakana word only when nothing else is possible.
/// Widths are those of Yu Gothic UI 9pt at 96 DPI, the Japanese message box font of Windows 10/11, measured with
/// TextRenderer (kanji 12 px, hiragana 10, katakana 9, 「」・ 6, Latin about 6–7, space 3). A message box line
/// holds 321 px of that font (measured on the real dialogs); the widths scale with the DPI together with the font.
/// </summary>
public static class MessageWrapper
{
    /// <summary>Line width for a message box (321 px measured; the rest is margin for wider glyphs such as W or %).</summary>
    public const int MessageBoxWidth = 300;

    /// <summary>Width of the status label line (560 px in the 9.75pt form font = 517 px of the reference font) less a margin.</summary>
    public const int StatusLabelWidth = 496;

    // Must not start a line (as in JapaneseLineBreaker, plus a few half-width ones).
    private const string NoStartChars =
        "、。，．・：；？！゛゜ヽヾゝゞ々ー）］｝」』】〕〉》’”〟ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶ〜～…‥),.!?:;%]}";

    // Must not end a line.
    private const string NoEndChars = "（［｛「『【〔〈《‘“〝([{";

    private const string SentenceEndChars = "。！？!?";
    private const string GoodBreakAfterChars = "、，）］｝」』】〕〉》：";
    private const string GoodBreakBeforeChars = "（［｛「『【〔〈《";
    private const string ClosingBracketChars = "）］｝」』】〕〉》)]}";

    // One-kana particles: after them a new phrase starts (内容に/変わって, 日本語に/置き換え).
    private const string ParticleChars = "がをにへでとのはもや";

    // Characters that belong to the word around them: no break between them and a letter or digit
    // ("data.win", "localization.csv", "1,560", "v1.0.0", "50%").
    private const string WordJoinChars = "._-+#@=~%$&',";

    /// <summary>Breaks every line of <paramref name="text"/> that is wider than <paramref name="maxWidth"/>.
    /// Existing line breaks are kept; continuation lines of a "・" or "※" bullet are indented by one full-width space.</summary>
    public static string Wrap(string text, int maxWidth)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxWidth, 100);
        var sb = new StringBuilder(text.Length + 16);
        string[] lines = text.Replace("\r\n", "\n", StringComparison.Ordinal).Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                sb.Append('\n');
            }

            WrapLine(lines[i], maxWidth, sb);
        }

        return sb.ToString();
    }

    /// <summary>Width of one line in pixels of the reference font (see the class remarks).</summary>
    public static int Width(string text)
    {
        int width = 0;
        foreach (Rune r in text.EnumerateRunes())
        {
            width += Width(r);
        }

        return width;
    }

    private static int Width(Rune r)
    {
        int c = r.Value;
        return c switch
        {
            < 0x20 => 0,
            ' ' => 3,
            < 0x7F => char.IsAsciiLetterOrDigit((char)c) ? 7 : 5,
            < 0x2000 => 8, // Latin-1, Latin Extended, Greek, Cyrillic
            0x3001 or 0x3002 => 8, // 、。
            (>= 0x3008 and <= 0x3011) or (>= 0x3014 and <= 0x301B) => 6, // 「」『』【】〈〉《》〔〕
            >= 0x3041 and <= 0x309F => 10, // hiragana
            0x30FB => 6, // ・
            >= 0x30A0 and <= 0x30FF => 9, // katakana, ー
            >= 0xFF61 and <= 0xFF9F => 7, // half-width katakana
            _ => 12, // kanji, full-width forms (（）！？：％), symbols (※ ― ～ …), the ideographic space
        };
    }

    private static void WrapLine(string line, int maxWidth, StringBuilder sb)
    {
        if (Width(line) <= maxWidth)
        {
            sb.Append(line);
            return;
        }

        string indent = line.Length > 0 && (line[0] == '・' || line[0] == '※') ? "　" : string.Empty;
        Rune[] runes = line.EnumerateRunes().ToArray();
        bool[] inPath = FindPaths(runes);
        int start = 0;
        bool first = true;
        while (start < runes.Length)
        {
            string prefix = first ? string.Empty : indent;
            int end = FindLineEnd(runes, inPath, start, maxWidth - Width(prefix));
            if (!first)
            {
                sb.Append('\n');
            }

            sb.Append(prefix).Append(Concat(runes, start, end).TrimEnd(' '));
            start = end;
            while (start < runes.Length && runes[start].Value == ' ')
            {
                start++; // the space a line was broken at is not carried to the next line
            }

            first = false;
        }
    }

    /// <summary>
    /// Marks the characters of absolute paths ("C:\…", "%USERPROFILE%\…"): from the drive to the end of the line,
    /// a quote or the next Japanese character. Inside a path a break after "\" is better than one at a space
    /// ("Program Files", "12 is Better Than 6" are folder names).
    /// </summary>
    private static bool[] FindPaths(Rune[] runes)
    {
        var inPath = new bool[runes.Length];
        for (int i = 0; i < runes.Length; i++)
        {
            int c = runes[i].Value;
            bool atWordStart = i == 0 || !(runes[i - 1].Value < 0x80 && char.IsAsciiLetterOrDigit((char)runes[i - 1].Value));
            bool drive = atWordStart && i + 2 < runes.Length && c < 0x80 && char.IsAsciiLetter((char)c)
                         && runes[i + 1].Value == ':' && runes[i + 2].Value == '\\';
            bool variable = atWordStart && c == '%' && ClosingPercentThenBackslash(runes, i);
            if (!drive && !variable)
            {
                continue;
            }

            int j = i;
            while (j < runes.Length && runes[j].Value is not ('"' or '\'') && Classify(runes[j].Value) == Script.Other && runes[j].Value < 0x3000)
            {
                inPath[j++] = true;
            }

            i = j;
        }

        return inPath;
    }

    private static bool ClosingPercentThenBackslash(Rune[] runes, int i)
    {
        for (int j = i + 1; j < runes.Length - 1 && j < i + 40; j++)
        {
            int c = runes[j].Value;
            if (c == '%')
            {
                return j > i + 1 && runes[j + 1].Value == '\\';
            }

            if (!(c < 0x80 && (char.IsAsciiLetterOrDigit((char)c) || c == '_')))
            {
                return false;
            }
        }

        return false;
    }

    /// <summary>End (exclusive) of the line that starts at <paramref name="start"/>.</summary>
    private static int FindLineEnd(Rune[] runes, bool[] inPath, int start, int budget)
    {
        int width = 0;
        int fit = start;
        while (fit < runes.Length && width + Width(runes[fit]) <= budget)
        {
            width += Width(runes[fit]);
            fit++;
        }

        if (fit == runes.Length)
        {
            return fit; // the rest fits
        }

        if (fit == start)
        {
            return start + 1; // a single character wider than the line goes alone
        }

        // Lines shorter than a third of the width only when there is no other place to break.
        int best = BestBreak(runes, inPath, start, fit, budget / 3);
        if (best < 0)
        {
            best = BestBreak(runes, inPath, start, fit, 0);
        }

        return best > start ? best : fit; // a word longer than the line (e.g. a path without spaces) is cut where it is full
    }

    /// <summary>The best place to break before index k (start &lt; k ≤ fit): the best kind, the longest line among equals.</summary>
    private static int BestBreak(Rune[] runes, bool[] inPath, int start, int fit, int minWidth)
    {
        int bestK = -1;
        int bestScore = -1;
        int width = 0;
        for (int k = start + 1; k <= fit; k++)
        {
            width += Width(runes[k - 1]);
            if (width < minWidth)
            {
                continue;
            }

            int score = BreakScore(runes, inPath, start, k);
            if (score >= 0 && score >= bestScore)
            {
                bestScore = score;
                bestK = k;
            }
        }

        return bestK;
    }

    /// <summary>How good a line break before index <paramref name="k"/> is (-1: not allowed). Spaces at the break
    /// disappear, so the characters that end and start the two lines are the nearest ones that are not spaces.</summary>
    private static int BreakScore(Rune[] runes, bool[] inPath, int start, int k)
    {
        int p = k - 1;
        while (p >= start && runes[p].Value == ' ')
        {
            p--;
        }

        int n = k;
        while (n < runes.Length && runes[n].Value == ' ')
        {
            n++;
        }

        if (p < start)
        {
            return -1; // the line would be empty
        }

        if (n == runes.Length)
        {
            return 3; // only spaces follow
        }

        int before = runes[p].Value;
        int after = runes[n].Value;
        if (Has(NoStartChars, after) || Has(NoEndChars, before))
        {
            return -1;
        }

        // A particle stays with the word in front of it: 「English」に, （Steam版）が, MOD の.
        bool particleNext = Classify(after) == Script.Hiragana;
        if (p != k - 1 || n != k)
        {
            // At a space: between Latin words the natural place; next to Japanese text or inside a path (a folder name
            // such as "Program Files") only when nothing better is near.
            return particleNext ? 0 : inPath[p] && n < inPath.Length && inPath[n] ? 1 : IsWordChar(before) && IsWordChar(after) ? 3 : 1;
        }

        if (IsWordChar(before) && IsWordChar(after))
        {
            return -1; // inside a Latin word, a number or a file name
        }

        if (Has(SentenceEndChars, before))
        {
            return 4;
        }

        if (Has(ClosingBracketChars, before) && particleNext)
        {
            return 0;
        }

        if (Has(GoodBreakAfterChars, before) || Has(GoodBreakBeforeChars, after))
        {
            return 3;
        }

        if (before is '\\' or '/')
        {
            return inPath[p] ? 3 : 2; // after a folder name
        }

        var a = Classify(before);
        var b = Classify(after);
        if (a == Script.Hiragana)
        {
            if (b == Script.Hiragana)
            {
                return 0;
            }

            // A lone kana between kanji that is not a particle is part of a compound verb: 切り/替え, 置き/換え, 書き/換え.
            bool loneOkurigana = b == Script.Kanji && p > 0 && Classify(runes[p - 1].Value) == Script.Kanji && !Has(ParticleChars, before);
            return loneOkurigana ? 0 : 2; // after a particle or an ending, before the next word
        }

        if (b == Script.Hiragana || (a == b && a is Script.Kanji or Script.Katakana))
        {
            return 0; // inside a word: 戻/します, ツール/の, 整合/性, インス/トール
        }

        return 1;
    }

    private enum Script
    {
        Other,
        Hiragana,
        Katakana,
        Kanji,
    }

    private static Script Classify(int c) => c switch
    {
        >= 0x3041 and <= 0x309F => Script.Hiragana,
        (>= 0x30A1 and <= 0x30FA) or (>= 0x30FC and <= 0x30FF) or (>= 0x31F0 and <= 0x31FF) => Script.Katakana,
        0x3005 or (>= 0x3400 and <= 0x4DBF) or (>= 0x4E00 and <= 0x9FFF) or (>= 0xF900 and <= 0xFAFF) or >= 0x20000 => Script.Kanji,
        _ => Script.Other,
    };

    private static bool IsWordChar(int c) =>
        (c < 0x2000 && c is not (' ' or '\\' or '/') && (char.IsLetterOrDigit((char)c) || WordJoinChars.Contains((char)c)))
        || c is >= 0xFF10 and <= 0xFF19 or (>= 0xFF21 and <= 0xFF3A) or (>= 0xFF41 and <= 0xFF5A); // full-width letters and digits

    private static bool Has(string set, int c) => c <= 0xFFFF && set.Contains((char)c);

    private static string Concat(Rune[] runes, int start, int end)
    {
        var sb = new StringBuilder();
        for (int i = start; i < end; i++)
        {
            sb.Append(runes[i].ToString());
        }

        return sb.ToString();
    }
}
