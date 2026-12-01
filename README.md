# Madobe

Windows 11 x64 向けの、C# で書いた軽量な Neovim GUI です。起動するとウィンドウ全体が Neovim の編集画面になります。普段の `init.lua`、プラグイン、配色、キーマップを使えます。

## インストール

Windows 11 x64 用のインストーラーは、最新版のリリースページの「Assets」にある `Madobe-<バージョン>-Setup-x64.exe` です。[GitHub Releases からダウンロード](https://github.com/kikuuuty/Madobe/releases/latest)

Madobe は別途インストールした Neovim を使用します。Neovim 0.11 以降の `nvim.exe` を PATH に入れるか、環境変数 `MADOBE_NVIM` に実行ファイルのパスを指定してください。

Madobe が `nvim.exe` を見つけられない場合は、PowerShell で `where.exe nvim.exe` を実行して PATH から見つかる場所を確認できます。`MADOBE_NVIM` を設定している場合はその値が優先されます。`& $env:MADOBE_NVIM --version` で指定先の Neovim のバージョンを確認できます。

`Madobe-<バージョン>-Setup-x64.exe` をダブルクリックしてインストールし、スタートメニューから「Madobe」を起動します。インストールには管理者権限が必要です。既定のインストール先は `%ProgramFiles%\Madobe` で、すべてのユーザーがスタートメニューから起動できます。更新するときは新しいセットアップを実行し、削除するときは Windows の「設定」→「アプリ」→「インストールされているアプリ」から「Madobe」を選びます。

## コマンドラインからの起動

以下はソースからビルドした場合の例です。既定の場所にインストールした場合は `.\bin\madobe.exe` の代わりに `& "$env:ProgramFiles\Madobe\madobe.exe"` を使えます。手動で配置するときは `madobe.exe.config` を実行ファイルの隣に置いてください。

```powershell
.\bin\madobe.exe
.\bin\madobe.exe "C:\work\日本語 project\main.lua" "C:\work\日本語 project\test.lua"
.\bin\madobe.exe .
.\bin\madobe.exe --clean
.\bin\madobe.exe -u ".\config\minimal init.lua" +42 ".\src\main.lua"
.\bin\madobe.exe -p -c "set number" "一つ目.txt" "二つ目.txt"
.\bin\madobe.exe -- "-draft.txt"
```

Neovim の起動オプションはファイル名と一緒に指定できます。オプションを指定した場合、設定ファイルや編集対象の相対パスは Madobe を起動したディレクトリが基準です。`-` や `+` で始まるファイル名は `--` の後に指定します。端末にヘルプやバージョンを出力する用途には `nvim.exe --help` や `nvim.exe --version` を使います。

ファイルだけを指定すると、先頭ファイルの親フォルダーが作業ディレクトリになります。先頭にフォルダーを指定した場合はその場所で開きます。複数のファイルは Neovim の引数リストに入り、`:next` で順に開けます。未保存のまま閉じると、画面下部に Neovim の保存確認が出ます。Esc で編集に戻れます。

エクスプローラーから編集画面にファイルをドロップすると、先頭のファイルを表示します。複数選んだファイルはすべて `:ls` のバッファ一覧に入り、`:buffer` で切り替えられます。すでに表示中のファイルはそのウィンドウに移動し、編集中のバッファに未保存の変更があるときは分割して開きます。

終了時にウィンドウの位置、通常時のサイズ、最大化状態を `%LOCALAPPDATA%\Madobe\window-state.txt` に保存し、次回の起動時に復元します。最小化中に閉じた場合は最小化する前の状態で開きます。モニターを取り外した場合は、現在の作業領域に収まる位置に戻ります。

F11 を押すと、タイトルバーとウィンドウ枠が隠れ、現在のモニター全体が編集画面になります。もう一度 F11 を押すと元の位置・サイズ・最大化状態に戻ります。フルスクリーンのまま終了した場合も、次回は切り替え前の表示で開きます。

## 起動済みの Neovim に接続

接続したい Neovim で `:echo v:servername` を実行し、表示されたアドレスを `madobe --server` に渡します。例えばアドレスが `\\.\pipe\work` なら、別の PowerShell から次のように接続できます。

```powershell
.\bin\madobe.exe --server '\\.\pipe\work'
```

この名前で待ち受ける Neovim は `nvim --listen '\\.\pipe\work'` で起動できます。TCP で待ち受けている場合は `.\bin\madobe.exe --server 127.0.0.1:7777` のようにホストとポートを指定します。

開いているバッファ、未保存の変更、ウィンドウ分割、キーマップは接続先と共有されます。Madobe の閉じるボタンや Alt+F4 で切断した後も、Neovim は編集状態を保ったまま動き続けます。同じアドレスで再接続できます。Neovim 自体を終了するには `:qa` などを使います。

元の端末画面も開いている場合、Neovim は接続中の画面のうち最も小さい行数・桁数に合わせて表示します。

## マウス操作

縦ホイールは回した量に応じてスクロールします。高精度ホイールの細かい動きは1ノッチ分まで積み上げ、複数ノッチ分をまとめて回したときはその回数を Neovim に渡します。1ノッチあたりの行数は、たとえば `:set mousescroll=ver:2` で2行に設定できます。

編集画面でキーを入力するとマウスポインターが隠れ、マウスを動かすと再表示されます。日本語の変換中も同じ動作です。常に表示するには `:set nomousehide`、元に戻すには `:set mousehide` を使います。

ノーマルモードでマウスが有効なとき、戻るボタン（`<X1Mouse>`）と進むボタン（`<X2Mouse>`）でジャンプ履歴をたどれます。同じ場所で連打すると、押した回数だけ移動します。

既定の割り当ては次のとおりです。`lua/config/madobe_config.lua` で割り当てを変更すると、連打にも反映されます。

```lua
vim.opt.mouse:append("n")
vim.keymap.set("n", "<X1Mouse>", "<C-o>", { desc = "ジャンプ履歴を戻る" })
vim.keymap.set("n", "<X2Mouse>", "<C-i>", { desc = "ジャンプ履歴を進む" })
```

## 日本語入力

ノーマルモードとビジュアルモードでは、IME をオフにして直接入力に固定します。挿入・置換モードは既定では毎回直接入力で始まり、半角／全角キーで自由に切り替えられます。変換中の Esc は IME の変換取り消しに使えます。

挿入・置換モードに戻ったときに前回の入力状態を復元するには、`lua/config/madobe_config.lua` に次の行を追加し、Madobe を起動し直してください。

```lua
vim.g.madobe_restore_ime_in_insert = true
```

たとえば、ひらがな入力で `Esc` を押してノーマルモードに戻り、`j` で移動して `A` を押すと、ひらがな入力を再開できます。直接入力で挿入を終えたときは、次回も直接入力です。状態はウィンドウごとに記憶し、起動後の最初の挿入は直接入力で始まります。

`:` のコマンドライン、`/`・`?` の検索、内蔵ターミナルへの入力でも日本語を使えます。コマンドラインと検索も半角に固定したい場合は、`lua/config/madobe_config.lua` に `vim.g.madobe_ime_in_cmdline = false` を書いて Madobe を起動し直してください。

変換中はカーソル位置に読みを表示し、変換対象の文節を強調します。未確定文字列の区切りと各文字のセル幅は、起動中の Neovim に非同期で問い合わせます。`ambiwidth` や `setcellwidths()` による指定も字間と候補の表示位置に反映されます。Space で変換し、候補一覧が開いたら矢印キーで選んで Enter で確定します。候補を開くキーやキャンセルの段階は IME の設定に従います。

IME が Windows の候補一覧を公開する場合は、Madobe が現在のページと選択行を描画します。下に収まらない一覧は文節の上に表示します。独自の候補ウィンドウを使う IME には文節の位置を伝え、IME 本来の表示と操作を使います。文字が確定すると Neovim に入力され、`<Esc>` のような文字列もそのまま入力できます。候補データの形式は [Windows の CANDIDATELIST 仕様](https://learn.microsoft.com/ja-jp/windows/win32/api/imm/ns-imm-candidatelist) に対応しています。

## 表示設定

`vim.g.madobe` は Madobe で起動したときに `init.lua` の先頭から `true` になります。Madobe 専用の設定は、次のように `init.lua` から読み込めます。

```lua
if vim.g.madobe then
  require("config.madobe_config")
end
```

Neovim の設定ディレクトリに `lua/config/madobe_config.lua` を作り、描画オプションを書きます。

```lua
vim.g.madobe_title_background_color = "auto"
```

既定の `"auto"` ではタイトルバーがエディタの背景色に追従し、`:colorscheme` や `:highlight Normal` の変更もその場で反映されます。固定色には `"#243142"` のような `#RRGGBB` を指定できます。タイトルの文字色は背景の明るさに合わせて白か黒に切り替わります。

`init.lua` でフォント名、ポイントサイズ、追加の行間を指定できます。フォントの既定値は Consolas 12 ポイントです。タブライン、ステータスライン、カーソル形状、マウスは Neovim 側で設定します。

```lua
vim.opt.guifont = "Consolas:h13"
vim.opt.guifontwide = "Yu Gothic" -- 全角文字に游ゴシックを使う
vim.g.madobe_nerd_font = "FiraMono Nerd Font Mono" -- アイコンに使う
vim.opt.linespace = 2
```

Fira Code や Cascadia Code などの合字対応フォントがインストールされていれば、`vim.opt.guifont = "Fira Code:h13"` のように指定すると、同じハイライト内の `=>` や `!=` がフォントの合字で表示されます。カーソル移動・選択・削除は元の文字単位です。合字は既定で有効です。起動中に `:lua vim.g.madobe_ligatures = false` で無効にでき、`true` で再び有効になります。

`guifontwide` は漢字・かななど、Neovim が2セル幅で表示する文字のフォントです。サイズを省略すると `guifont` に追従します。`"Yu Gothic:h12,MS Gothic:h12"` のように候補を並べると、インストール済みの先頭のフォントを使います。空にするか候補がすべて未インストールの場合は `guifont` に戻ります。

起動中は `:set guifontwide=Yu_Gothic:h13` で切り替えられます。フォント名は Windows の登録名を優先し、その名前が見つからないときに `_` を空白として検索します。IME の未確定文字と Madobe が描画する変換候補一覧にも反映されます。

`madobe_nerd_font` にはインストール済みのアイコンフォントを指定します。ファイルアイコンや Powerline の区切りなど、Unicode の私用領域の文字は、指定したフォントに字形があるときにそのフォントで描画します。通常の Unicode 記号は `guifont`・`guifontwide` を優先し、字形が不足するときにアイコンフォントを使います。結合文字や絵文字のシーケンスはまとめて本文フォントで描画します。いずれもセル幅は Neovim の指定に従います。

`:h13` のようにサイズを指定でき、省略すると `guifont` のサイズに追従します。複数候補は `"Symbols Nerd Font Mono,FiraMono Nerd Font Mono"` のように指定できます。起動中の変更も即時に反映され、`nil`、空文字列、または候補がすべて未インストールの場合はセル幅に応じて `guifont`・`guifontwide` に戻ります。

配色やプラグインが指定した波線（`undercurl`）、二重下線（`underdouble`）、点線の下線（`underdotted`）、破線の下線（`underdashed`）、取り消し線（`strikethrough`）を表示します。線の色はハイライトの `sp`（`:highlight` では `guisp`）で指定でき、省略すると文字色を使います。

カーソルの点滅は Neovim の `guicursor` でモード別に設定できます。例えば、次の行を `init.lua` に加えると、挿入モードでは入力が止まってから 700 ミリ秒後に点滅が始まり、400 ミリ秒の消灯と 250 ミリ秒の点灯を繰り返します。3 つの時間のどれかを 0 にすると、そのモードでは常時点灯します。IME 変換中も同じ設定で入力位置が点滅します。

```lua
vim.opt.guicursor:append("i:ver25-blinkwait700-blinkoff400-blinkon250")
```

IME を全角に切り替えるとカーソルがオレンジ（`#FFB454`）に、半角に戻すと通常のカーソル色になります。半角カタカナと IME オフは半角色、ひらがな・全角カタカナ・全角英数は全角色を使います。ブロック、縦線、下線、変換中のカーソルに反映されます。

色を変えるには `init.lua` に次の設定を追加し、Madobe を起動し直してください。片方だけ指定することもできます。

```lua
vim.g.madobe_ime_cursor_colors = {
  halfwidth = "#60A5FA", -- 半角・直接入力
  fullwidth = "#FFB454", -- 全角
}
```

### 縦スクロールバー

縦スクロールバーは既定で無効です。`lua/config/madobe_config.lua` などの起動時設定で `true` を指定して Madobe を起動し直すと、縦にスクロールできるときに右端に表示します。無効に戻すには `false` を指定するか、設定行を削除します。

```lua
vim.g.madobe_vertical_scrollbar = true
```

上下・左右に分割すると、縦にスクロールできる各領域の右端にバーが表示されます。別の領域のバーをドラッグしても、キーボードの入力先はそのままです。左右の分割境界では、バーのすぐ右側をドラッグして分割幅を変更できます。内容が縦に収まる領域ではバーが隠れます。

バーは本文やカーソルの手前に重なり、右端まで文字がある行でもつまみが途切れません。本文の桁数は変わらず、最終列の文字はセルの中央をクリックして選べます。ステータス行やコマンドラインも右端まで使えます。

つまみは配色になじむ細い角丸の線で表示され、ポインターを重ねると太くなります。つまみをドラッグするか、バーの余白をクリックすると、その位置へスクロールします。

## ビルドとテスト

Windows PowerShell と .NET Framework 4.8 の C# コンパイラーでビルドできます。外部 NuGet パッケージは不要です。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
powershell -NoProfile -ExecutionPolicy Bypass -File .\tests\smoke.ps1
```

スモークテストは一時ディレクトリに設定を分離して Neovim を起動します。補完の確定後に日本語を再入力し、遅れて IME の候補通知が届いても文字入力と保存確認のキャンセルができることを検証します。候補ページの描画と配置、日本語パス、フォント変更、リサイズ、長い確定文字列、保存、Undo、検索欄への入力も対象です。環境変数 `MADOBE_TEST_BLINK` にインストール済みの `blink.cmp` のフォルダーを指定すると、そのプラグインでも Tab と Enter を使った補完を検証します。

## インストーラーの配布

公開したいコミットに `v<メジャー>.<マイナー>.<パッチ>` 形式のタグを付けて push します。たとえば 2.0.1 を公開する場合は、次を実行します。

```powershell
git tag v2.0.1
git push origin v2.0.1
```

GitHub Actions がタグの番号を使って Windows x64 インストーラーをビルドし、同じタグの GitHub Release に EXE を添付して公開します。公開前にビルドを確認するには、GitHub の「Actions」→「Release Windows installer」→「Run workflow」で、確認したいバージョンタグを入力します。

ローカルで同じバージョンをビルドするには、Inno Setup 7 をインストールして次を実行します。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build-installer.ps1 -Version 2.0.1
```

出力先は `bin\Madobe-<バージョン>-Setup-x64.exe` です。`-Version` を省略した場合は `app.manifest` のバージョンを使います。コンパイラーを別の場所に置いた場合は `-IsccPath` で `ISCC.exe` を指定できます。

## アイコン

Madobe のアイコンは、Jason Long による [Neovim ロゴ](https://neovim.io/)（[CC BY 3.0](https://creativecommons.org/licenses/by/3.0/)）の「N」を「M」にアレンジしたものです。
