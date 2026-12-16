テストは確かめる方法でフォルダーを分ける。

| フォルダー | 置くテスト |
| --- | --- |
| `Typing/Cases/<テーマ>/<テストの名前>.tsv` | 打って Enter で確定した文字だけを確かめる例。1 行に `打鍵列<Tab>確定した文字`、期待は変換エンジンを使わずに判定だけで確定した結果 (英字とかな。`Typing/TypingCaseTests.cs` が流す)。足すときは新しいファイルにする (同じファイルの末尾に足す Pull Request どうしがコンフリクトする) |
| `Typing/` | `TypingHarness.Keyboard` で打って、表示・候補・学習・確定を確かめる (TSV に書けないもの) |
| `Contract/` | フロントと Core の境目 (`ImeHost` の JSON・キーを 1 つずつ渡す `ImeHost`・C API・CLI) |
| `Unit/<Meltype.Core のフォルダー>/` | Core のクラスを直接呼ぶ。フォルダーはテストする型のある `src/Meltype.Core` のフォルダーと同じ |
| `Quality/` | 品質テストの正解率・網羅・ファズ |
| `Invariants/` | コード全体で成り立つ決まり (static からたどれる状態は書き換えられない) |
| `Support/` | テスト用の偽物と部品 |
