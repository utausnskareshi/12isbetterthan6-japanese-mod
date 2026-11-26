using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ibt6JpPatch.Core.Patching;

/// <summary>State file written next to the backups: what was changed and how to undo it.</summary>
public sealed record PatchManifest
{
    public const string FileName = "patch-state.json";

    [JsonPropertyName("tool")] public string Tool { get; init; } = "12ibt6-jp-patch";
    [JsonPropertyName("toolVersion")] public string ToolVersion { get; init; } = "";
    [JsonPropertyName("phase")] public string Phase { get; set; } = "applying";
    [JsonPropertyName("appliedAt")] public DateTimeOffset AppliedAt { get; init; } = DateTimeOffset.Now;
    [JsonPropertyName("variants")] public List<ManifestVariant> Variants { get; init; } = [];
    [JsonPropertyName("settings")] public SettingsChange? Settings { get; set; }

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>The tool's own state file is a few kilobytes; anything much larger is not ours (and must not exhaust memory).</summary>
    private const long MaxFileBytes = 1 << 20;

    public static PatchManifest? TryLoad(string backupDirectory)
    {
        string path = Path.Combine(backupDirectory, FileName);
        var info = new FileInfo(path);
        if (!info.Exists || info.Length > MaxFileBytes)
        {
            return null;
        }

        try
        {
            return JsonSerializer.Deserialize<PatchManifest>(File.ReadAllText(path), Options);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    public void Save(string backupDirectory)
    {
        Directory.CreateDirectory(backupDirectory);
        Util.FileUtil.WriteAllBytesAtomic(
            Path.Combine(backupDirectory, FileName),
            System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(this, Options)));
    }
}

public sealed record ManifestVariant
{
    [JsonPropertyName("name")] public string Name { get; init; } = "";
    [JsonPropertyName("files")] public List<ManifestFile> Files { get; init; } = [];
    [JsonPropertyName("appliedRows")] public int AppliedRows { get; set; }
    [JsonPropertyName("skippedRows")] public int SkippedRows { get; set; }
}

public sealed record ManifestFile
{
    [JsonPropertyName("file")] public string FileName { get; init; } = "";
    [JsonPropertyName("originalSha256")] public string OriginalSha256 { get; init; } = "";
    [JsonPropertyName("originalSize")] public long OriginalSize { get; init; }
    [JsonPropertyName("patchedSha256")] public string? PatchedSha256 { get; set; }
    [JsonPropertyName("backup")] public string Backup { get; init; } = "";
}

public sealed record SettingsChange
{
    [JsonPropertyName("path")] public string Path { get; init; } = "";
    [JsonPropertyName("previous")] public string? Previous { get; init; }
    [JsonPropertyName("new")] public string New { get; init; } = "";
}
