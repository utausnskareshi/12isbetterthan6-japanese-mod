using System.Text.Json;
using System.Text.Json.Serialization;
using Ibt6JpPatch.Core.Text;

namespace Ibt6JpPatch.Core.Translation;

/// <summary>
/// One translated row. <see cref="Src"/> is a short hash of the English cell the translation was made for;
/// the original text itself is never stored or distributed.
/// </summary>
public sealed record TranslationEntry
{
    /// <summary>scr_translate() id = 1-based line number in localization.csv.</summary>
    [JsonPropertyName("id")] [JsonRequired] public int Id { get; init; }

    /// <summary>Layout context key (see <see cref="Text.LayoutContext"/>).</summary>
    [JsonPropertyName("ctx")] [JsonRequired] public string Ctx { get; init; } = "label";

    /// <summary>First 16 hex chars of SHA-256 of the English cell (UTF-8).</summary>
    [JsonPropertyName("src")] [JsonRequired] public string Src { get; init; } = string.Empty;

    /// <summary>Japanese text. '#' = manual line break (GameMaker newline). Empty = not translated yet.</summary>
    [JsonPropertyName("ja")] [JsonRequired] public string Ja { get; init; } = string.Empty;

    /// <summary>True when the game appends other text to this row at runtime (no bubble padding then).</summary>
    [JsonPropertyName("concat")]
    [JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)]
    public bool Concat { get; init; }
}

public sealed record TranslationPack
{
    [JsonPropertyName("format")] public int Format { get; init; } = 1;
    [JsonPropertyName("language")] public string Language { get; init; } = "ja";
    [JsonPropertyName("title")] public string Title { get; init; } = GameInfo.Title;
    [JsonPropertyName("steamAppId")] public int SteamAppId { get; init; } = GameInfo.SteamAppId;
    [JsonPropertyName("baseCsvSha256")] public string BaseCsvSha256 { get; init; } = GameInfo.OriginalFingerprint.CsvSha256;
    [JsonPropertyName("notes")] public string? Notes { get; init; }
    [JsonPropertyName("entries")] public List<TranslationEntry> Entries { get; init; } = [];

    [JsonIgnore] public int TranslatedCount => Entries.Count(e => !string.IsNullOrWhiteSpace(e.Ja));

    public const string EmbeddedResourceName = "Ibt6JpPatch.translation.ja.json";

    private static readonly JsonSerializerOptions ReadOptions = new()
    {
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        RespectNullableAnnotations = true, // "ja": null and the like are errors, not silently empty
    };

    /// <summary>Loads and validates translation data (a damaged file fails here, not halfway through patching).</summary>
    public static TranslationPack Load(Stream stream)
    {
        var pack = JsonSerializer.Deserialize<TranslationPack>(stream, ReadOptions) ?? throw new InvalidDataException("翻訳データが空です。");
        pack.Validate();
        return pack;
    }

    private void Validate()
    {
        if (Entries is null)
        {
            throw new InvalidDataException("翻訳データに entries がありません。");
        }

        for (int i = 0; i < Entries.Count; i++)
        {
            var e = Entries[i] ?? throw new InvalidDataException($"翻訳データの {i + 1} 番目の項目が null です。");
            string where = $"翻訳データの {i + 1} 番目の項目（id {e.Id}）";
            if (e.Id < 1)
            {
                throw new InvalidDataException($"{where}: id は 1 以上にしてください。");
            }

            if (!LayoutContexts.IsKnownKey(e.Ctx))
            {
                throw new InvalidDataException($"{where}: 未知の表示コンテキスト '{e.Ctx}' です。");
            }

            if (e.Src.Length != 16 || !e.Src.All(char.IsAsciiHexDigit))
            {
                throw new InvalidDataException($"{where}: src は 16 桁の 16 進数にしてください。");
            }
        }
    }

    public static TranslationPack LoadFile(string path)
    {
        using var fs = File.OpenRead(path);
        return Load(fs);
    }

    public static TranslationPack LoadEmbedded()
    {
        using var stream = typeof(TranslationPack).Assembly.GetManifestResourceStream(EmbeddedResourceName)
                           ?? throw new InvalidOperationException("埋め込み翻訳データが見つかりません。");
        return Load(stream);
    }

    /// <summary>Serializes with one entry per line so that git diffs stay readable.</summary>
    public string ToJson()
    {
        var entryOptions = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        var sb = new System.Text.StringBuilder();
        sb.Append("{\n");
        sb.Append($"  \"format\": {Format},\n");
        sb.Append($"  \"language\": {JsonSerializer.Serialize(Language, entryOptions)},\n");
        sb.Append($"  \"title\": {JsonSerializer.Serialize(Title, entryOptions)},\n");
        sb.Append($"  \"steamAppId\": {SteamAppId},\n");
        sb.Append($"  \"baseCsvSha256\": {JsonSerializer.Serialize(BaseCsvSha256, entryOptions)},\n");
        if (Notes is not null)
        {
            sb.Append($"  \"notes\": {JsonSerializer.Serialize(Notes, entryOptions)},\n");
        }

        sb.Append("  \"entries\": [\n");
        for (int i = 0; i < Entries.Count; i++)
        {
            sb.Append("    ").Append(JsonSerializer.Serialize(Entries[i], entryOptions));
            sb.Append(i < Entries.Count - 1 ? ",\n" : "\n");
        }

        sb.Append("  ]\n}\n");
        return sb.ToString();
    }
}
