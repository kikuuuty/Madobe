# Madobe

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

### アップデート

タイトルバーの歯車から「Madobe の設定」を開き、「アップデート」で現在のバージョンを確認できます。「更新を確認」を押すと、GitHub Releases の最新の正式版と比較します。起動時の自動チェックは行いません。

新しいバージョンがある場合は、他の Madobe ウィンドウを閉じてから「更新して再起動」を選びます。確認画面で「OK」を押すと、インストーラーをダウンロードし、ファイルサイズと SHA-256 を照合してから設定を保存します。未保存の編集がある場合は、Neovim の終了確認で `Esc` を押すと更新も取り消せます。

Madobe の終了後、Windows の管理者権限の確認を許可すると、自動でインストールして Madobe を起動します。開いていたファイルや `--server` の接続は自動復元されません。ソースからビルドした場合も、更新先はインストーラーの配布版です。

### 表示と日本語入力

> v2.2.0 には設定画面がありません。[v2.2.0 の設定方法](https://github.com/kikuuuty/Madobe/blob/v2.2.0/README.md) を参照してください。

タイトルバーの歯車、または `Alt+Space` のメニューから「Madobe の設定」を開きます。表示の変更はその場で確認でき、「保存」で確定します。

| 設定項目 | 既定値 |
| --- | --- |
| 縦スクロールバー | オフ |
| フォントの合字 | オン |
| タイトルバーの背景色 | エディターに合わせる |
| フォントとサイズ | Neovim の `guifont`（未指定なら Consolas 12 ポイント） |
| 前回の IME 状態を復元 | オフ |
| コマンドラインと検索で IME を許可 | オン |
| 半角・直接入力のカーソル色 | Neovim の設定色 |
| 全角入力のカーソル色 | オレンジ（`#FFB454`） |

ノーマルモードとビジュアルモードでは IME がオフになります。挿入・置換モードに戻ったときに日本語入力を続けたい場合は、「前回の IME 状態を復元」をオンにします。

設定とウィンドウの位置・サイズは `%LOCALAPPDATA%\Madobe\settings.json` に保存されます。

### フォントと行間

「Madobe の設定」の「フォント」には、初めは Neovim の `guifont` が表示されます。各行でフォントとサイズを選べます。表示できない文字は上から順に次のフォントで補います。「＋ フォントを追加」で候補を増やし、↑・↓ で並べ替え、× で削除できます。

変更はその場でエディターに反映されます。「キャンセル」で元に戻り、「保存」でフォントの順序とサイズが Madobe の設定に保存されます。以後はこの設定が優先されます。Neovim の `guifont` や `init.lua` は変更しません。

**「Neovim の設定に戻す」を押して「保存」** すると、Madobe のフォント指定が削除され、再び `guifont` の変更に追従します。

Neovim 側でフォントと行間を指定する場合の `init.lua` の例です。Madobe で Neovim を起動したときだけ Consolas を使い、表示できない文字を Yu Gothic で補います。

```lua
if vim.g.madobe then
  vim.opt.guifont = "Consolas:h13,Yu Gothic:h13"
  vim.opt.linespace = 2
end
```

`:h13` は 13 ポイントを表します。フォントごとに異なるサイズも指定できます。行間には常に Neovim の `linespace` が使われます。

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

### パフォーマンステスト

#### 変更前の Madobe と比較する

初回は基準にしたいソースで `-SaveBaseline` を実行します。以後は機能追加やバグ修正の後に `-CompareBaseline` を実行します。毎回、作業中のソースから計測用の実行ファイルを一時フォルダーにビルドします。

```powershell
# 初回、または意図的に基準を更新するときだけ実行
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\performance.ps1 -SaveBaseline

# 変更後に実行
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\performance.ps1 -CompareBaseline
```

基準はこのPCの `bin\performance-baseline.json` に保存します。比較では更新しません。`-BaselinePath` で保存先を変更でき、`-CsvPath .\bin\samples.csv` で個別の計測値を残せます。PC、Neovim のバージョン、画面設定、行列数、計測回数が基準と異なるときは比較を中止します。

このモードには Visual Studio の C++ x64 ビルドツールと Windows SDK、DXGI Desktop Duplication が使える横向きのプライマリ画面が必要です。テストウィンドウが最前面で開閉するので、計測中は他の操作を控えてください。画面画像は保存しません。

| 項目 | 計測方法 | 中央値の許容幅の下限 |
| --- | --- | ---: |
| Startup | プロセスの起動開始から、先頭行の目印がデスクトップに現れるまで | 10 ms |
| FirstKey | 最初の `x` のキー押下メッセージから、文字の背景色が画面に反映されるまで | 3 ms |
| ASCII / Japanese | 同じ方法で `a` と `あ` を各10文字。日本語は `j` を `あ` に割り当て、IME 変換は除外 | 2 ms |
| Exit | 終了キーを送ってからプロセス終了まで | 4 ms |
| ScrollASCII / ScrollJapanese | 全画面で3行ずつスクロールし、先頭行の番号を検証して描画処理が戻るまで | 1 ms |

起動から終了までをウォームアップ後に10回、スクロールは英字・日本語それぞれ16回のウォームアップ後に96回測ります。スクロールは描画完了ごとに次の操作を送り、デスクトップへの反映は待ちません。

中央値が基準から **15% と表の下限の両方を超えて増加** すると `FAIL` になります。P95 は40件以上ある項目で、25% と表の下限の2倍を両方超えた場合に判定します。40件未満の P95 は参考値（`INFO`）です。1つでも `FAIL` があれば終了コードは非ゼロです。負荷の影響が考えられるときは、基準を上書きせずに同じ条件でもう一度比較してください。

判定処理だけをテストする場合は `powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\performance-baseline-test.ps1` を実行します。

#### コンソール版 Neovim と比較する

Windows のデスクトップで次のコマンドを実行すると、Madobe とコンソール版 Neovim の応答時間を比較できます。計測中は Madobe のウィンドウが繰り返し開閉します。ウィンドウを操作せずにお待ちください。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\performance.ps1
```

| 項目 | 計測区間 |
| --- | --- |
| Startup | プロセスの起動開始から、先頭行にテスト用の文字列が表示されるまで |
| FirstKey | 挿入モードで最初の `x` を送ってから、表示に反映されるまで |
| ASCII / Japanese | 続けて `a` と `あ` を各10回、一文字ずつ送ってから表示に反映されるまで |
| Exit | `:qa!` に割り当てたキーを送ってから、起動したプロセスが終了するまで |

両方で同じ `nvim.exe` を `--clean -i NONE -n` で起動し、表示の行数と列数を揃えます。計測用のビルドと設定は一時フォルダーに作成します。各1回のウォームアップ後、先に起動する側を交互に入れ替えて10組を測ります。

結果は中央値と95パーセンタイル（P95）をミリ秒で表示します。目標は全項目で `Ratio`（Madobe の中央値 ÷ コンソール版の中央値）が **1 以下**になることです。`-Check` を付けると、1項目でも目標を超えた場合にテストが失敗します。`-Rounds 20` で組数、`-Samples 8` で各文字の入力回数を変更でき、`-CsvPath .\performance.csv` で個々の計測値を保存できます。

Madobe は描画処理が戻った後、コンソール版は専用の非表示 Windows コンソールの画面バッファを読み取った時点で文字列を確認します。端末の描画負荷や計測方法に差があるため、比率はこの環境での目安です。IME の変換時間やモニターに実際に映るまでの時間は含みません。

### リリース

`v<メジャー>.<マイナー>.<パッチ>` 形式のタグを push すると、[GitHub Actions](.github/workflows/release.yml) がインストーラーと日本語のリリースノートを公開します。手動実行では公開せず、実行結果の「Summary」で本文を確認できます。

前回の正式版以降の日本語のコミット件名から、主な変更を最大3件掲載します。コミット本文の末尾に空行を挟んで `Release-Note: 日本語の説明` を書くと優先され、`Migration: 移行手順` は「旧版から更新する方へ」に掲載されます。

## クレジット

- アプリアイコンは Jason Long による [Neovim ロゴ](https://neovim.io/)（[CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)）の「N」を「M」にアレンジしたものです。
- 同梱の Madobe Icons は FiraMono Nerd Font Mono Regular をもとにしています。[フォントの出典とライセンス](assets/fonts/NOTICE.txt)
