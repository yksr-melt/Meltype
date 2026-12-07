<!-- 埋められるところだけで構いません。足りないところはメンテナーが整えます。 -->

## 変更の内容

<!-- 何を、なぜ変えたか。関係する Issue があれば「Fixes #123」と書いてください。
     新しい機能・設定の追加は、先に相談した Issue の番号を書いてください (CONTRIBUTING.md の「Pull Request」) -->

## 期待する打鍵と変換

<!-- 直した結果を「入力 → 期待」の形 (例: 「しゃおみ → Xiaomi」「`nihongowohanasu` → 日本語を話す」) で書くと、Pull Request のチェック「報告の再現」が Pull Request のコードで確かめます。
     かなの入力は変換の候補に期待した語が出るか、英字の入力は打って Enter または Space を押した結果を比べます。
     「Fixes #12」で閉じる報告の例も、ここに書いてください。 -->

## 変更のある環境

<!-- この変更で動きが変わる環境すべてに x を付けてください。環境によらない変更 (文書・CI など) では、この節を消してください -->

- [ ] Windows (Meltype IME)
- [ ] Windows (Meltype キーボード)
- [ ] macOS
- [ ] Linux (fcitx5)
- [ ] Linux (IBus)

## 確認したこと

<!-- 当てはまるものに x を付けてください -->

- [ ] `dotnet test --project src/Meltype.Core.Tests` のテストが通る (Windows なら `dotnet test --solution Meltype.sln`)
- [ ] 判定・変換を変えたときは、報告された例と、偽陽性になりそうな似た入力の例をテストに足した (「精度の比較」の「結果が変わった例」も確かめた)
- [ ] 辞書だけの変更
- [ ] 実際に打って確かめた (OS とアプリ: )
- [ ] AI を使った (使った部分: ) — 中身を理解し、自分で確かめた。**使ったら必ずチェックしてください** (書かずに AI で作ったものに見える場合はクローズすることがあります) ([AI の利用について](https://github.com/yksr-melt/Meltype/blob/main/CONTRIBUTING.md#ai-の利用について))

## 貢献者ライセンス契約 (CLA)

まだ CLA v2.0 に同意していない方には、bot が全文と同意文をコメントします。同意していただける場合は、その Pull Request に同意文を 1 行だけコメントしてください。一度同意すれば次からは不要です。詳しくは https://github.com/yksr-melt/Meltype/blob/main/CONTRIBUTING.md
