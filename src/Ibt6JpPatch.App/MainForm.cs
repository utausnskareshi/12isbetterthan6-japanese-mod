using System.ComponentModel;
using System.Diagnostics;
using Ibt6JpPatch.Core;
using Ibt6JpPatch.Core.Patching;
using Ibt6JpPatch.Core.Settings;
using Ibt6JpPatch.Core.Text;
using Ibt6JpPatch.Core.Translation;

namespace Ibt6JpPatch.App;

internal sealed class MainForm : Form
{
    /// <summary>Win32 error of a UAC prompt the user declined.</summary>
    private const int ErrorCancelled = 1223;

    private readonly GameInstallation _game;
    private readonly TranslationPack _pack;
    private readonly PatchService _service;
    private readonly bool _elevated;

    // UseMnemonic = false: a '&' in a path or a message must be shown, not turned into an underline.
    private readonly Label _statusValue = new() { AutoSize = true, UseMnemonic = false };
    private readonly Label _progress = new() { AutoSize = true, ForeColor = SystemColors.GrayText, UseMnemonic = false };
    private readonly Button _mainButton = new() { AutoSize = false, Height = 52, Dock = DockStyle.Fill, Enabled = false };
    private readonly LinkLabel _steamVerifyLink = new() { AutoSize = true, Text = "Steam で「ゲームファイルの整合性を確認」を開く", Visible = false };
    private readonly LinkLabel _languageLink = new() { AutoSize = true, Text = "ゲームの言語設定を元に戻す", Visible = false };

    private PatchStatus? _status;
    private bool _busy;
    private bool _operating;

    public MainForm(GameInstallation game, TranslationPack pack, GameSettings settings, bool elevated)
    {
        _game = game;
        _pack = pack;
        _elevated = elevated;
        _service = new PatchService(game, pack, AppInfo.FontPath, AppInfo.Version, settings: settings);

        Text = $"{AppInfo.Title}  v{AppInfo.Version}";
        FormBorderStyle = FormBorderStyle.FixedSingle;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(16);
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath ?? Application.ExecutablePath);

        BuildLayout();
        _mainButton.Click += async (_, _) => await OnMainButtonAsync();
        _steamVerifyLink.LinkClicked += (_, _) => OpenShell($"steam://validate/{GameInfo.SteamAppId}");
        _languageLink.LinkClicked += async (_, _) => await OnLanguageLinkAsync();
        FormClosing += OnFormClosing;
        Shown += async (_, _) =>
        {
            await RefreshStatusAsync();
            if (_elevated)
            {
                _progress.Text = "管理者として起動し直しました。もう一度ボタンを押してください。";
            }
        };
    }

    private void BuildLayout()
    {
        var root = new TableLayoutPanel { ColumnCount = 1, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Dock = DockStyle.Fill };

        var title = new Label { Text = AppInfo.Title, AutoSize = true, Font = new Font(Font.FontFamily, 15f, FontStyle.Bold), Margin = new Padding(0, 0, 0, 4) };
        var note = new Label
        {
            Text = "有志による非公式の日本語化です。ゲーム本体（exe・data.win）は変更しません。\n" +
                   "変更するのはテキストファイル（localization.csv）とフォントファイルだけで、いつでも元に戻せます。",
            AutoSize = true,
            ForeColor = SystemColors.GrayText,
            Margin = new Padding(0, 0, 0, 12),
        };

        var info = new TableLayoutPanel { ColumnCount = 2, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, Margin = new Padding(0, 0, 0, 12) };
        info.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        info.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        AddRow(info, "インストール先", new Label { Text = _game.RootDirectory, AutoSize = true, MaximumSize = new Size(560, 0), UseMnemonic = false });
        AddRow(info, "対象", new Label { Text = string.Join(" / ", _game.Variants.Select(v => v.DisplayName)), AutoSize = true });
        AddRow(info, "翻訳データ", new Label { Text = $"{_pack.TranslatedCount:N0} / {_pack.Entries.Count:N0} 行", AutoSize = true });
        AddRow(info, "状態", _statusValue);
        _statusValue.Text = "確認しています…";
        _statusValue.MaximumSize = new Size(560, 0);
        _progress.MaximumSize = new Size(560, 0);

        var buttonHost = new Panel { Height = 56, Dock = DockStyle.Top, Width = 600, Margin = new Padding(0, 0, 0, 6) };
        _mainButton.Text = "確認中…";
        _mainButton.Font = new Font(Font.FontFamily, 13f, FontStyle.Bold);
        buttonHost.Controls.Add(_mainButton);

        var links = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, FlowDirection = FlowDirection.LeftToRight, Margin = new Padding(0, 10, 0, 0) };
        links.Controls.Add(MakeLink("使い方・注意事項（README）", () => OpenShell(Path.Combine(AppInfo.BaseDirectory, AppInfo.ReadmeFileName))));
        links.Controls.Add(MakeLink("ゲームのフォルダを開く", () => OpenShell(_game.RootDirectory)));
        links.Controls.Add(MakeLink("ログを開く", () => OpenShell(AppInfo.LogPath)));

        root.Controls.Add(title);
        root.Controls.Add(note);
        root.Controls.Add(info);
        root.Controls.Add(buttonHost);
        root.Controls.Add(_progress);
        root.Controls.Add(_steamVerifyLink);
        root.Controls.Add(_languageLink);
        root.Controls.Add(links);
        Controls.Add(root);
    }

    private static void AddRow(TableLayoutPanel table, string caption, Control value)
    {
        int row = table.RowCount++;
        table.Controls.Add(new Label { Text = caption, AutoSize = true, ForeColor = SystemColors.GrayText, Margin = new Padding(0, 3, 16, 3) }, 0, row);
        value.Margin = new Padding(0, 3, 0, 3);
        table.Controls.Add(value, 1, row);
    }

    private static LinkLabel MakeLink(string text, Action onClick)
    {
        var link = new LinkLabel { Text = text, AutoSize = true, Margin = new Padding(0, 0, 18, 0) };
        link.LinkClicked += (_, _) => onClick();
        return link;
    }

    private async Task RefreshStatusAsync()
    {
        SetBusy(true, "ゲームのファイルを確認しています…");
        string? error = null;
        try
        {
            _status = await Task.Run(_service.GetStatus);
        }
        catch (Exception ex)
        {
            Log.Write("状態確認エラー: " + ex);
            error = ex.Message;
            _status = null;
        }
        finally
        {
            SetBusy(false, string.Empty);
        }

        UpdateView(error);
    }

    private void UpdateView(string? error = null)
    {
        _steamVerifyLink.Visible = false;
        _languageLink.Visible = false;
        if (_status is null)
        {
            SetStatus("ゲームのファイルを確認できませんでした" + (error is null ? "。" : "：\n" + error) + "\n" +
                      "ゲームなどがファイルを使っていないか確かめてから、「もう一度確認する」を押してください。", Color.Firebrick);
            _mainButton.Text = "もう一度確認する";
            _mainButton.Enabled = true;
            return;
        }

        switch (_status.State)
        {
            case OverallState.NotPatched:
                string notPatched = "日本語化されていません（オリジナルの状態）";
                if (_status.LanguageCanBeRestored)
                {
                    // e.g. Steam's file check put the original files back, but the language this tool switched is still set.
                    notPatched += "\nゲームの言語設定は、このツールが「English」に切り替えたままです。";
                    _languageLink.Visible = true;
                }

                SetStatus(notPatched, SystemColors.ControlText);
                _mainButton.Text = "日本語化する";
                _mainButton.Enabled = true;
                break;

            case OverallState.Patched:
                string patched = "日本語化済み";
                if (_status.Manifest is { } m && !string.Equals(m.ToolVersion, AppInfo.Version, StringComparison.Ordinal))
                {
                    patched += AppInfo.CompareVersions(m.ToolVersion, AppInfo.Version) > 0
                        ? $"（このツールより新しい v{m.ToolVersion} で適用）"
                        : $"（v{m.ToolVersion} で適用）\n最新の翻訳にするには、いったん「元に戻す」を押してから、もう一度「日本語化する」を押してください。";
                }

                if (_status.LanguageHidesPatch)
                {
                    // The player answered "no" to the switch, or chose another language in the game afterwards.
                    patched += "\nゲームの言語設定が「English」以外のため、ゲームは日本語で表示されません。\nゲームの設定画面で、言語を「English」にしてください。";
                }

                SetStatus(patched, Color.SeaGreen);
                _mainButton.Text = "元に戻す";
                _mainButton.Enabled = true;
                break;

            default:
                if (_status.CanRestore)
                {
                    SetStatus(_status.HasUnknownFiles
                        ? "ゲームのファイルの一部が、このツールの知らない内容に変わっています（ゲームの更新や他の MOD の可能性があります）。\n" +
                          "「元に戻す」を押すと、このツールが書き換えたファイルだけを元に戻します。"
                        : "一部のファイルが、日本語化の途中の状態です（前回の処理が途中で止まったか、ファイルが消された可能性があります）。\n" +
                          "「元に戻す」でパッチを当てる前の状態に戻せます。", Color.Firebrick);
                    _mainButton.Text = "元に戻す";
                    _mainButton.Enabled = true;
                }
                else
                {
                    SetStatus("ゲームのファイルが、このツールの対応している内容と異なります（ゲームの更新や他の MOD の可能性があります）。\n" +
                              "Steam の「ゲームファイルの整合性を確認」を実行してから、このツールを起動し直してください。\n" +
                              "整合性を確認しても変わらない場合は、このツールが対応していない版のゲームです。", Color.Firebrick);
                    _mainButton.Text = "日本語化する";
                    _mainButton.Enabled = false;
                    _steamVerifyLink.Visible = true;
                }

                break;
        }
    }

    /// <summary>
    /// The status text, with its lines broken at natural places before the label would break them inside a word.
    /// <see cref="MessageWrapper"/> measures in Yu Gothic UI 9pt pixels at 96 DPI; the label has its own font and size.
    /// </summary>
    private void SetStatus(string text, Color color)
    {
        float fontPixels = _statusValue.Font.SizeInPoints * _statusValue.DeviceDpi / 72f;
        int width = (int)(_statusValue.MaximumSize.Width * 12f / fontPixels) - 20;
        _statusValue.Text = MessageWrapper.Wrap(AppInfo.Mask(text), Math.Max(width, 100));
        _statusValue.ForeColor = color;
    }

    private async Task OnMainButtonAsync()
    {
        if (_busy)
        {
            return;
        }

        if (_status is null)
        {
            await RefreshStatusAsync(); // 「もう一度確認する」
            return;
        }

        if (GameIsRunning())
        {
            return;
        }

        bool restore = _status.State == OverallState.Patched || (_status.State == OverallState.NeedsAttention && _status.CanRestore);
        try
        {
            if (restore)
            {
                await RestoreAsync(languageOnly: false);
            }
            else
            {
                await ApplyAsync();
            }
        }
        catch (Exception ex)
        {
            if (ShowFailure(ex))
            {
                return; // restarting as administrator: this window closes
            }
        }

        await RefreshStatusAsync();
    }

    private async Task OnLanguageLinkAsync()
    {
        if (_busy || _status is null || GameIsRunning())
        {
            return;
        }

        try
        {
            await RestoreAsync(languageOnly: true);
        }
        catch (Exception ex)
        {
            if (ShowFailure(ex))
            {
                return;
            }
        }

        await RefreshStatusAsync();
    }

    private bool GameIsRunning()
    {
        if (!ProcessGuard.IsGameRunning())
        {
            return false;
        }

        Dialogs.Show(this, "ゲームが起動しています。\nゲームを終了してから、もう一度ボタンを押してください。", MessageBoxButtons.OK, MessageBoxIcon.Warning);
        return true;
    }

    /// <summary>
    /// Tells the user what went wrong and what helps. Restarting as administrator is offered only when Windows refused
    /// access and this copy is not already running as administrator (a file held open by another program is not a
    /// permission problem). Returns true when the tool restarts as administrator and this window closes.
    /// </summary>
    private bool ShowFailure(Exception ex)
    {
        Log.Write((ex is PatchException ? "処理エラー: " : "予期しないエラー: ") + ex);
        string message = ex is PatchException ? ex.Message : "予期しないエラーが発生しました。\n\n" + ex.Message;
        switch (PatchErrors.Classify(ex))
        {
            case FailureKind.FileInUse:
                message += "\n\nゲームや、ファイルを開いているほかのプログラム（表計算ソフト、エクスプローラー、ウイルス対策ソフトなど）を終了してから、もう一度お試しください。";
                break;

            case FailureKind.AccessDenied when !AppInfo.IsElevated:
                var answer = Dialogs.Show(this,
                    message + "\n\nゲームのフォルダに書き込む権限が無いようです。管理者として起動し直しますか？",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Warning);
                if (answer == DialogResult.Yes && RestartElevated())
                {
                    Close();
                    return true;
                }

                return false;
        }

        if (ex is not PatchException)
        {
            message += $"\n\n詳細はログを確認してください:\n{AppInfo.LogPath}";
        }

        Dialogs.Show(this, message, MessageBoxButtons.OK, MessageBoxIcon.Error);
        return false;
    }

    private async Task ApplyAsync()
    {
        bool switchLanguage = false;
        int? languageBefore = null; // null: no language saved yet, the game asks on its first start
        bool languageUnknown = false;
        try
        {
            languageBefore = _service.Settings.ReadLanguage();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The language is optional: patch anyway and ask the player to select English in the game.
            Log.Write("言語設定の読み込みエラー: " + ex.Message);
            languageUnknown = true;
        }

        if (languageBefore is int lang && lang != GameInfo.EnglishLanguageNumber)
        {
            var answer = Dialogs.Show(this,
                "ゲーム内の言語設定が「English」以外になっています。\n\n" +
                "このパッチは「English」の枠を日本語に置き換えます。\n言語設定を「English」（＝日本語）に切り替えますか？\n\n" +
                "※「いいえ」の場合は、ゲームの設定画面で言語を「English」にしてください。",
                MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
            if (answer == DialogResult.Cancel)
            {
                return;
            }

            switchLanguage = answer == DialogResult.Yes;
        }

        if (GameIsRunning())
        {
            return; // the game may have been started while the question was open
        }

        var progress = new Progress<string>(m => _progress.Text = m);
        SetBusy(true, "日本語化しています…", operating: true);
        ApplyReport report;
        try
        {
            report = await Task.Run(() => _service.Apply(switchLanguage, progress));
        }
        finally
        {
            SetBusy(false, string.Empty);
        }

        Log.Write($"日本語化完了: applied={report.AppliedRows} skipped={report.SkippedRows} variants={string.Join(",", report.Variants)} " +
                  $"lang={report.LanguageSwitched} langUnavailable={report.LanguageUnavailable || languageUnknown}");
        string languageNote = report.LanguageSwitched || languageBefore == GameInfo.EnglishLanguageNumber
            ? "・ゲーム内の言語は「English」のままにしてください（English の枠を日本語に置き換えています）。"
            : languageUnknown || report.LanguageUnavailable
                ? "・ゲームの言語設定を確認できませんでした。ゲームの設定画面で、言語を「English」にしてください（English の枠を日本語に置き換えています）。"
                : languageBefore is null
                    ? "・ゲームの起動時に言語の選択画面が出たら、「English」を選んでください（English の枠を日本語に置き換えています）。"
                    : "・ゲームの設定画面で、言語を「English」に切り替えてください（English の枠を日本語に置き換えています）。";
        string message = "日本語化が完了しました。\nゲームを起動すると日本語で表示されます。\n\n" + languageNote + "\n" +
                         "・元に戻すときは、このツールをもう一度起動して「元に戻す」を押してください。";
        if (report.SkippedRows > 0)
        {
            message += $"\n\n※ {report.SkippedRows} 行は原文が想定と異なるため、英語のままになっています。";
        }

        Dialogs.Show(this, message, MessageBoxButtons.OK, MessageBoxIcon.Information);
    }

    /// <param name="languageOnly">Only the language this tool switched is left to put back (the game files are original).</param>
    private async Task RestoreAsync(bool languageOnly)
    {
        var confirm = Dialogs.Show(this,
            languageOnly
                ? "ゲームの言語設定を、このツールが「English」に切り替える前の設定に戻します。よろしいですか？"
                : "日本語化を解除して、パッチを当てる前の状態に戻します。よろしいですか？",
            MessageBoxButtons.OKCancel, MessageBoxIcon.Question);
        if (confirm != DialogResult.OK || GameIsRunning())
        {
            return;
        }

        var progress = new Progress<string>(m => _progress.Text = m);
        SetBusy(true, languageOnly ? "言語設定を元に戻しています…" : "元に戻しています…", operating: true);
        RestoreReport report;
        try
        {
            report = await Task.Run(() => _service.Restore(progress));
        }
        finally
        {
            SetBusy(false, string.Empty);
        }

        Log.Write($"復元完了: variants={string.Join(",", report.Variants)} lang={report.LanguageRestored}" +
                  (report.Warning is null ? string.Empty : " warning=" + report.Warning.Replace('\n', ' ')));
        string message = !languageOnly
            ? report.LanguageRestored
                ? "元に戻しました。ゲームの言語設定も、日本語化する前の設定に戻しました。"
                : "元に戻しました。ゲームはオリジナルの状態（英語など）で起動します。"
            : report.LanguageRestored
                ? "ゲームの言語設定を元に戻しました。"
                : "ゲームの言語設定は、このツールが切り替えた後に変更されていたため、そのままにしました。";
        if (report.Warning is not null)
        {
            message += "\n\n※ " + report.Warning;
        }

        Dialogs.Show(this, message, MessageBoxButtons.OK, report.Warning is null ? MessageBoxIcon.Information : MessageBoxIcon.Warning);
    }

    private void SetBusy(bool busy, string message, bool operating = false)
    {
        _busy = busy;
        _operating = busy && operating;
        _progress.Text = message;
        _mainButton.Enabled = !busy;
        _languageLink.Enabled = !busy;
        UseWaitCursor = busy;
    }

    /// <summary>Closing the window ends the process: an operation must not be cut off halfway.</summary>
    private void OnFormClosing(object? sender, FormClosingEventArgs e)
    {
        if (_operating && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Dialogs.Show(this, "処理中です。終わるまでお待ちください。", MessageBoxButtons.OK, MessageBoxIcon.Information);
        }
    }

    private bool RestartElevated()
    {
        try
        {
            // The player's settings.ini goes along: an administrator account typed into the UAC prompt has its own %APPDATA%.
            Process.Start(new ProcessStartInfo(Environment.ProcessPath ?? Application.ExecutablePath)
            {
                UseShellExecute = true,
                Verb = "runas",
                Arguments = $"{StartOptions.ElevatedFlag} {StartOptions.SettingsOption} \"{_service.Settings.FilePath}\"",
            });
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            return false; // the user declined the UAC prompt
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Log.Write("管理者として起動できませんでした: " + ex);
            Dialogs.Show(this, "管理者として起動できませんでした。\n\n" + ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return false;
        }
    }

    private void OpenShell(string target)
    {
        try
        {
            if (!target.Contains("://", StringComparison.Ordinal) && !File.Exists(target) && !Directory.Exists(target))
            {
                Dialogs.Show(this, $"見つかりません: {target}", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            Dialogs.Show(this, ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
