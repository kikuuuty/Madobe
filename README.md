# Madobe

![Madobe でフォント設定のソースコード（SettingsFonts.cs）を開いた画面](assets/madobe.png)

Madobe は Windows 11 x64 向けの軽量な Neovim GUI です。普段の `init.lua`、プラグイン、配色、キーマップをそのまま使えます。

- **日本語入力** — 変換中の文字をカーソル位置に表示します。カーソルの色で半角・全角を見分けられます。
- **フォント** — 英数字と日本語に別々のフォントを指定できます。合字や Nerd Fonts のアイコンにも対応しています。
- **ウィンドウ操作** — 分割したウィンドウごとに縦スクロールバーを使えます。`F11` で全画面表示を切り替えられます。

## インストール

1. **Neovim 0.11 以降**をインストールし、PowerShell で `nvim.exe --version` を実行してバージョンを確認します。
2. [GitHub Releases](https://github.com/kikuuuty/Madobe/releases/latest) の「Assets」から `Madobe-<バージョン>-Setup-x64.exe` をダウンロードし、管理者権限でインストールします。
3. スタートメニューから「Madobe」を起動します。ファイルはエクスプローラーから編集画面にドラッグ＆ドロップして開けます。

`nvim.exe` が見つからない場合は、実行ファイルのあるフォルダーを `PATH` に追加してください。環境変数 `MADOBE_NVIM` に `nvim.exe` のフルパスを指定すると、`PATH` より優先されます。

## 設定

タイトルバーの歯車、または `Alt+Space` のメニューから「Madobe の設定」を開きます。タブはクリックまたは `Ctrl+Tab` / `Ctrl+Shift+Tab` で切り替えられます。表示やフォントの変更はその場で確認できます。「保存」で全タブの変更を確定し、「キャンセル」で元に戻せます。

> v2.2.0 には設定画面がありません。[v2.2.0 の設定方法](https://github.com/kikuuuty/Madobe/blob/v2.2.0/README.md) を参照してください。

### 設定の一覧

| タブ | 設定項目 | 既定値 |
| --- | --- | --- |
| 一般 | 縦スクロールバー | オフ |
| 一般 | タイトルバーの背景色 | エディターに合わせる |
| ウィンドウ | 位置・通常時のサイズ・表示状態 | それぞれ前回の値を復元 |
| フォント | フォントとサイズ | Neovim の `guifont`（未指定なら Consolas 12 ポイント） |
| フォント | フォントの合字 | オン |
| 日本語入力 | 前回の IME 状態を復元 | オフ |
| 日本語入力 | コマンドラインと検索で IME を許可 | オン |
| 日本語入力 | 半角・直接入力のカーソル色 | Neovim の設定色 |
| 日本語入力 | 全角入力のカーソル色 | オレンジ（`#FFB454`） |

ノーマルモードとビジュアルモードでは IME がオフになります。挿入・置換モードに戻ったときに日本語入力を続けたい場合は、「前回の IME 状態を復元」をオンにします。

設定とウィンドウの位置・サイズは `%LOCALAPPDATA%\Madobe\settings.json` に保存されます。

### ウィンドウ

次回起動時の位置、通常時のサイズ、表示状態を個別に選べます。たとえば、位置は毎回「画面中央」にして、サイズだけ前回の値を復元できます。

| 設定項目 | 選択肢 |
| --- | --- |
| 位置 | 前回の位置、画面中央、座標を指定（左上の X・Y） |
| 通常時のサイズ | 前回のサイズ、既定のサイズ、サイズを指定（幅・高さ） |
| 表示状態 | 前回の状態、通常、最大化 |

座標とサイズはピクセル単位です。「現在値を使う」で通常表示時の値を取り込めます。指定した値は終了時に上書きされません。最大化で起動した場合は、通常表示に戻すと指定した位置とサイズになります。モニターを外した場合などは、画面内に収まるよう起動時に調整します。

### フォントと行間

「＋ フォントを追加」でフォントを選び、行ごとにサイズを指定します。各文字には、一覧の上から順に、その文字を表示できる最初のフォントを使います。↑・↓ で優先順位を変え、× で削除できます。

Madobe でフォントを保存すると、Neovim の `guifont` より優先されます。`guifont` や `init.lua` は変更しません。再び `guifont` を使うには「Neovim の設定に戻す」を押して「保存」します。

Neovim 側でフォントと行間を指定する場合の `init.lua` の例です。Madobe で Neovim を起動したときだけ Consolas を使い、表示できない文字を Yu Gothic で補います。

```lua
if vim.g.madobe then
  vim.opt.guifont = "Consolas:h13,Yu Gothic:h13"
  vim.opt.linespace = 2
end
```

`:h13` は 13 ポイントを表します。フォントごとに異なるサイズも指定できます。行間には常に Neovim の `linespace` が使われます。

### アップデート

「一般」タブの「アップデート」に現在のバージョンが表示されます。起動時の自動チェックは行いません。

1. 「更新を確認」を押して、GitHub Releases の最新の正式版と比較します。
2. 新しいバージョンがあれば、他の Madobe ウィンドウを閉じ、「更新して再起動」を選びます。
3. 「OK」を押すと、Madobe がインストーラーをダウンロードし、ファイルサイズと SHA-256 を照合してから設定を保存します。
4. Madobe の終了後、Windows の管理者権限の確認で許可すると、インストールが始まり、完了後に Madobe が起動します。

未保存の編集がある場合は、Neovim の終了確認で `Esc` を押すと更新も取り消せます。再起動後、開いていたファイルや `--server` の接続は自動復元されません。ソースからビルドした場合も、更新先はインストーラーの配布版です。

## PowerShell からの起動

既定の場所にインストールした場合の例です。

```powershell
$madobe = "$env:ProgramFiles\Madobe\madobe.exe"
& $madobe .                       # 現在のフォルダーを開く
& $madobe "一つ目.txt" "二つ目.txt"  # :next で次のファイルへ移動
& $madobe --clean                 # ユーザー設定を読み込まずに起動
```

起動済みの Neovim に接続するには、接続先で `:echo v:servername` を実行し、表示されたアドレスを `--server` に渡します。

```powershell
& $madobe --server '\\.\pipe\work'
```

閉じるボタンや `Alt+F4` で切断しても、接続先の Neovim は未保存の変更を保持したまま動き続けます。

## ビルドとテスト

Windows PowerShell と .NET Framework 4.8 の C# コンパイラーを使います。リポジトリのルートで次のコマンドを実行します。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\smoke.ps1
```

ビルドしたアプリは `.\bin\madobe.exe` から起動できます。インストーラーの作成には Inno Setup 7 と [build-installer.ps1](build-installer.ps1) を使います。

### リリース

`v<メジャー>.<マイナー>.<パッチ>` 形式のタグを push すると、[GitHub Actions](.github/workflows/release.yml) がインストーラーと日本語のリリースノートを公開します。手動実行では公開せず、実行結果の「Summary」で本文を確認できます。

前回の正式版以降の日本語のコミット件名から、主な変更を最大3件掲載します。コミット本文の末尾に空行を挟んで `Release-Note: 日本語の説明` を書くと優先され、`Migration: 移行手順` は「旧版から更新する方へ」に掲載されます。

## クレジット

- アプリアイコンは Jason Long による [Neovim ロゴ](https://neovim.io/)（[CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)）の「N」を「M」にアレンジしたものです。
- 同梱の Madobe Icons は FiraMono Nerd Font Mono Regular をもとにしています。[フォントの出典とライセンス](assets/fonts/NOTICE.txt)
