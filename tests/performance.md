# Madobe の性能測定

リポジトリのルートで PowerShell から実行する。通常実行はコンソール版 Neovim と起動、初回入力、英字、日本語、終了を比較する。英字と日本語は奇数ラウンドで英字を先に、偶数で日本語を先に入力する。両順序を同数にするには偶数の `-Rounds` を使う。日本語は「あ」の入力で、IME 変換は含まない。

```powershell
.\tests\performance.ps1
.\tests\performance.ps1 -SaveBaseline -CsvPath bin\reference.csv
.\tests\performance.ps1 -CompareBaseline -CsvPath bin\current.csv
.\tests\performance-baseline-test.ps1
```

`-SaveBaseline` と `-CompareBaseline` は Visual Studio の C++ x64 ビルドツールと Windows SDK を使う。測定中は主画面にテスト用ウィンドウが出るため、操作せず、他のウィンドウで覆わない。新しい基準値は `bin\performance-baseline-v2.json` に保存する。旧形式の基準値とは比較できない。最後のコマンドは合否判定のみをテストする。

## デスクトップ測定の読み方

起動と単発入力はデスクトップにマーカーが表示されるまでを測る。以下の項目も同時に測定する。CSV の数値は `Value`、単位は `Unit` に入り、時間だけは従来の `Milliseconds` にも入る。

| 項目 | 測定内容 |
| --- | --- |
| EditBurst | 6文字入力と4文字削除を5回、描画待ちを挟まずに繰り返す。末尾に確認用の z を入力し、期待どおりの行を描画した後のアプリ内通知までを測る。 |
| ScrollASCII / ScrollJapanese | 全画面で3行ずつスクロールし、毎回アプリ内の描画完了を待つ。16回の準備後に96回測る。 |
| FrameGap | 毎秒60回を目標に3行スクロールを120回送る。先頭行に埋め込んだ番号がデスクトップ上で変わった時刻の間隔を測る。 |
| Missed | 120回のうちデスクトップキャプチャで観測できなかった更新の割合。描画の統合やキャプチャの取りこぼしも含む。 |
| Idle…Cpu / Scroll…Cpu | 1.5秒の待機中と毎秒60回のスクロール中の平均 CPU 使用率。論理 CPU 1個の使用率を100%とする。 |
| Idle…Private / Scroll…Private | 各区間終了時のプライベートメモリ量（MiB）。ピーク値や物理メモリの常駐量とは異なる。 |

CPU とメモリは Madobe プロセスだけを対象とし、子プロセスの Neovim と測定プログラムは含まない。各言語の各区間で1回ずつ測る。基準値との比較では、中央値の15%と項目別の最小許容幅の大きい方を超える増加を検出する。最小許容幅は待機時 CPU が2ポイント、スクロール時 CPU が10ポイント、メモリが8 MiB、未観測率が5ポイント。P95 は両方の標本数が40以上の場合に判定する。
