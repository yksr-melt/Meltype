# Meltype SKK

[Meltype](https://github.com/yksr-melt/Meltype) (雪代 / Yukishiro) のフォークです。SKK方式の変換機構 (SKK辞書・送り仮名変換・ユーザー辞書学習) を統合した単一のIMEを目指します。

- ライセンス: **GPL-3.0-or-later** (上流と同一。LICENSE / THIRD-PARTY-NOTICES.md を参照)
- 上流: [yksr-melt/Meltype](https://github.com/yksr-melt/Meltype) の main に追従します (リリースごとにマージ)
- 上流の説明書は [yksr-melt/Meltype の README](https://github.com/yksr-melt/Meltype/blob/main/README.md) を参照してください

## 構成の追加点 (このフォークでの差分)

- `src/Meltype.Skk/`: SKKエンジン層 (名前空間 `Meltype.Skk`)
  - `SkkDictionary`: SKK-JISYO.L 系システム辞書の読み込みと索引 (okuri-nasi / okuri-ari)
  - `SkkEngine`: 変換制御 (送り仮名判定・数値変換・候補並び替え・学習呼び出し)
  - `SkkUserDictionary`: ユーザー辞書への追記と使用順ソート

現時点は骨格のみです。詳細な設計は仕様書 (v1.1) に基づきます。
