# 性能の計測 (--perf)

変更の前と後の性能は `--perf` で測り、`--perf-compare` で比べます。
Meltype キーボードで決まった例文を打ち、1 キーの遅延・Space で変換する遅延・段階ごとの時間・候補の数・Mozc の控えの使い回し・メモリを測ります。
アプリ本体には組み込まないので、ふだんの入力では何も測らず、何もログに残しません。
精度は `--perf` では測りません。[開発文書の「精度の比較」](../../docs/dev/DEVELOPMENT.md#精度の比較) の手順で比べます。

```bash
node tools/fetch-mozc.ts
dotnet run -c Release --project src/Meltype.Core.DevTools -- --perf perf.json
```

`--perf 出力ファイル [例文のファイル] [回数]` です。例文は既定で `src/Meltype.Core.DevTools/data/perf-cases.txt` (1 行に 1 つの打ったもの)、回数は 5 回です。
`mozc_server` は、`MELTYPE_MOZC` に指定したもの、無ければ `node tools/fetch-mozc.ts` で取得したものを使います。どちらも無いとエラーになります。`--judge-only --perf` は判定だけ (漢字にしない) で測るので、時間は Mozc ありのものと比べられません。
必ず `-c Release` で動かしてください (結果の `meta.configuration` に残ります)。

## 前と後を比べる

```bash
tmp=$(mktemp -d)
git worktree add ../meltype-base main
(cd ../meltype-base && dotnet run -c Release --project src/Meltype.Core.DevTools -- --perf "$tmp/base.json")
dotnet run -c Release --project src/Meltype.Core.DevTools -- --perf "$tmp/current.json"
dotnet run -c Release --project src/Meltype.Core.DevTools -- --perf-compare "$tmp/base.json" "$tmp/current.json"
```

`--perf-compare` は、項目ごとの前・後・倍率を Markdown の表で出します。性能に影響する Pull Request には、この表を貼ってください。
比べる 2 つの版は、どちらも `--perf` がある版 (#279 より後) にしてください。

時間はばらつきます。同じ版を 2 回測っても、p95 は 1.5 倍、p99 は 2 倍ほどずれることがあります。

- ほかに重い処理が動いていないときに、同じ PC・同じ電源の設定で測る
- 前 → 後 → 前 → 後 のように交互に 2 回ずつ測り、同じ版どうしのずれより大きいかを見る
- 回数を増やす (`--perf perf.json src/Meltype.Core.DevTools/data/perf-cases.txt 20`) と p99 が安定する
- 回数・控えの使い回し率・候補の数はばらつかないので、変わっていればそれは変更のせいです

## 測るもの

1 つの例文を、変換の控えを捨ててから打つ (**cold**) のと、すぐにもう一度打つ (**warm**、控えが残っている) のを交互に繰り返します。最初の 1 周は JIT と mozc_server の起動を済ませるためだけに打ち、数えません。
時間はミリ秒で、p50 / p95 / p99 は小さい方から 50% / 95% / 99% の位置の値 (nearest-rank 法) です。

| 結果の項目 | 意味 |
|---|---|
| `latency.keyCold` / `keyWarm` | 1 キーを押してから変換ボックスの表示ができるまで (ライブ変換で Mozc に頼む時間を含む) |
| `latency.conversionCold` / `conversionWarm` | Space を押してから変換の結果と候補が出るまで |
| `stages.cold` / `warm` | 1 文 (例文を打って Space で変換するまで) あたりの時間の内訳。`ConverterMs` は変換エンジン (Mozc) を呼んだ時間、`CandidatesMs` は候補の一覧を引いた時間、`OtherMs` はそれ以外 (判定・ローマ字・文節の組み立て・辞書の候補)、`ConverterCalls` は変換エンジンを呼んだ回数 |
| `cache` | Mozc の控えの使い回し。`ConversionHitRate` は同じ読みの変換を使い回した割合、`CandidateHitRate` は候補の一覧を使い回した割合、`HelperMsPerCall` は Mozc との 1 回のやり取り (変換は IPC の数往復) の時間 |
| `candidates` | Space で変換したときの、選んでいる文節の候補の数 |
| `memory` | `managedHeapStartBytes` / `EndBytes` は辞書を読んだ後・測り終えた後の .NET のヒープ (常駐のメモリ)、`peakWorkingSetBytes` はプロセスの最大のメモリ、`helperWorkingSetBytes` は mozc_server のメモリ、`allocatedBytesPerKey` は 1 キーあたりに一時的に確保したメモリ |
| `results` | 例文ごとの結果 (結果の文字列・候補の数・1 キーの p95・変換の時間) |

変換の控えの回数と Mozc とのやり取りの時間は、`MozcConverter.Statistics()` で読みます。控えを引くときに回数を足しているだけなので、ふだんの入力は遅くなりません (アプリはこれを読みません)。

## 入力した文字について

結果の JSON には、例文のファイルにある文と、それを打った結果だけが入ります。
例文のファイルには、自分が実際に打った文 (メール・チャットなど) を入れないでください。足すときは、作った文か、公開されている文にしてください。

## 測らないもの

Windows のキーボードフック・TSF・IMK・IBus とのやり取りと、画面に描くまでの時間は含みません (`Meltype.Core` の中だけ)。
テストは JIT で動くので、Mac・Linux の NativeAOT の Core の時間とは一致しません。前と後の比較には使えます。
Zenzai は `--perf` では測りません。下の `--zenzai-perf` で測ります。

## Zenzai (--zenzai-perf)

`--zenzai-perf [読みのファイル] [回数]` は、Zenzai が長い読みを 1 回で変換する時間を、読みごとの p50 / p95 と 1 文字あたりの時間の Markdown の表で出します。続けて、同じ読みを 1 文字ずつ伸ばして順に変換したとき (ライブ変換) の、打鍵ごとと最後の 5 打鍵の時間を出します。読みは既定で `src/Meltype.Core.DevTools/data/zenzai-perf-cases.txt`、回数は 5 回です。
`MELTYPE_ZENZAI_HELPER` (`meltype_zenzai_helper`)・`MELTYPE_ZENZAI_MODEL` (zenz の .gguf)・`MELTYPE_MOZC` が要ります。

```bash
MELTYPE_MOZC=/path/to/mozc_server MELTYPE_ZENZAI_HELPER=/path/to/meltype_zenzai_helper MELTYPE_ZENZAI_MODEL=/path/to/zenz.gguf \
  dotnet run -c Release --project src/Meltype.Core.DevTools -- --zenzai-perf
```

1 回で変換する時間は、毎回 `ZenzaiConverter` の控えを捨てて頼むので、Mozc の変換結果が下書きになります。時間には下書きを作る時間・推論・Mozc で答えを確かめる時間が入ります。ライブ変換は、前の打鍵の答えが下書きになります。
