using Ibt6JpPatch.Core.Translation;

namespace Ibt6JpPatch.Core.Text;

public sealed record FormattedText(string Text, int LineCount, int MaxLineWidth, IReadOnlyList<string> Warnings);

/// <summary>
/// Turns a translation entry into the exact string written to localization.csv:
/// wraps it for its layout context and, for speech bubbles, pads the length so that the game
/// (which sizes bubbles from the character count) draws a bubble tall enough for the lines.
/// </summary>
public sealed class GameTextFormatter
{
    private readonly JapaneseLineBreaker _breaker;

    public GameTextFormatter(ITextMeasurer measurer) => _breaker = new JapaneseLineBreaker(measurer);

    public JapaneseLineBreaker Breaker => _breaker;

    public FormattedText Format(TranslationEntry entry)
    {
        var context = LayoutContexts.Parse(entry.Ctx);
        var warnings = new List<string>();
        string text = entry.Ja;

        int? width = context.WrapWidth();

        // The game appends a number or a key name to concat rows at runtime: keep room for it on the last line.
        // Their trailing white space (e.g. "価格：　" + price) separates that text, so it is kept exactly as written.
        string body = entry.Concat && width is not null ? text.TrimEnd() : text;
        string tail = text[body.Length..];
        string toWrap = entry.Concat && width is not null ? body + JapaneseLineBreaker.ReserveMarker : text;
        IReadOnlyList<string> lines = width is int w ? _breaker.Wrap(toWrap, w) : text.Split(JapaneseLineBreaker.GmsNewline);
        if (tail.Length > 0 && lines.Count > 0)
        {
            lines = [.. lines.Take(lines.Count - 1), lines[^1] + tail];
        }

        string gms = string.Join(JapaneseLineBreaker.GmsNewline, lines);
        int maxLine = lines.Count == 0 ? 0 : lines.Max(_breaker.MeasureLine);

        if (width is int ww && maxLine > ww + FontMetrics.GamePixelsPerEm)
        {
            warnings.Add($"行幅 {maxLine} が表示幅 {ww} を超えています（分割できない語があります）。");
        }

        if (context.MaxLines() is int maxLines && lines.Count > maxLines)
        {
            warnings.Add($"{lines.Count} 行あり、表示枠（最大 {maxLines} 行）に収まらない可能性があります。");
        }

        if (context is LayoutContext.Bubble or LayoutContext.BubbleMessage)
        {
            if (!entry.Concat)
            {
                gms = PadForBubble(gms, context, lines.Count);
            }
            else if (lines.Count > BubbleRows(context, GameLength(gms) + 4))
            {
                // Padding is impossible when text is appended at runtime, so the bubble may be too short.
                warnings.Add($"吹き出しの高さが足りません（{lines.Count} 行）。後ろに文字列が付く行なので、もっと短くしてください。");
            }
        }

        return new FormattedText(gms, lines.Count, maxLine, warnings);
    }

    /// <summary>
    /// Rows the game draws for a bubble whose text has <paramref name="length"/> characters:
    /// talk_message() uses round(len / 17 + 1), scr_bubble_message() uses round(len / 10) (max 9 = sprite frames).
    /// </summary>
    internal static int BubbleRows(LayoutContext context, int length) => Math.Min(9, context == LayoutContext.Bubble
        ? (int)Math.Round((length / 17.0) + 1, MidpointRounding.ToEven)
        : (int)Math.Round(length / 10.0, MidpointRounding.ToEven));

    /// <summary>
    /// Japanese packs more lines into fewer characters than English, so trailing spaces (invisible) are
    /// appended until the row count the game computes from the length covers the real number of lines.
    /// The length counted is the one the game sees after replacing placeholders (<see cref="GameLength"/>).
    /// A one-line message bubble is padded too: below 7 characters scr_bubble_message() gets row 0 and draws
    /// its smallest sprite frame, unlike the English text of the same rows.
    /// </summary>
    internal static string PadForBubble(string gms, LayoutContext context, int lineCount)
    {
        int rows = Math.Min(lineCount, 9);
        if (rows < 1)
        {
            return gms;
        }

        // talk_message: round(len/17 + 1) >= rows from len = 17(rows-1) - 6; scr_bubble_message: round(len/10) >= rows from len = 10 rows - 3.
        int target = context == LayoutContext.Bubble ? (17 * (rows - 1)) - 6 : (10 * rows) - 3;
        int length = GameLength(gms);
        return length >= target ? gms : gms + new string(' ', target - length);
    }

    /// <summary>
    /// The placeholders scr_translate() replaces after reading the CSV, with the length of their shortest replacement:
    /// a single key name ("E"), or a gamepad button ("RT" / "LT" for the mouse buttons, "Y" for space).
    /// </summary>
    internal static readonly IReadOnlyDictionary<string, int> PlaceholderShortestLength = new Dictionary<string, int>(StringComparer.Ordinal)
    {
        ["{W}"] = 1, ["{A}"] = 1, ["{S}"] = 1, ["{D}"] = 1, ["{R}"] = 1, ["{E}"] = 1, ["{Q}"] = 1, ["{F}"] = 1,
        ["{shift}"] = 1, ["{LMB}"] = 2, ["{RMB}"] = 2, ["{space}"] = 1,
    };

    /// <summary>
    /// The shortest string_length() the game can compute for this text: talk_message() and scr_bubble_message() size the
    /// bubble from the text after scr_translate() replaced "{E}" and the like with key names.
    /// </summary>
    internal static int GameLength(string text)
    {
        int length = GmsLength(text);
        foreach (var (placeholder, shortest) in PlaceholderShortestLength)
        {
            for (int i = text.IndexOf(placeholder, StringComparison.Ordinal); i >= 0; i = text.IndexOf(placeholder, i + placeholder.Length, StringComparison.Ordinal))
            {
                length -= placeholder.Length - shortest;
            }
        }

        return length;
    }

    /// <summary>Length as GameMaker's string_length() counts it: Unicode characters (code points), '#' included.</summary>
    internal static int GmsLength(string text)
    {
        int count = 0;
        foreach (var _ in text.EnumerateRunes())
        {
            count++;
        }

        return count;
    }
}
