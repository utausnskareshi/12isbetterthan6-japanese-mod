using System.Globalization;
using Ibt6JpPatch.Core.Csv;
using Ibt6JpPatch.Core.Settings;
using Ibt6JpPatch.Core.Text;
using Ibt6JpPatch.Core.Translation;
using Ibt6JpPatch.Core.Util;

namespace Ibt6JpPatch.Core.Patching;

public enum VariantState
{
    /// <summary>Unmodified files of the supported build.</summary>
    Original,

    /// <summary>Files exactly as this tool wrote them.</summary>
    Patched,

    /// <summary>Anything else (other build, other mod, interrupted operation...).</summary>
    Modified,
}

/// <summary>What one game file holds, compared with the original and with what this tool wrote.</summary>
public enum FileState
{
    /// <summary>The unmodified file of the supported build.</summary>
    Original,

    /// <summary>Exactly what this tool wrote (according to its state file).</summary>
    Patched,

    /// <summary>The file does not exist.</summary>
    Missing,

    /// <summary>Neither the original nor this tool's file: a game update, another mod, a file edited by hand.</summary>
    Unknown,
}

public enum OverallState
{
    NotPatched,
    Patched,
    NeedsAttention,
}

public sealed record VariantStatus(GameVariant Variant, VariantState State, FileState Csv, FileState Font);

/// <param name="LanguageCanBeRestored">The game's language is still the one this tool switched to, and the state file
/// remembers the player's own language (e.g. after Steam's file check put the original files back).</param>
/// <param name="GameLanguage">The language saved in the game's settings.ini (2 = English, the column this patch fills with
/// Japanese); null when the game has not saved one yet or the file cannot be read.</param>
public sealed record PatchStatus(
    OverallState State, IReadOnlyList<VariantStatus> Variants, PatchManifest? Manifest, bool LanguageCanBeRestored = false, int? GameLanguage = null)
{
    /// <summary>Patched, but the game shows another language than the replaced English column
    /// (the player kept or chose another language; 1–7 are the languages the game offers).</summary>
    public bool LanguageHidesPatch => State == OverallState.Patched
                                      && GameLanguage is >= 1 and <= GameInfo.SelectableLanguageCount && GameLanguage != GameInfo.EnglishLanguageNumber;

    /// <summary>True when this tool's own backups exist that can bring the game back to its original files.</summary>
    public bool CanRestore => Manifest is not null;

    /// <summary>Some game file is neither the original nor what this tool wrote (a game update or another mod).</summary>
    public bool HasUnknownFiles => Variants.Any(v => v.Csv == FileState.Unknown || v.Font == FileState.Unknown);
}

/// <param name="LanguageUnavailable">The game's settings.ini could not be read or written, so the language was not checked
/// (the player has to select English in the game).</param>
public sealed record ApplyReport(
    int AppliedRows, int SkippedRows, IReadOnlyList<int> SkippedIds, IReadOnlyList<string> Variants, bool LanguageSwitched, bool LanguageUnavailable = false);

/// <param name="Warning">Something the user should know although the operation succeeded
/// (e.g. the backup folder could not be deleted, or a file changed by a game update was left alone).</param>
public sealed record RestoreReport(IReadOnlyList<string> Variants, bool LanguageRestored, string? Warning = null);

public sealed class PatchException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Applies and removes the Japanese patch. Nothing from the game is ever redistributed: the patched
/// localization.csv is built on the user's PC from the user's own file, and originals are backed up first.
/// </summary>
public sealed class PatchService
{
    private const string PhaseApplying = "applying";
    private const string PhaseApplied = "applied";

    private readonly GameInstallation _game;
    private readonly TranslationPack _pack;
    private readonly string _fontPath;
    private readonly string _toolVersion;
    private readonly GameFingerprint _fingerprint;
    private readonly GameSettings _settings;
    private readonly Func<byte[], ITextMeasurer> _measurerFactory;

    public PatchService(
        GameInstallation game,
        TranslationPack pack,
        string japaneseFontPath,
        string toolVersion,
        GameFingerprint? fingerprint = null,
        GameSettings? settings = null,
        Func<byte[], ITextMeasurer>? measurerFactory = null)
    {
        _game = game;
        _pack = pack;
        _fontPath = japaneseFontPath;
        _toolVersion = toolVersion;
        _fingerprint = fingerprint ?? GameInfo.OriginalFingerprint;
        _settings = settings ?? GameSettings.Default();
        _measurerFactory = measurerFactory ?? (bytes => FontMetrics.Load(bytes));
    }

    public GameSettings Settings => _settings;

    /// <summary>The lock file that keeps two operations on the same game folder apart (see <see cref="AcquireLock"/>).</summary>
    public string LockFilePath => Path.Combine(_game.RootDirectory, GameInfo.BackupFolderName + ".lock");

    public PatchStatus GetStatus()
    {
        var manifest = LoadManifest();
        var list = new List<VariantStatus>();
        foreach (var v in _game.Variants)
        {
            var mv = manifest?.Variants.FirstOrDefault(x => x.Name == v.Name);
            string? csvSha = TryHash(v.CsvPath);
            string? fontSha = TryHash(v.FontPath);
            string? csvOurs = PatchedHash(mv, GameInfo.LocalizationFileName);
            string? fontOurs = PatchedHash(mv, GameInfo.FontFileName);

            VariantState state;
            if (manifest?.Phase == PhaseApplied && Eq(csvSha, csvOurs) && Eq(fontSha, fontOurs))
            {
                state = VariantState.Patched;
            }
            else if (Eq(csvSha, _fingerprint.CsvSha256) && Eq(fontSha, _fingerprint.FontSha256))
            {
                state = VariantState.Original;
            }
            else
            {
                state = VariantState.Modified;
            }

            list.Add(new VariantStatus(v, state, Classify(csvSha, _fingerprint.CsvSha256, csvOurs), Classify(fontSha, _fingerprint.FontSha256, fontOurs)));
        }

        OverallState overall = list.All(s => s.State == VariantState.Patched) ? OverallState.Patched
            : list.All(s => s.State == VariantState.Original) ? OverallState.NotPatched
            : OverallState.NeedsAttention;
        string? languageRaw = TryReadLanguageRaw();
        bool language = manifest?.Settings is { } change && IsOwnSettingsChange(change) && languageRaw == change.New;
        return new PatchStatus(overall, list, manifest, language, GameSettings.ParseLanguage(languageRaw));
    }

    /// <param name="switchLanguageToJapanese">Switch the game's language to English (= Japanese after the patch) when
    /// settings.ini selects another language. Nothing is changed when the game has not saved a language yet:
    /// it then asks for one on its first start.</param>
    public ApplyReport Apply(bool switchLanguageToJapanese, IProgress<string>? progress = null)
    {
        using var gate = AcquireLock();
        var status = GetStatus();
        if (status.State == OverallState.Patched)
        {
            throw new PatchException("すでに日本語化されています。");
        }

        if (status.State == OverallState.NeedsAttention)
        {
            throw new PatchException(
                "ゲームのファイルが想定と異なるため、日本語化できません。\n" +
                (status.CanRestore
                    ? "前回の処理が途中で止まった可能性があります。先に「元に戻す」を実行してください。"
                    : "Steam の「ゲームファイルの整合性を確認」を実行してから、もう一度お試しください。"));
        }

        progress?.Report("日本語フォントを確認しています…");
        byte[] fontBytes = File.ReadAllBytes(_fontPath);
        string fontSha = FileUtil.Sha256(fontBytes);
        var formatter = new GameTextFormatter(_measurerFactory(fontBytes));
        RemoveTempFiles();

        // 1) Build every patched CSV in memory before touching any game file.
        var plans = new List<(GameVariant Variant, byte[] Csv, int Applied, List<int> Skipped)>();
        foreach (var v in _game.Variants)
        {
            progress?.Report($"翻訳データを組み込んでいます（{v.DisplayName}）…");
            byte[] original = File.ReadAllBytes(v.CsvPath);
            if (!Eq(FileUtil.Sha256(original), _fingerprint.CsvSha256))
            {
                // Changed since the status check (e.g. Steam is updating or checking the files right now).
                throw new PatchException("確認の直後にゲームのファイルが変わりました（Steam が更新や整合性の確認をしている可能性があります）。\nしばらくしてから、もう一度お試しください。");
            }

            var csv = LocalizationCsv.Parse(original);
            int applied = 0;
            var skipped = new List<int>();
            foreach (var entry in _pack.Entries)
            {
                if (string.IsNullOrWhiteSpace(entry.Ja))
                {
                    continue;
                }

                string? cell = csv.GetCell(entry.Id, GameInfo.EnglishColumn);
                if (cell is null || !string.Equals(FileUtil.ShortTextHash(cell), entry.Src, StringComparison.OrdinalIgnoreCase))
                {
                    skipped.Add(entry.Id);
                    continue;
                }

                csv.SetCell(entry.Id, GameInfo.EnglishColumn, formatter.Format(entry).Text);
                applied++;
            }

            plans.Add((v, csv.ToBytes(), applied, skipped));
        }

        // A leftover backup (e.g. after Steam's file check put the originals back) may still record a language switch
        // that is in effect. Keep it, so that "元に戻す" still returns to the player's own language.
        SettingsChange? carriedOver = status.Manifest?.Settings is { } old && IsOwnSettingsChange(old) && TryReadLanguageRaw() == old.New
            ? old
            : null;

        // 2) Back up the originals (verified) and record what is about to be written, before writing it: whatever
        //    happens next, "元に戻す" can tell this tool's files from anything else (e.g. a later game update).
        string backupRoot = _game.BackupDirectory;
        var manifest = new PatchManifest { ToolVersion = _toolVersion, Phase = PhaseApplying, Settings = carriedOver };
        try
        {
            FileUtil.DeleteDirectory(backupRoot); // a leftover backup of the same original files
            foreach (var (v, patchedCsv, applied, skipped) in plans)
            {
                progress?.Report($"元のファイルをバックアップしています（{v.DisplayName}）…");
                var mv = new ManifestVariant { Name = v.Name, AppliedRows = applied, SkippedRows = skipped.Count };
                mv.Files.Add(BackupFile(v, v.CsvPath, _fingerprint.CsvSha256, _fingerprint.CsvSize, FileUtil.Sha256(patchedCsv)));
                mv.Files.Add(BackupFile(v, v.FontPath, _fingerprint.FontSha256, _fingerprint.FontSize, fontSha));
                manifest.Variants.Add(mv);
            }

            SaveManifest(manifest);
        }
        catch (Exception ex)
        {
            // No game file has been changed yet: only the incomplete backup has to go.
            TryDeleteDirectory(backupRoot);
            throw new PatchException(
                "元のファイルをバックアップできなかったため、日本語化を中止しました（ゲームのファイルは変更していません）。\n\n" + ex.Message, ex);
        }

        // 3) Write the patched files; roll everything back on any failure.
        bool languageSwitched = false;
        bool languageUnavailable = false;
        try
        {
            foreach (var (v, patchedCsv, _, _) in plans)
            {
                progress?.Report($"日本語化しています（{v.DisplayName}）…");
                FileUtil.WriteAllBytesAtomic(v.CsvPath, patchedCsv);
                Verify(v.CsvPath, FileUtil.Sha256(patchedCsv));
                FileUtil.CopyAtomic(_fontPath, v.FontPath);
                Verify(v.FontPath, fontSha);
            }

            if (switchLanguageToJapanese)
            {
                // The language is optional: a settings.ini that cannot be read or written must not stop the patch.
                string? previous = null;
                try
                {
                    previous = _settings.ReadLanguage() is int current && current != GameInfo.EnglishLanguageNumber ? _settings.ReadLanguageRaw() : null;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    languageUnavailable = true;
                }

                if (IsPlainNumber(previous))
                {
                    progress?.Report("ゲームの言語設定を English に切り替えています…");
                    string value = GameSettings.FormatValue(GameInfo.EnglishLanguageNumber);

                    // Record the change before making it, so that "元に戻す" can undo it even if this process dies right after.
                    manifest.Settings = new SettingsChange { Path = _settings.FilePath, Previous = previous, New = value };
                    SaveManifest(manifest);
                    try
                    {
                        languageSwitched = _settings.WriteLanguageRaw(value);
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                    {
                        languageUnavailable = true; // the record stays: "元に戻す" puts the value back only if it was changed
                    }
                }
            }

            progress?.Report("記録を保存しています…");
            manifest.Phase = PhaseApplied;
            SaveManifest(manifest);

            var all = plans.SelectMany(p => p.Skipped).Distinct().Order().ToList();
            return new ApplyReport(
                plans.Max(p => p.Applied), all.Count, all, plans.Select(p => p.Variant.DisplayName).ToList(), languageSwitched, languageUnavailable);
        }
        catch (Exception ex)
        {
            ReportSafely(progress, "エラーが発生したため、元に戻しています…");
            var untouched = new List<string>();
            try
            {
                RestoreFiles(manifest, untouched);
            }
            catch (Exception rollbackEx)
            {
                // The backup and its record stay, so "元に戻す" can finish the job later.
                throw new PatchException(
                    "日本語化に失敗し、自動での巻き戻しにも失敗しました。\n" +
                    "このツールの「元に戻す」をもう一度押すか、Steam の「ゲームファイルの整合性を確認」で元に戻してください。\n\n" +
                    rollbackEx.Message, ex);
            }

            if (languageSwitched && manifest.Settings is { } change)
            {
                try
                {
                    RevertLanguage(change);
                }
                catch (Exception languageEx) when (languageEx is IOException or UnauthorizedAccessException)
                {
                    // Keep the backup and its record: the tool offers to put the language back on its next start.
                    throw new PatchException(
                        "日本語化に失敗したため、ゲームのファイルは元に戻しましたが、ゲームの言語設定は元に戻せませんでした。\n" +
                        "このツールをもう一度起動して言語設定を元に戻すか、ゲームの設定画面で言語を選び直してください。\n\n" + ex.Message, ex);
                }
            }

            string notes = untouched.Count > 0
                ? "\n（次のファイルは途中で別の内容に変わっていたため、元に戻していません: " + string.Join("、", untouched) + "）"
                : string.Empty;
            if (!TryRemoveBackup(out _))
            {
                notes += "\n（不要になったバックアップフォルダは削除できませんでした。手動で削除してかまいません。）";
            }

            throw new PatchException("日本語化に失敗したため、元の状態に戻しました。" + notes + "\n\n" + ex.Message, ex);
        }
    }

    public RestoreReport Restore(IProgress<string>? progress = null)
    {
        using var gate = AcquireLock();
        var manifest = LoadManifest()
                       ?? throw new PatchException(
                           "バックアップが見つからないか、バックアップの記録が壊れています。\n" +
                           "Steam の「ゲームファイルの整合性を確認」で元のファイルに戻せます。");

        progress?.Report("バックアップを確認しています…");
        var untouched = new List<string>();
        try
        {
            RestoreFiles(manifest, untouched, progress);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The record stays, so pressing "元に戻す" again continues where this stopped.
            throw new PatchException(
                (IsInUse(ex)
                    ? "ほかのプログラム（ゲームなど）がファイルを使用中のため、元に戻せませんでした。\nゲームなどを終了してから、もう一度「元に戻す」を押してください。"
                    : "元に戻している途中でエラーが発生しました。もう一度「元に戻す」を押してください。") + "\n\n" + ex.Message, ex);
        }

        RemoveTempFiles();
        var warnings = new List<string>();
        if (untouched.Count > 0)
        {
            warnings.Add(
                "次のファイルは、日本語化の後に別の内容に変わっていたため（ゲームの更新や他の MOD など）、元に戻していません。\n" +
                string.Join("\n", untouched) + "\n" +
                "必要なら、Steam の「ゲームファイルの整合性を確認」を実行してください。");
        }

        bool languageRestored = false;
        bool keepRecord = false;
        if (manifest.Settings is { } change)
        {
            try
            {
                languageRestored = RevertLanguage(change);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                keepRecord = true; // so that the next start offers to put the language back
                warnings.Add($"ゲームの言語設定を元に戻せませんでした（{ex.Message}）。\nもう一度このツールを起動すると、言語設定を元に戻せます。");
            }
        }

        // The game is back to its original state. A leftover backup folder is harmless (the next 日本語化 replaces it),
        // so failing to delete it (e.g. it is open in Explorer) is only a warning.
        if (!keepRecord && !TryRemoveBackup(out string? error))
        {
            warnings.Add($"不要になったバックアップフォルダを削除できませんでした。手動で削除してかまいません。\n{_game.BackupDirectory}\n（{error}）");
        }

        return new RestoreReport(
            manifest.Variants.Select(m => m.Name).ToList(), languageRestored, warnings.Count == 0 ? null : string.Join("\n\n", warnings));
    }

    /// <summary>
    /// The state file of an earlier run, or null when there is none or it does not describe this tool's own backup
    /// (unreadable, damaged, or naming other folders or files). Paths from the file are only used after this check,
    /// so a damaged or planted state file can never make the tool write outside the game's own folders.
    /// </summary>
    private PatchManifest? LoadManifest()
    {
        var manifest = PatchManifest.TryLoad(_game.BackupDirectory);
        return manifest is not null && IsOwnManifest(manifest) ? manifest : null;
    }

    private bool IsOwnManifest(PatchManifest m)
    {
        if (m.Phase is not (PhaseApplying or PhaseApplied) || m.Variants is null || m.Variants.Count == 0)
        {
            return false;
        }

        var variantNames = new HashSet<string>(StringComparer.Ordinal);
        foreach (var mv in m.Variants)
        {
            if (mv?.Name is null || mv.Files is null || mv.Files.Count != 2
                || !GameInfo.VariantDirectories.Contains(mv.Name) || !variantNames.Add(mv.Name))
            {
                return false;
            }

            var fileNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (var f in mv.Files)
            {
                string? expectedSha = f?.FileName switch
                {
                    GameInfo.LocalizationFileName => _fingerprint.CsvSha256,
                    GameInfo.FontFileName => _fingerprint.FontSha256,
                    _ => null,
                };

                if (f is null || expectedSha is null || !fileNames.Add(f.FileName)
                    || !Eq(f.OriginalSha256, expectedSha) || !SameRelativePath(f.Backup, Path.Combine(mv.Name, f.FileName)))
                {
                    return false;
                }
            }
        }

        return true;
    }

    /// <summary>True when the recorded language change is one this tool made in this user's settings.ini.</summary>
    private bool IsOwnSettingsChange(SettingsChange change)
    {
        if (!IsPlainNumber(change.Previous) || change.New != GameSettings.FormatValue(GameInfo.EnglishLanguageNumber))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(change.Path), Path.GetFullPath(_settings.FilePath), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>A language value as the game writes it ("6.000000"): digits and at most one dot, nothing else.</summary>
    private static bool IsPlainNumber(string? value) =>
        value is { Length: > 0 and <= 32 } && value.All(c => char.IsAsciiDigit(c) || c == '.')
        && value.Count(c => c == '.') <= 1 && value[0] != '.' && value[^1] != '.';

    /// <summary>Puts the language back, if it still holds the value this tool wrote (the player may have changed it since).</summary>
    private bool RevertLanguage(SettingsChange change)
    {
        if (!IsOwnSettingsChange(change) || !_settings.Exists || _settings.ReadLanguageRaw() != change.New)
        {
            return false;
        }

        return _settings.WriteLanguageRaw(change.Previous!);
    }

    private string? TryReadLanguageRaw()
    {
        try
        {
            return _settings.ReadLanguageRaw();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts back the original of every file that still holds what this tool wrote, or that is missing.
    /// A file with other contents (a game update, another mod) is left alone and listed in <paramref name="untouched"/>.
    /// Every backup that is needed is verified before the first file is written.
    /// </summary>
    private void RestoreFiles(PatchManifest manifest, List<string> untouched, IProgress<string>? progress = null)
    {
        var work = new List<(string Backup, string Target, string OriginalSha)>();
        foreach (var mv in manifest.Variants)
        {
            string directory = VariantDirectory(mv.Name, out bool detected);
            if (!Directory.Exists(directory))
            {
                continue; // the whole folder was deleted after patching: there is nothing to put back
            }

            if (!detected && IsLink(directory))
            {
                untouched.Add(directory); // a junction planted in place of the folder: never write through it
                continue;
            }

            foreach (var f in mv.Files)
            {
                string target = Path.Combine(directory, f.FileName);
                string? current = TryHash(target);
                if (Eq(current, f.OriginalSha256))
                {
                    continue; // already the original
                }

                if (current is not null && !Eq(current, f.PatchedSha256))
                {
                    untouched.Add(target); // not what this tool wrote: keep it
                    continue;
                }

                string backup = Path.Combine(_game.BackupDirectory, f.Backup);
                if (!File.Exists(backup) || !Eq(FileUtil.Sha256OfFile(backup), f.OriginalSha256))
                {
                    throw new PatchException(
                        $"バックアップ（{f.Backup}）が見つからないか壊れています。\n" +
                        "Steam の「ゲームファイルの整合性を確認」で元のファイルに戻してください。");
                }

                work.Add((backup, target, f.OriginalSha256));
            }
        }

        ReportSafely(progress, "元のファイルに戻しています…");
        foreach (var (backup, target, sha) in work)
        {
            FileUtil.CopyAtomic(backup, target);
            Verify(target, sha);
        }
    }

    /// <summary>The folder of a variant: the detected one, or the default place of one that is not detected (any more).</summary>
    private string VariantDirectory(string name, out bool detected)
    {
        var v = _game.Variants.FirstOrDefault(x => x.Name == name);
        detected = v is not null;
        return v?.Directory ?? Path.Combine(_game.RootDirectory, name);
    }

    /// <summary>Deletes temp files that a process killed in the middle of a write left next to the files this tool replaces.</summary>
    private void RemoveTempFiles()
    {
        foreach (string name in GameInfo.VariantDirectories)
        {
            string directory = VariantDirectory(name, out bool detected);
            if (!Directory.Exists(directory) || (!detected && IsLink(directory)))
            {
                continue;
            }

            FileUtil.TryDelete(FileUtil.TempPathFor(Path.Combine(directory, GameInfo.LocalizationFileName)));
            FileUtil.TryDelete(FileUtil.TempPathFor(Path.Combine(directory, GameInfo.FontFileName)));
        }

        FileUtil.TryDelete(FileUtil.TempPathFor(_settings.FilePath));
    }

    private ManifestFile BackupFile(GameVariant v, string source, string expectedSha, long expectedSize, string patchedSha)
    {
        string fileName = Path.GetFileName(source);
        string relative = Path.Combine(v.Name, fileName);
        string destination = Path.Combine(_game.BackupDirectory, relative);
        PrepareDirectory(Path.GetDirectoryName(destination)!);
        FileUtil.CopyAtomic(source, destination);
        Verify(destination, expectedSha);
        return new ManifestFile
        {
            FileName = fileName, OriginalSha256 = expectedSha, OriginalSize = expectedSize, PatchedSha256 = patchedSha, Backup = relative,
        };
    }

    private void SaveManifest(PatchManifest manifest)
    {
        PrepareDirectory(_game.BackupDirectory);
        manifest.Save(_game.BackupDirectory);
    }

    /// <summary>Creates a folder below the game folder to write into, refusing links along the way (checked before and after).</summary>
    private void PrepareDirectory(string directory)
    {
        EnsureNoLinkBelowRoot(directory);
        Directory.CreateDirectory(directory);
        EnsureNoLinkBelowRoot(directory);
    }

    /// <summary>
    /// Refuses to write into a folder below the game folder that is a junction or symbolic link. The game folder is
    /// writable by every user, so such a link could redirect a run with administrator rights to any other folder.
    /// </summary>
    private void EnsureNoLinkBelowRoot(string directory)
    {
        string root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(_game.RootDirectory));
        for (var d = new DirectoryInfo(directory); d is not null; d = d.Parent)
        {
            if (string.Equals(Path.TrimEndingDirectorySeparator(d.FullName), root, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            if (d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint))
            {
                throw new IOException($"フォルダがリンク（ジャンクションなど）に置き換えられているため、書き込みを中止しました: {d.FullName}");
            }
        }
    }

    private static bool IsLink(string directory)
    {
        var d = new DirectoryInfo(directory);
        return d.Exists && d.Attributes.HasFlag(FileAttributes.ReparsePoint);
    }

    /// <summary>
    /// One Apply or Restore per game folder at a time: a second window of the tool (or a copy started as administrator)
    /// would otherwise delete the backup the first one is building. The lock file disappears with the handle,
    /// even when the process is killed.
    /// </summary>
    private FileStream AcquireLock()
    {
        try
        {
            return new FileStream(LockFilePath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
        }
        catch (IOException ex) when (ex is not (FileNotFoundException or DirectoryNotFoundException or PathTooLongException))
        {
            throw new PatchException("このツールの別のウィンドウが処理中です。そちらが終わってから、もう一度お試しください。", ex);
        }
    }

    /// <summary>Deletes the state file first (a half-deleted folder must not look like a backup), then the folder.</summary>
    private bool TryRemoveBackup(out string? error)
    {
        try
        {
            if (!IsLink(_game.BackupDirectory))
            {
                string manifestPath = Path.Combine(_game.BackupDirectory, PatchManifest.FileName);
                FileUtil.ClearReadOnly(manifestPath);
                File.Delete(manifestPath);
            }

            FileUtil.DeleteDirectory(_game.BackupDirectory);
            error = null;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            error = ex.Message;
            return false;
        }
    }

    private static void TryDeleteDirectory(string path)
    {
        try
        {
            FileUtil.DeleteDirectory(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    /// <summary>Progress must never stop a rollback.</summary>
    private static void ReportSafely(IProgress<string>? progress, string message)
    {
        try
        {
            progress?.Report(message);
        }
        catch (Exception)
        {
        }
    }

    private static bool IsInUse(Exception ex) => PatchErrors.Classify(ex) == FailureKind.FileInUse;

    private static string? TryHash(string path)
    {
        try
        {
            return File.Exists(path) ? FileUtil.Sha256OfFile(path) : null;
        }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException)
        {
            return null; // deleted in the meantime
        }
    }

    private static FileState Classify(string? sha, string originalSha, string? patchedSha) =>
        sha is null ? FileState.Missing
        : patchedSha is not null && Eq(sha, patchedSha) ? FileState.Patched
        : Eq(sha, originalSha) ? FileState.Original
        : FileState.Unknown;

    private static string? PatchedHash(ManifestVariant? mv, string fileName) =>
        mv?.Files.FirstOrDefault(f => f.FileName == fileName)?.PatchedSha256;

    private static void Verify(string path, string expectedSha)
    {
        if (!Eq(FileUtil.Sha256OfFile(path), expectedSha))
        {
            throw new IOException($"書き込んだファイルの内容が一致しません: {path}");
        }
    }

    private static bool SameRelativePath(string? actual, string expected) =>
        actual is not null && string.Equals(actual.Replace('\\', '/'), expected.Replace('\\', '/'), StringComparison.OrdinalIgnoreCase);

    private static bool Eq(string? a, string? b) => a is not null && b is not null && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}

/// <summary>What kind of failure an exception from <see cref="PatchService"/> is (the app chooses its advice from it).</summary>
public enum FailureKind
{
    Other,

    /// <summary>Another program holds a file open: closing it helps, administrator rights do not.</summary>
    FileInUse,

    /// <summary>Windows refused access: running as administrator may help.</summary>
    AccessDenied,
}

public static class PatchErrors
{
    private const int ErrorSharingViolation = 32;
    private const int ErrorLockViolation = 33;

    public static FailureKind Classify(Exception ex)
    {
        bool denied = false;
        for (Exception? e = ex; e is not null; e = e.InnerException)
        {
            if (e is FileInUseException || (e is IOException && (e.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation))
            {
                return FailureKind.FileInUse;
            }

            denied |= e is UnauthorizedAccessException;
        }

        return denied ? FailureKind.AccessDenied : FailureKind.Other;
    }
}
