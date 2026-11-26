namespace Ibt6JpPatch.Core.Text;

/// <summary>
/// Where a translated row is drawn. GameMaker 1.4's draw_text_ext() only wraps at ASCII spaces, so Japanese
/// text gets explicit '#' line breaks computed for the wrap width of the context it is drawn in.
/// Widths are in the game's text units (24 units per full-width character).
/// </summary>
public enum LayoutContext
{
    /// <summary>Drawn with draw_text (no wrapping): names, menu items, hints.</summary>
    Label,

    /// <summary>Dialogue box (scr_dialog): width 1100, about 6 visible lines.</summary>
    Dialog,

    /// <summary>Speech/thought bubble (talk_message): width 290, rows = round(len/17 + 1).</summary>
    Bubble,

    /// <summary>Interaction bubble (scr_bubble_message): width 290, rows = round(len/10).</summary>
    BubbleMessage,

    /// <summary>Story text on the HUD (o_player story_text): width 750.</summary>
    Story,

    /// <summary>Narration screens (o_text_drawner / o_DLC_story): width 1600.</summary>
    Prolog,

    /// <summary>Cupboard/chest descriptions: width 260.</summary>
    Box260,

    /// <summary>Shop descriptions: width 430 / 460.</summary>
    Shop430,
    Shop460,

    /// <summary>Perk descriptions (o_ratking family): width 520.</summary>
    Perk520,
}

public static class LayoutContexts
{
    public static int? WrapWidth(this LayoutContext context) => context switch
    {
        LayoutContext.Dialog => 1100,
        LayoutContext.Bubble or LayoutContext.BubbleMessage => 290,
        LayoutContext.Story => 750,
        LayoutContext.Prolog => 1600,
        LayoutContext.Box260 => 260,
        LayoutContext.Shop430 => 430,
        LayoutContext.Shop460 => 460,
        LayoutContext.Perk520 => 520,
        _ => null,
    };

    /// <summary>Maximum number of lines that still look right in the context (null = no practical limit).</summary>
    public static int? MaxLines(this LayoutContext context) => context switch
    {
        LayoutContext.Dialog => 6,
        LayoutContext.Bubble or LayoutContext.BubbleMessage => 9,
        _ => null,
    };

    public static string ToKey(this LayoutContext context) => context switch
    {
        LayoutContext.Label => "label",
        LayoutContext.Dialog => "dialog",
        LayoutContext.Bubble => "bubble",
        LayoutContext.BubbleMessage => "bubblemsg",
        LayoutContext.Story => "story",
        LayoutContext.Prolog => "prolog",
        LayoutContext.Box260 => "box260",
        LayoutContext.Shop430 => "shop430",
        LayoutContext.Shop460 => "shop460",
        LayoutContext.Perk520 => "perk520",
        _ => throw new ArgumentOutOfRangeException(nameof(context)),
    };

    public static bool IsKnownKey(string? key) => key is not null && Enum.GetValues<LayoutContext>().Any(c => c.ToKey() == key);

    public static LayoutContext Parse(string key) => key switch
    {
        "label" => LayoutContext.Label,
        "dialog" => LayoutContext.Dialog,
        "bubble" => LayoutContext.Bubble,
        "bubblemsg" => LayoutContext.BubbleMessage,
        "story" => LayoutContext.Story,
        "prolog" => LayoutContext.Prolog,
        "box260" => LayoutContext.Box260,
        "shop430" => LayoutContext.Shop430,
        "shop460" => LayoutContext.Shop460,
        "perk520" => LayoutContext.Perk520,
        _ => throw new FormatException($"未知の表示コンテキスト '{key}'"),
    };
}
