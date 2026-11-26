using Ibt6JpPatch.Core;
using Ibt6JpPatch.Core.Settings;
using Ibt6JpPatch.Core.Steam;
using Ibt6JpPatch.Core.Translation;
using Ibt6JpPatch.Core.Util;

namespace Ibt6JpPatch.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        var options = StartOptions.Parse(args);

        // A copy restarted as administrator waits a little for the window that started it to close.
        using var instance = SingleInstance.TryAcquire(options.Elevated ? TimeSpan.FromSeconds(15) : TimeSpan.Zero);
        if (instance is null)
        {
            Dialogs.Show(null, "このツールはすでに起動しています。\n開いているウィンドウを使ってください。", MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 5;
        }

        Log.Write(options.Elevated ? "起動（管理者として）" : "起動");

        // 1) Is the game installed? (requirement: if not, say so and exit)
        GameInstallation? game;
        try
        {
            game = SteamLocator.CreateForWindows().FindGame();
        }
        catch (Exception ex)
        {
            Log.Write("検出エラー: " + ex);
            game = null;
        }

        if (game is null)
        {
            Log.Write("ゲームが見つからないため終了");
            Dialogs.Show(null,
                $"「{GameInfo.Title}」（Steam版）がこのパソコンにインストールされていません。\n\n" +
                "Steam でゲームをインストールしてから、もう一度このツールを起動してください。",
                MessageBoxButtons.OK, MessageBoxIcon.Information);
            return 1;
        }

        Log.Write($"ゲーム検出: {game.RootDirectory} ({game.FoundBy}) variants={string.Join(",", game.Variants.Select(v => v.Name))}");

        // 2) Are the files shipped with the tool present and intact?
        if (!File.Exists(AppInfo.FontPath))
        {
            Log.Write("同梱フォントが見つからないため終了: " + AppInfo.FontPath);
            Dialogs.Show(null,
                "必要なファイル（data フォルダ内のフォント）が見つかりません。\n\n" +
                "ダウンロードした Zip ファイルを「すべて展開」してから、展開先のフォルダにある exe を起動してください。",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 2;
        }

        string? fontSha;
        try
        {
            fontSha = FileUtil.Sha256OfFile(AppInfo.FontPath);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Log.Write("同梱フォント読み込みエラー: " + ex);
            fontSha = null;
        }

        if (!string.Equals(fontSha, AppInfo.FontSha256, StringComparison.OrdinalIgnoreCase))
        {
            if (fontSha is not null)
            {
                Log.Write("同梱フォントが想定と異なるため終了: sha256=" + fontSha);
            }

            Dialogs.Show(null,
                "同梱のフォントファイルを読み込めないか、壊れているか、別のファイルに置き換えられています。\n\n" +
                "配布ページから Zip をダウンロードし直してください。",
                MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 3;
        }

        TranslationPack pack;
        try
        {
            pack = TranslationPack.LoadEmbedded();
        }
        catch (Exception ex)
        {
            Log.Write("翻訳データ読み込みエラー: " + ex);
            Dialogs.Show(null, "翻訳データを読み込めませんでした。\n\n" + ex.Message, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 4;
        }

        // The player's own settings.ini; a copy restarted as administrator gets its path from the copy that started it.
        var settings = options.SettingsPath is { } path ? new GameSettings(path) : GameSettings.Default();
        Application.Run(new MainForm(game, pack, settings, options.Elevated));
        return 0;
    }
}
