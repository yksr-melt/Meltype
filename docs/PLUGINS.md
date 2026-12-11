# プラグイン

JavaScript で書いたプラグインを入れると、Meltype に機能を足せます。変換したときの候補を足す ([読みで出せる特別な候補](USAGE.md#読みで出せる特別な候補) を自分で作る) ほか、設定アプリで許可すると、打ったキーと確定する文字を変えられます (打った数を数えるゲーム・文字を崩して入れる遊び・決まったキーで文を入れる、など)。Windows・Mac・Linux・TTY で使えます。Android では使えません。

## 入れ方

[データフォルダー](USAGE.md#データと学習) に `plugins` フォルダーを作り、`.js` のファイルを置きます。設定アプリの「プラグイン」の「フォルダーを開く」でも開けます。置く・書き換える・消すと、1 秒ほどで読み直します。外すときはファイルを消します。

プラグインは変換する読みを受け取り、ネットワークに送ることもできます ([使えるもの](#使えるもの))。入れるのは、中身を確かめたものか、信頼できる人が書いたものだけにしてください。

### 許可と設定

打った文字をすべて読むプラグインと、LAN に問い合わせるプラグインは、設定アプリの「プラグイン」で許可したときだけ動きます。プラグインが求める許可と設定は、このページに出ます。許可はファイル名ごとに覚え、プラグインが新しい許可を求めたら、もう一度許可するまでその許可は使えません。

| 許可 | できること |
| --- | --- |
| `input` | 打った文字をすべて読み、キーと確定する文字を変える ([onKey](#onkeyinput)・[onCommit](#oncommitinput)) |
| `lan` | LAN (ルーター・NAS など) に問い合わせる ([fetch](#使えるもの)) |

`input` のあるプラグインも、パスワード欄・シークレットウィンドウなど学習しない入力欄と、一時停止中は呼ばれません。

## 書き方

プラグインは、次の関数のうち使うものを書いたファイルです。どれも `async function` にすると `await` で答えを待てます。

| 関数 | 呼ばれるとき | 許可 |
| --- | --- | --- |
| [convert(input)](#convertinput) | 変換したとき | 要らない |
| [onKey(input)](#onkeyinput) | キーを押したとき | `input` |
| [onCommit(input)](#oncommitinput) | 文字を確定するとき | `input` |

### 説明

ファイルの先頭に `/* meltype { ... } */` のコメントで、名前・求める許可・設定を JSON で書きます。`convert` だけを使うプラグインには要りません。

```js
/* meltype {
  "name": "タイピングゲーム",
  "description": "打った文字を数えて、変換中の表示に出します",
  "permissions": ["input"],
  "keys": ["Ctrl+Shift+G"],
  "settings": [
    { "key": "goal", "label": "目標の文字数", "type": "number", "default": 100 },
    { "key": "sound", "label": "目標で知らせる", "type": "boolean", "default": true }
  ]
} */
```

- `permissions`: 求める許可 (`input`・`lan`)。
- `keys`: 変換していないときも `onKey` で受け取るキー。書き方は設定の切り替えキーと同じです (`Ctrl+K`・`Alt+F1` など)。変換していないとき、ほかのキーは Meltype が使うものだけが届きます。`keys` に書いたキーには `null` を返さずに、何か動きを返してください (`null` を返すと、アプリに届かないことがあります)。
- `settings`: 設定アプリの「プラグイン」に出す設定。`type` は `boolean` (ON / OFF)・`number` (数)・`text` (文字)・`choice` (`choices` の文字列から選ぶ) です。値は `meltype.settings.<key>` で読めます。設定を変えると、プラグインを読み直します。

### convert(input)

変換するたびに呼ばれ、返した文字列が候補になります。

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
- `async` の `convert` の答えが遅くても、変換は待たずに始まり、答えが届いたときに候補に足します。
- 選んだ候補は学習しません。
- 複数のプラグインを入れると、ファイル名の順に候補を並べます。

### onKey(input)

キーを押すたびに呼ばれます。返したもので、そのキーの動きを変えます。

- `input.key`: 入る文字 (`a`・`A`・`!`) か、キーの名前 (`Enter`・`Backspace`・`Tab`・`Escape`・`Delete`・`ArrowLeft`・`Home`・`F1` など)。Space は `" "` です。Ctrl などと一緒に押したら、英字は小文字 (`Ctrl+Shift+G` なら `g`)。
- `input.shift`・`input.ctrl`・`input.alt`・`input.meta` (Windows キー・Command): 一緒に押した修飾キー。
- `input.composing`: 変換中の文字 (変換していなければ空)。

| 返すもの | 動き |
| --- | --- |
| `null` | ふつうに打つ |
| `false` | キーを捨てる (何も起こらない) |
| `{ keys: "文字" }` | キーの代わりに、この文字を 1 文字ずつ打ったことにする (ローマ字なら変換中の文字になる) |
| `{ insert: "文字" }` | 変換中の文字を確定してから、この文字を入れる |

```js
/* meltype { "name": "ふにゃふにゃ", "permissions": ["input"] } */
// a を打つと ふにゃ になる
function onKey(input) {
  if (input.key === "a" && !input.ctrl) return { keys: "funya" };
  return null;
}
```

- 複数のプラグインが `onKey` を書いていたら、どのプラグインにもキーを渡し、ファイル名の順で最初に `null` 以外を返したプラグインの動きにします。
- `keys` は 100 文字まで、`insert` は 1 万文字までです。
- 修飾キーだけの押下は渡しません。

### onCommit(input)

文字を確定するときに呼ばれます。`input.text` は確定する文字です。返した文字列を代わりに確定します。`null` を返すと、そのまま確定します。

```js
/* meltype {
  "permissions": ["input"],
  "settings": [{ "key": "suffix", "label": "語尾", "type": "text", "default": "にゃ" }]
} */
// 確定するたびに語尾を付ける
function onCommit(input) {
  return input.text + meltype.settings.suffix;
}
```

- 複数のプラグインが `onCommit` を書いていたら、ファイル名の順に呼び、前のプラグインが返した文字を次のプラグインに渡します。
- 確定した後に Meltype が確定し直す文字 (変換し直したときなど) と、括弧の組のようにキャレットを中に戻す確定には呼ばれません。
- 学習するのは、書き換える前の文字です。

### キーの処理で呼ぶ関数の速さ

`onKey`・`onCommit` は、打つたびに答えを待つので、すぐに (数ミリ秒で) 返してください。答えを 0.05 秒待っても返さなければ、そのキーはふつうに打ちます。前の呼び出しを動かしている (`convert` で `fetch` を待っているなど) プラグインは、そのキーでは呼びません。

## 使えるもの

JavaScript に組み込みのもの (`Math`・`Date`・`JSON`・`RegExp`・`Promise` など) のほかに、次のものを使えます。

- `meltype.settings`: [設定](#説明) の値。設定アプリで変えていない設定は `default` の値です。
- `meltype.hint`: 文字列を入れると、変換中の表示の案内の行の先頭に出ます (スコアなど)。`null` で消えます。関数を返した後に読むので、どの関数の中で変えても出ます。
- `fetch(url, { method, headers, body })`: http・https の URL に問い合わせます。答えは `status`・`ok`・`headers.get(名前)`・`text()`・`json()` で読めます。問い合わせられるのはインターネットと同じ PC の中 (`localhost`・`127.0.0.1`) で、LAN (`192.168.x.x` など) には許可 `lan` があるときだけ問い合わせられます。クッキーは送らず、プロキシは使いません。
- `localStorage`: `getItem`・`setItem`・`removeItem`・`clear`・`key`・`length` で文字列を保存します。プラグインごとに `plugins/storage/<ファイル名>.json` に保存し、Meltype を終えても残ります。キーと値を合わせて 500 万文字まで置けます。
- `console.log` (`info`・`warn`・`error`・`debug` も同じ): [ログ](#ログ) に書きます。
- グローバルの変数は、プラグインのファイル・許可・設定を変えるか Meltype を終えるまで残ります。前に変換した読みや、打った数を覚えておけます。

```js
// てんき と打って変換すると、東京の今の気温が候補に出る (Open-Meteo の API に問い合わせる)
async function convert(input) {
  if (input.reading !== "てんき") return null;
  const response = await fetch("https://api.open-meteo.com/v1/forecast?latitude=35.68&longitude=139.76&current=temperature_2m");
  const data = await response.json();
  return [`東京 ${data.current.temperature_2m}℃`];
}
```

プラグインは Meltype とは別のプロセスで動くので、止まったり落ちたりしても入力は止まりません。プラグインごとに別に動くので、1 つのプラグインが `fetch` を待っている間も、ほかのプラグインは呼ばれます。ほかのプログラムを動かす・好きなファイルを読み書きする・消す・許可を変えることはできません (`require`・`process` などはありません)。

1 つのプラグインが 1 回の呼び出しで 5 秒・メモリ 256MB を超えるか、再帰が深すぎると止めます。止まったプラグインの答えは使わず、ほかのプラグインとふつうの入力はそのまま動きます。

## ログ

文法の誤り・説明の誤り・例外・止めた理由と、`console.log` で書いたもの (1 回の呼び出しで 100 行まで) は、設定「ファイルにログを書く」を ON にすると `meltype.log` に書きます。例外の文と `console.log` で書いたものは打った文字を含むことがあるので、設定「ログに入力した文字を残す」が OFF なら文字数だけを書きます。説明の誤りは、設定アプリの「プラグイン」にも出ます。
