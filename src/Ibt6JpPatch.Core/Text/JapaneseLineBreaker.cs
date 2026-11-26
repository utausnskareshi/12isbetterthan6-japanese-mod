using System.Buffers;
using System.Globalization;
using System.Text;

namespace Ibt6JpPatch.Core.Text;

/// <summary>
/// Inserts GameMaker line breaks ('#') into Japanese text so that each line fits a wrap width.
/// GameMaker: Studio 1.4's draw_text_ext() only breaks lines at ASCII spaces, so without this a Japanese
/// sentence runs off the screen (verified in-game).
/// Implements basic kinsoku (line-start/line-end prohibition), hanging punctuation, keeps placeholders
/// such as {E} and Latin words unbroken, and balances line lengths.
/// </summary>
public sealed class JapaneseLineBreaker
{
    public const char GmsNewline = '#';

    // Must not start a line (JIS X 4051 strict set incl. small kana and long vowel mark).
    private const string NoStartChars =
        "、。，．・：；？！゛゜ヽヾゝゞ々ー）］｝」』】〕〉》〙〛’”〟‼⁇⁈⁉ぁぃぅぇぉっゃゅょゎゕゖァィゥェォッャュョヮヵヶ〜～…‥),.!?:;%]}>";

    // Must not end a line ('<' = start of a stage direction "<<...>>").
    private const string NoEndChars = "（［｛「『【〔〈《〘〚‘“〝([{<";

    // May hang past the right edge (ぶら下げ).
    private const string HangChars = "、。，．,.";

    // A line preferably ends right after one of these ('>' = end of a stage direction).
    private const string GoodBreakAfterChars = "、。，．！？」』）】〕〉》!?,.>";

    private readonly ITextMeasurer _measurer;
    private readonly int _missingAdvance;

    public JapaneseLineBreaker(ITextMeasurer measurer, int missingGlyphAdvance = FontMetrics.GamePixelsPerEm)
    {
        _measurer = measurer;
        _missingAdvance = missingGlyphAdvance;
    }

    /// <summary>
    /// Invisible marker: room reserved at the end of the text for something the game appends at runtime
    /// (a price, a key name). It always stays on the last line and is removed from the output.
    /// U+E000 (private use): the game's font has no glyph for it, so it must never be written to the CSV.
    /// </summary>
    public const char ReserveMarker = '\uE000';

    private const string ReserveMarkerString = "\uE000";

    /// <summary>Width of <see cref="ReserveMarker"/> (three full-width characters by default).</summary>
    public int ReserveWidth { get; init; } = 3 * FontMetrics.GamePixelsPerEm;

    /// <summary>Width of one line of text (ignores '#').</summary>
    public int MeasureLine(string line) => Tokenize(line.Replace(GmsNewline.ToString(), string.Empty, StringComparison.Ordinal)).Sum(t => t.Width);

    /// <summary>Lines after wrapping; existing '#' are kept as hard breaks.</summary>
    public IReadOnlyList<string> Wrap(string text, int maxWidth)
    {
        var result = new List<string>();
        foreach (string segment in text.Split(GmsNewline))
        {
            result.AddRange(WrapSegment(segment, maxWidth));
        }

        return result;
    }

    public string WrapToGms(string text, int maxWidth) => string.Join(GmsNewline, Wrap(text, maxWidth));

    private IEnumerable<string> WrapSegment(string segment, int maxWidth)
    {
        var tokens = Tokenize(segment);
        if (tokens.Count == 0)
        {
            return [string.Empty];
        }

        int total = tokens.Sum(t => t.Width);
        if (total <= maxWidth)
        {
            // Fits as it is: keep the text unchanged, except for the reserve marker, which must never reach the game.
            return [segment.Replace(ReserveMarkerString, string.Empty, StringComparison.Ordinal)];
        }

        // The fewest lines possible (fill every line) is the budget; never use more lines than that,
        // because speech bubbles and the dialogue box have limited height.
        var atMax = Layout(tokens, maxWidth);
        int lineCount = atMax.Count;
        if (lineCount == 0)
        {
            return [string.Empty]; // nothing but spaces: keep the (blank) line, and with it the manual '#' around it
        }

        if (lineCount == 1)
        {
            return atMax.Select(Render);
        }

        // Within that budget, choose the breaks with dynamic programming: natural break points
        // (after 、。」 or a stage direction, between phrases, not inside a katakana word or a compound)
        // and even line lengths, every line within the width.
        var best = OptimalLayout(tokens, maxWidth, lineCount);
        return (best ?? atMax).Select(Render);
    }

    private List<List<Token>>? OptimalLayout(List<Token> tokens, int maxWidth, int lineCount)
    {
        int n = tokens.Count;
        var prefix = new int[n + 1];
        for (int i = 0; i < n; i++)
        {
            prefix[i + 1] = prefix[i] + tokens[i].Width;
        }

        double target = tokens.Where(t => !t.IsSpace).Sum(t => t.Width) / (double)lineCount;
        var cost = new double[lineCount + 1, n + 1];
        var from = new int[lineCount + 1, n + 1];
        for (int l = 0; l <= lineCount; l++)
        {
            for (int k = 0; k <= n; k++)
            {
                cost[l, k] = double.PositiveInfinity;
                from[l, k] = -1;
            }
        }

        cost[0, 0] = 0;
        for (int l = 1; l <= lineCount; l++)
        {
            for (int k = 1; k <= n; k++)
            {
                if (k < n && !BreakAllowed(tokens, k))
                {
                    continue;
                }

                bool last = k == n;
                for (int j = k - 1; j >= 0; j--)
                {
                    if (j > 0 && !BreakAllowed(tokens, j))
                    {
                        continue;
                    }

                    // visible width of tokens[j..k) without leading/trailing spaces
                    int s = j;
                    while (s < k && tokens[s].IsSpace)
                    {
                        s++;
                    }

                    int e = k;
                    while (e > s && tokens[e - 1].IsSpace)
                    {
                        e--;
                    }

                    int visible = prefix[e] - prefix[s];
                    bool hanging = e > s && tokens[e - 1].Hang && visible - tokens[e - 1].Width <= maxWidth && !HasAsciiSpace(tokens, s, e);
                    if (visible > maxWidth && !hanging)
                    {
                        break; // moving j further left only makes the line wider
                    }

                    if (double.IsPositiveInfinity(cost[l - 1, j]) || s >= e)
                    {
                        continue;
                    }

                    double c = cost[l - 1, j] + LineCost(tokens, j, k, Math.Min(visible, maxWidth), target, maxWidth, last);
                    if (c < cost[l, k])
                    {
                        cost[l, k] = c;
                        from[l, k] = j;
                    }
                }
            }
        }

        if (double.IsPositiveInfinity(cost[lineCount, n]))
        {
            return null;
        }

        var lines = new List<List<Token>>();
        int pos = n;
        for (int l = lineCount; l > 0; l--)
        {
            int j = from[l, pos];
            lines.Insert(0, tokens.GetRange(j, pos - j));
            pos = j;
        }

        return lines;
    }

    private static double LineCost(List<Token> tokens, int start, int end, int visible, double target, int maxWidth, bool last)
    {
        double deviation = (visible - target) / maxWidth;
        if (last)
        {
            double c = visible < target ? 6 * deviation * deviation : 0;
            int chars = 0;
            for (int i = start; i < end; i++)
            {
                if (!tokens[i].IsSpace && tokens[i].Text[0] != ReserveMarker)
                {
                    chars += tokens[i].Text.Length;
                }
            }

            return chars <= 2 ? c + 8 : c;
        }

        double cost = -Quality(tokens, start, end) + (20 * deviation * deviation);
        if (visible < target * 0.4)
        {
            cost += 10; // a stub line just to reach a nice break point looks worse than a mid-phrase break
        }

        return cost;
    }

    /// <summary>Quality of breaking the line that starts at <paramref name="start"/> right before token <paramref name="at"/>.</summary>
    private static double Quality(List<Token> tokens, int start, int at)
    {
        Token? before = null;
        bool atSpace = false;
        for (int i = at - 1; i >= start; i--)
        {
            if (tokens[i].IsSpace)
            {
                atSpace = true;
                continue;
            }

            before = tokens[i];
            break;
        }

        Token? after = null;
        for (int i = at; i < tokens.Count; i++)
        {
            if (tokens[i].IsSpace)
            {
                atSpace = true;
                continue;
            }

            after = tokens[i];
            break;
        }

        return BreakQuality(before, after, atSpace);
    }

    /// <summary>How good a line break between token <paramref name="a"/> and <paramref name="b"/> looks.</summary>
    private static double BreakQuality(Token? a, Token? b, bool atSpace)
    {
        if (a is null || b is null)
        {
            return 0;
        }

        if (a.Value.InDirection && b.Value.InDirection && !a.Value.Text.Contains(">>", StringComparison.Ordinal))
        {
            return -6; // inside a stage direction "<<...>>"
        }

        if (IsConnector(a.Value.Text) || IsConnector(b.Value.Text))
        {
            return -10; // keep "{E} - 開ける" together
        }

        if (atSpace)
        {
            return 8;
        }

        if (a.Value.GoodBreakAfter)
        {
            return 10;
        }

        if (NoEndChars.Contains(b.Value.Text[0]))
        {
            return 6; // before an opening bracket or a stage direction "<<"
        }

        var ca = Classify(a.Value.Text[^1]);
        var cb = Classify(b.Value.Text[0]);
        return (ca, cb) switch
        {
            (CharClass.Hiragana, CharClass.Kanji or CharClass.Katakana or CharClass.Latin) => 5,
            (CharClass.Latin, _) or (_, CharClass.Latin) => 3,
            (CharClass.Kanji or CharClass.Katakana, CharClass.Hiragana) => -4,
            (CharClass.Kanji, CharClass.Kanji) => -6,
            (CharClass.Katakana, CharClass.Katakana) => -8,
            (CharClass.Katakana, CharClass.Kanji) => -5, // メキシコ|人, ガトリング|砲
            (CharClass.Kanji, CharClass.Katakana) => -2,
            (CharClass.Hiragana, CharClass.Hiragana) => -2,
            _ => 0,
        };
    }

    private static bool IsConnector(string tokenText) => tokenText is "-" or "–" or "—" or "=" or "+" or "/" or ":" or "：";

    private enum CharClass { Other, Hiragana, Katakana, Kanji, Latin }

    private static CharClass Classify(char c) => c switch
    {
        >= 'ぁ' and <= 'ゟ' => CharClass.Hiragana,
        >= '゠' and <= 'ヿ' or >= 'ㇰ' and <= 'ㇿ' => CharClass.Katakana,
        >= '一' and <= '鿿' or >= '㐀' and <= '䶿' or >= '豈' and <= '﫿' or '々' or '〆' => CharClass.Kanji,
        < '\u0080' or >= 'À' and <= 'ɏ' => CharClass.Latin,
        _ => CharClass.Other,
    };

    /// <summary>Greedy layout that fills every line as far as it fits: gives the fewest possible lines.</summary>
    private static List<List<Token>> Layout(List<Token> tokens, int width)
    {
        var lines = new List<List<Token>>();
        int n = tokens.Count;
        int s = 0;
        while (s < n)
        {
            while (s < n && tokens[s].IsSpace)
            {
                s++;
            }

            if (s >= n)
            {
                break;
            }

            int end = -1; // the last legal break at which the line still fits
            int widthSoFar = 0;
            int trailingSpaces = 0;
            for (int e = s + 1; e <= n; e++)
            {
                var t = tokens[e - 1];
                widthSoFar += t.Width;
                trailingSpaces = t.IsSpace ? trailingSpaces + t.Width : 0;
                int visible = widthSoFar - trailingSpaces;

                if (visible > width)
                {
                    // Hanging punctuation: let 、。 stick out instead of moving it to the next line, but only on a line
                    // without an ASCII space: draw_text_ext() re-wraps a line wider than the width at such a space.
                    if (t.Hang && visible - t.Width <= width && BreakAllowed(tokens, e) && !HasAsciiSpace(tokens, s, e))
                    {
                        end = e;
                    }

                    break;
                }

                if (e == n || BreakAllowed(tokens, e))
                {
                    end = e;
                }
            }

            if (end <= s)
            {
                // Nothing fits (very long word or a run of prohibited characters): overflow to the first legal break.
                end = s + 1;
                while (end < n && !BreakAllowed(tokens, end))
                {
                    end++;
                }
            }

            lines.Add(tokens.GetRange(s, end - s));
            s = end;
        }

        return lines;
    }

    private static bool BreakAllowed(List<Token> tokens, int at)
    {
        if (at <= 0 || at >= tokens.Count)
        {
            return true;
        }

        var before = tokens[at - 1];
        var after = tokens[at];

        // A combining mark, variation selector or joiner belongs to the character before it.
        if (IsExtending(after.Text) || before.Text[^1] == ZeroWidthJoiner)
        {
            return false;
        }

        // GameMaker draws "\#" as a literal '#': never break right after a backslash.
        // (After "\ " a break is fine: Render keeps that space, see there.)
        if (before.Text[^1] == '\\')
        {
            return false;
        }

        if (before.IsSpace || after.IsSpace)
        {
            return true;
        }

        return !after.NoStart && !before.NoEnd;
    }

    private const char ZeroWidthJoiner = '‍';

    private static bool IsExtending(string text) =>
        text[0] == ZeroWidthJoiner
        || CharUnicodeInfo.GetUnicodeCategory(text, 0) is UnicodeCategory.NonSpacingMark or UnicodeCategory.EnclosingMark or UnicodeCategory.SpacingCombiningMark;

    /// <summary>True when tokens[start..end) contain an ASCII space (draw_text_ext() may break a line there).</summary>
    private static bool HasAsciiSpace(List<Token> tokens, int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            if (tokens[i].IsSpace && tokens[i].Text[0] == ' ')
            {
                return true;
            }
        }

        return false;
    }

    private static string Render(List<Token> line)
    {
        var sb = new StringBuilder();
        foreach (var t in line)
        {
            if (t.Text[0] != ReserveMarker)
            {
                sb.Append(t.Text);
            }
        }

        string text = sb.ToString();
        string trimmed = text.Trim(' ', '　');

        // A line that ends with a backslash keeps one of its trailing spaces: "\" right before the '#' that follows
        // would make GameMaker draw a literal '#' instead of breaking the line.
        return trimmed.EndsWith('\\') && text.TrimStart(' ', '　').Length > trimmed.Length ? trimmed + " " : trimmed;
    }

    private readonly record struct Token(string Text, int Width, bool IsSpace, bool NoStart, bool NoEnd, bool Hang, bool GoodBreakAfter, bool InDirection = false);

    private List<Token> Tokenize(string s)
    {
        var tokens = TokenizeRaw(s);

        // Mark tokens inside a stage direction "<<...>>" so that breaks there are avoided.
        bool inside = false;
        for (int k = 0; k < tokens.Count; k++)
        {
            string text = tokens[k].Text;
            if (text.Contains("<<", StringComparison.Ordinal))
            {
                inside = true;
            }

            if (inside)
            {
                tokens[k] = tokens[k] with { InDirection = true };
            }

            if (text.Contains(">>", StringComparison.Ordinal))
            {
                inside = false;
            }
        }

        return tokens;
    }

    private List<Token> TokenizeRaw(string s)
    {
        var tokens = new List<Token>();
        int i = 0;
        while (i < s.Length)
        {
            char c = s[i];

            if (c == ReserveMarker)
            {
                tokens.Add(new Token(c.ToString(), ReserveWidth, IsSpace: false, NoStart: true, NoEnd: false, Hang: false, GoodBreakAfter: false));
                i++;
                continue;
            }

            if (c == '{')
            {
                // Only scr_translate()'s own placeholders are replaced in the game; any other "{...}" is drawn as it is.
                int close = s.IndexOf('}', i + 1);
                if (close > i && PlaceholderSample(s[i..(close + 1)]) is { } sample)
                {
                    tokens.Add(Make(s[i..(close + 1)], MeasureString(sample), isWord: true));
                    i = close + 1;
                    continue;
                }
            }

            if (c is ' ' or '　')
            {
                // ASCII and ideographic spaces are break opportunities and disappear at line ends.
                // A run of them is one token (breaking inside a run would only move spaces that are trimmed anyway).
                int j = i;
                while (j < s.Length && s[j] == c)
                {
                    j++;
                }

                tokens.Add(new Token(s[i..j], Advance(c) * (j - i), IsSpace: true, false, false, false, false));
                i = j;
                continue;
            }

            // Keep "……" and "――" together.
            if ((c is '…' or '―' or '—' or '‥') && i + 1 < s.Length && s[i + 1] == c)
            {
                int j = i;
                while (j < s.Length && s[j] == c)
                {
                    j++;
                }

                string run = s[i..j];
                tokens.Add(Make(run, MeasureString(run), isWord: false));
                i = j;
                continue;
            }

            if (IsWordChar(c))
            {
                int j = i;
                while (j < s.Length && IsWordChar(s[j]))
                {
                    j++;
                }

                string word = s[i..j];
                tokens.Add(Make(word, MeasureString(word), isWord: true));
                i = j;
                continue;
            }

            int len = i + 1 < s.Length && char.IsSurrogatePair(c, s[i + 1]) ? 2 : 1;
            string ch = s.Substring(i, len);
            tokens.Add(Make(ch, MeasureString(ch), isWord: false));
            i += len;
        }

        return tokens;
    }

    private static Token Make(string text, int width, bool isWord)
    {
        char first = text[0];
        char last = text[^1];
        bool noStart = NoStartChars.Contains(first);
        bool noEnd = NoEndChars.Contains(last);
        bool hang = !isWord && text.Length == 1 && HangChars.Contains(first);
        bool good = GoodBreakAfterChars.Contains(last);
        return new Token(text, width, IsSpace: false, noStart, noEnd, hang, good);
    }

    /// <summary>ASCII letters/digits and the punctuation that belongs to Latin words or numbers ("100$", "50%", "Mr.").</summary>
    private static bool IsWordChar(char c) =>
        c < 0x80 ? c is not (' ' or '{' or '}' or '#') && !char.IsControl(c)
                 : (c is >= 'À' and <= 'ɏ');

    /// <summary>
    /// The widest text the game may draw for one of scr_translate()'s placeholders (a key name, or a gamepad button
    /// such as "RB"), or null for anything else.
    /// </summary>
    private static string? PlaceholderSample(string placeholder) => placeholder switch
    {
        "{W}" or "{A}" or "{S}" or "{D}" or "{R}" or "{E}" or "{Q}" or "{F}" => "MM",
        "{shift}" => "shift",
        "{LMB}" => "LMB",
        "{RMB}" => "RMB",
        "{space}" => "space",
        _ => null,
    };

    private int MeasureString(string text)
    {
        int w = 0;
        var e = StringInfo.GetTextElementEnumerator(text);
        while (e.MoveNext())
        {
            // The first code point of a text element carries the advance (combining marks have none).
            // A broken surrogate counts as U+FFFD instead of throwing.
            string el = (string)e.Current;
            int codePoint = Rune.DecodeFromUtf16(el, out Rune rune, out _) == OperationStatus.Done ? rune.Value : Rune.ReplacementChar.Value;
            w += Advance(codePoint);
        }

        return w;
    }

    private int Advance(int codePoint) => _measurer.Advance(codePoint) ?? _missingAdvance;
}
