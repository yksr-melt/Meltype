# プラグイン

JavaScript で書いたプラグインを入れると、変換したときの候補を足せます ([読みで出せる特別な候補](USAGE.md#読みで出せる特別な候補) を自分で作るものです)。Windows・Mac・Linux・TTY で使えます。Android では使えません。

## 入れ方

[データフォルダー](USAGE.md#データと学習) に `plugins` フォルダーを作り、`.js` のファイルを置きます。置く・書き換える・消すと、1 秒ほどで読み直します。外すときはファイルを消します。

プラグインは変換する読みを受け取り、ネットワークに送ることもできます ([使えるもの](#使えるもの))。入れるのは、中身を確かめたものか、信頼できる人が書いたものだけにしてください。

## 書き方

`convert(input)` という関数を書きます。変換するたびに呼ばれ、返した文字列が候補になります。

```js
// おみくじ と打って変換すると、運勢が候補に出る
function convert(input) {
  if (input.reading !== "おみくじ") return null;
  const fortunes = ["大吉", "中吉", "小吉", "吉", "末吉", "凶"];
  return [fortunes[Math.floor(Math.random() * fortunes.length)]];
}
```

- `input.reading` は変換する読み (`おみくじ`) です。打ったものの全体が日本語のときだけ呼ばれ、英語が混ざっていれば呼ばれません。
- 候補は文字列の配列で返します。候補が無ければ `null` を返します。候補は 100 個まで、1 つは 1〜1000 文字で、改行などの制御文字は使えません。
- 候補を返すと、読み全体を 1 つの文節にして、ふつうの候補の後ろに並べます。決まった読みのときだけ返し、それ以外は `null` を返してください。
- `async function convert(input)` にすると、`await` で答えを待てます。答えが遅くても変換は待たずに始まり、答えが届いたときに候補に足します。
- 選んだ候補は学習しません。
- 複数のプラグインを入れると、ファイル名の順に候補を並べます。

## 使えるもの

JavaScript に組み込みのもの (`Math`・`Date`・`JSON`・`RegExp`・`Promise` など) のほかに、次のものを使えます。

- `fetch(url, { method, headers, body })`: http・https の URL に問い合わせます。答えは `status`・`ok`・`headers.get(名前)`・`text()`・`json()` で読めます。問い合わせられるのはインターネットと同じ PC の中 (`localhost`・`127.0.0.1`) だけで、LAN (`192.168.x.x` など) には問い合わせられません。クッキーは送らず、プロキシは使いません。
- `localStorage`: `getItem`・`setItem`・`removeItem`・`clear`・`key`・`length` で文字列を保存します。プラグインごとに `plugins/storage/<ファイル名>.json` に保存し、Meltype を終えても残ります。キーと値を合わせて 500 万文字まで置けます。
- `console.log` (`info`・`warn`・`error`・`debug` も同じ): [ログ](#ログ) に書きます。
- グローバルの変数は、プラグインのファイルを書き換えるか Meltype を終えるまで残ります。前に変換した読みを覚えておけます。

```js
// てんき と打って変換すると、東京の今の気温が候補に出る (Open-Meteo の API に問い合わせる)
async function convert(input) {
  if (input.reading !== "てんき") return null;
  const response = await fetch("https://api.open-meteo.com/v1/forecast?latitude=35.68&longitude=139.76&current=temperature_2m");
  const data = await response.json();
  return [`東京 ${data.current.temperature_2m}℃`];
}
```

プラグインは Meltype とは別のプロセスで動くので、止まったり落ちたりしても入力は止まりません。ほかのプログラムを動かす・好きなファイルを読み書きする・消すことはできません (`require`・`process` などはありません)。

1 つのプラグインが 1 回の変換で 5 秒・メモリ 256MB を超えるか、再帰が深すぎると止めます。止まったプラグインの候補は出ず、ほかのプラグインとふつうの変換はそのまま動きます。

## ログ

文法の誤り・例外・止めた理由と、`console.log` で書いたもの (1 回の変換で 100 行まで) は、設定「ファイルにログを書く」を ON にすると `meltype.log` に書きます。例外の文と `console.log` で書いたものは読みを含むことがあるので、設定「ログに入力した文字を残す」が OFF なら文字数だけを書きます。
