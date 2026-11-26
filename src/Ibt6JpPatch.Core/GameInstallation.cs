namespace Ibt6JpPatch.Core;

/// <summary>One launchable copy of the game (High or Low resolution folder).</summary>
public sealed record GameVariant(string Name, string Directory)
{
    public string CsvPath => Path.Combine(Directory, GameInfo.LocalizationFileName);
    public string FontPath => Path.Combine(Directory, GameInfo.FontFileName);
    public string ExePath => Path.Combine(Directory, GameInfo.ExecutableName);

    /// <summary>"High" / "Low" for display.</summary>
    public string DisplayName => Name switch
    {
        "12ibt6Hi" => "High Resolution",
        "12ibt6Low" => "Low Resolution",
        _ => Name,
    };
}

public sealed record GameInstallation(string RootDirectory, IReadOnlyList<GameVariant> Variants, string FoundBy)
{
    public string BackupDirectory => Path.Combine(RootDirectory, GameInfo.BackupFolderName);

    /// <summary>
    /// Returns an installation if <paramref name="root"/> (an absolute path) contains at least one complete variant folder.
    /// A relative path is refused: it would depend on the folder the patcher happened to be started from.
    /// </summary>
    public static GameInstallation? TryCreate(string? root, string foundBy)
    {
        if (string.IsNullOrWhiteSpace(root) || !Path.IsPathFullyQualified(root))
        {
            return null;
        }

        try
        {
            root = Path.GetFullPath(root);
            if (!System.IO.Directory.Exists(root))
            {
                return null;
            }

            root = WithActualCasing(root);

            var variants = new List<GameVariant>();
            foreach (string name in GameInfo.VariantDirectories)
            {
                var v = new GameVariant(name, Path.Combine(root, name));
                if (File.Exists(v.ExePath) && File.Exists(v.CsvPath) && File.Exists(v.FontPath))
                {
                    variants.Add(v);
                }
            }

            return variants.Count == 0 ? null : new GameInstallation(root, variants, foundBy);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>Steam stores its path in lower case in the registry; show the folder names as they really are.</summary>
    private static string WithActualCasing(string path)
    {
        try
        {
            var dir = new DirectoryInfo(path);
            var parts = new Stack<string>();
            while (dir.Parent is not null)
            {
                var match = dir.Parent.EnumerateDirectories(dir.Name).FirstOrDefault();
                parts.Push(match?.Name ?? dir.Name);
                dir = dir.Parent;
            }

            string result = dir.FullName.ToUpperInvariant(); // drive root, e.g. "C:\"
            while (parts.Count > 0)
            {
                result = Path.Combine(result, parts.Pop());
            }

            return result;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return path;
        }
    }
}
