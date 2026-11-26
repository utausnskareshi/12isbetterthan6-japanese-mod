# 12 is Better Than 6 日本語化パッチ（非公式）

Steam 版「[12 is Better Than 6](https://store.steampowered.com/app/410110/)」を日本語で遊べるようにする、有志による非公式の日本語化パッチです。
開発元（Ink Stains Games）・販売元（HypeTrain Digital）とは関係ありません。

- ボタン 1 つで日本語化でき、同じボタンで元の状態に戻せます。
- 本編と DLC「The Apostles」のテキストを日本語化します（約 1,560 行）。
- ゲーム本体（`12ibt6.exe`・`data.win`）は一切変更しません。
- 配布 Zip に .NET ランタイムを含めているので、追加のインストールは不要です（Windows 10 / 11 64bit）。

## 使い方

1. [Releases](https://github.com/utausnskareshi/12isbetterthan6-japanese-mod/releases) から `12ibt6-JapanesePatch-vX.Y.Z.zip` をダウンロードし、「すべて展開」します。
2. `12ibt6-JapanesePatch.exe` を起動します。
   - ゲームがインストールされていない場合は、その旨を表示して終了します。
   - 「Windows によって PC が保護されました」と出たら「詳細情報」→「実行」を押してください（電子署名のない exe のため表示されます）。
3. ［日本語化する］を押します。元に戻すときは、もう一度起動して［元に戻す］を押します。
4. ゲーム内の言語設定は **English のまま**にしてください（English の枠を日本語に置き換えています）。
   起動時に言語の選択画面が出たときも、English を選んでください。

詳しい説明は、配布 Zip 内の `README.txt`（[docs/README-dist.txt](docs/README-dist.txt)）を参照してください。

## 仕組み

- ゲームはテキストを外部ファイル `localization.csv` から、フォントを外部ファイル `NotoSerifCJKsc-Regular.otf` から読み込んでいます。
- パッチャーは、ユーザーの PC にある `localization.csv` を読み込み、**英語の列だけ**を日本語に置き換えて書き戻します。
  その他の列や改行コードはバイト単位でそのまま残します。
- フォントは、同じデザインで日本語の字形を持つ **Noto Serif CJK JP**（SIL OFL 1.1）に差し替えます。
- このゲームのエンジン（GameMaker 1.4）は、日本語を自動で折り返せません。
  そのため、表示枠ごとの幅とフォントの実寸から改行位置を計算して、改行記号を入れます。
  行頭・行末の禁則処理と、吹き出しの高さ調整も行います。
- 適用前に元のファイルをゲームフォルダ内の `_JapanesePatchBackup` にバックアップし、SHA-256 で照合してから書き換えます。
  途中で失敗した場合は自動で元に戻します。
  ［元に戻す］は、このツールが書き換えたままのファイルだけを戻します（ゲームの更新などで中身が変わったファイルには触れません）。
- High / Low Resolution の両方に適用します。
  ゲームの言語設定が English 以外の場合は、確認のうえ English に切り替えます。

## 権利について

この日本語化は、できるだけ権利を侵害しない形で配布できるように設計しています。

- ゲームのファイル（exe・data.win・CSV・フォント）は**一切含めず、再配布しません**。
- 原文（英語・ロシア語など）はリポジトリにも配布物にも含めません。
  翻訳データ（`translation/ja.json`）には、行番号、原文のハッシュ値（原文は復元できません）、日本語訳だけを入れています。
- 日本語化は、利用者の PC 上で、利用者が持っているゲームのファイルを書き換えて行います。
  いつでも元の状態に戻せます。
- 実行ファイルや DRM には手を加えません。

ただし、日本語訳文は原作テキストの翻訳（二次的著作物）であり、原作の権利は権利者に帰属します。
本プロジェクトは非営利の有志活動です。**権利者から要請があった場合は、速やかに公開を停止します。**
本パッチの利用は自己責任でお願いします。利用により生じた損害について、作者は責任を負いません。

## 不具合の報告

[Issues](https://github.com/utausnskareshi/12isbetterthan6-japanese-mod/issues) へお願いします。
ツールのログは `%LOCALAPPDATA%\12ibt6-jp-patch\patcher.log` に保存されています（ユーザー名を含むフォルダは `%USERPROFILE%` に置き換えて記録しています）。
ログやスクリーンショットを貼る前に、個人情報が含まれていないか確認してください。

## ビルド方法

必要なもの: Windows、.NET SDK 10、PowerShell 7

```powershell
./build/package.ps1   # フォントの取得（SHA-256 で検証）とビルドを行い、artifacts/ に配布 Zip と SHA-256 を作成
```

| パス | 内容 |
|---|---|
| `src/Ibt6JpPatch.Core` | ゲーム検出、CSV 書き換え、自動改行、バックアップ／復元 |
| `src/Ibt6JpPatch.App` | パッチャー本体（WinForms、単一 exe） |
| `translation/ja.json` | 翻訳データ（exe に埋め込まれます） |
| `build/` | フォント取得・配布 Zip 作成スクリプト |
| `docs/README-dist.txt` | 配布 Zip に入れる README |
| `third_party/noto-cjk/LICENSE` | フォントのライセンス（フォント本体はビルド時に公式リポジトリから取得します） |

## ライセンス

| 対象 | ライセンス |
|---|---|
| パッチャーのソースコード | [MIT License](LICENSE)（Copyright (c) 2026 歌うＬＩＮＥ彼氏） |
| 日本語訳文（`translation/ja.json`） | MIT License の対象外（上記「権利について」を参照） |
| Noto Serif CJK JP | SIL Open Font License 1.1 |
| .NET ランタイム | MIT License |

MIT License が適用されるのは、パッチャーのソースコードだけです。
日本語訳文、ゲーム「12 is Better Than 6」本体、第三者のコンポーネントには適用されません。
第三者のコンポーネントについては [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を参照してください。
