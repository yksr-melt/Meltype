# サードパーティー通知

Meltype のソースコード (このリポジトリ) には、次のものを除いて他者の著作物は含まれていません。

- かな配列 (月配列 U9・花配列・NICOLA・中指NICOLA・TRON 配列) の表 (`dictionaries/tables/kana-layouts.txt` のうち月配列 2-263 式を除く部分) と、ローマ字の表の AZIK (`dictionaries/tables/romaji-azik.txt`): [benizara](https://github.com/k-ayaki/benizara) の配列定義ファイルから取りました。MIT License (Copyright (c) 2018 綾木健一郎)

## 配布用パッケージに同梱しているもの

| 部品 | ライセンス | 同梱先 |
| --- | --- | --- |
| .NET ランタイム (Microsoft.NETCore.App, Microsoft.WindowsDesktop.App) | MIT License | `app\dotnet\` (ライセンス: `app\dotnet\LICENSE.txt`、同梱部品の通知: `app\dotnet\ThirdPartyNotices.txt`) |
| Microsoft Visual C++ のランタイム (`msvcp140.dll`・`vcruntime140.dll` など、Mozc (mozc_server) と llama-server が使うもの。一覧は `app\mozc\VC-RUNTIME.txt`・`app\zenzai\VC-RUNTIME.txt`) | Microsoft Visual Studio ソフトウェア ライセンス条項の「再頒布可能コード」(Visual Studio の VC\Redist にあり、REDIST の一覧に載っているファイル。変えずにアプリと一緒に配ることが認められている) | `app\mozc\`・`app\zenzai\` |
| [Mozc](https://github.com/google/mozc) の変換エンジンと辞書 (`mozc_server.exe`。Meltype のプロファイルと IPC を使うパッチ `native/mozc/mozc.patch` を当ててビルドしたもの) | Mozc: BSD-3-Clause (Copyright Google Inc.)。辞書: IPAdic (NAIST)・ICOT・沖縄辞書 のライセンス。組み込みのライブラリ: Abseil (Apache-2.0)・Protocol Buffers (BSD-3-Clause)・Japanese Usage Dictionary など | `app\mozc\` (ライセンス: `app\mozc\MOZC-LICENSE.txt`、辞書とライブラリの全文: `app\mozc\MOZC-CREDITS.html`。Qt は使っていない) |
| [Protocol Buffers の C# ライブラリ](https://github.com/protocolbuffers/protobuf) (Google.Protobuf) と、Mozc の命令の定義・品詞の表 (`native/mozc/src`) から生成したコード (Mozc とやり取りするため) | BSD-3-Clause (Copyright Google Inc.) | `app\` (`Google.Protobuf.dll`。生成したコードは `Meltype.Core.dll` に組み込まれる) |
| [System.IO.Hashing](https://github.com/dotnet/runtime/tree/main/src/libraries/System.IO.Hashing) (xxHash を含む) | MIT License (Copyright (c) .NET Foundation and Contributors)。xxHash: BSD-2-Clause (Copyright (C) 2012-2021 Yann Collet) | `app\System.IO.Hashing.dll` |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) の `llama-server.exe` と DLL (CPU 版。Zenzai に使う。版とハッシュは `native/zenzai/Get-Zenzai.ps1` で固定。横に置く Visual C++ のランタイムの一覧は `app\zenzai\VC-RUNTIME.txt`) | MIT License (Copyright The ggml authors)。組み込みの LLVM OpenMP (`libomp.dll`): Apache-2.0 WITH LLVM-exception | `app\zenzai\` (ライセンス: `app\zenzai\LICENSE-llama.cpp.txt`・`LICENSE-LLVM-OpenMP`、`app\zenzai\ZENZAI-NOTICE.txt`) |
| [zenz-v3.2-small](https://huggingface.co/Miwa-Keita/zenz-v3.2-small-gguf) (Zenzai のかな漢字変換モデル。`zenz-v3.2-small-Q5_K_M.gguf`) | Apache License 2.0 (Miwa-Keita) | `app\zenzai\` (ライセンス: `app\zenzai\LICENSE-zenz.txt`) |
| 設定アプリの UI ライブラリ: [Avalonia](https://github.com/AvaloniaUI/Avalonia) (DataGrid・ColorPicker を含む)・[FluentAvaloniaUI](https://github.com/amwx/FluentAvalonia)・[SkiaSharp・HarfBuzzSharp](https://github.com/mono/SkiaSharp) | MIT License (Avalonia: Copyright The AvaloniaUI Project。FluentAvaloniaUI: Copyright amwx。SkiaSharp・HarfBuzzSharp: Copyright Microsoft Corporation) | `app\` (`MeltypeSettings.exe` に組み込まれる。SkiaSharp・HarfBuzzSharp のネイティブライブラリは横の DLL) |
| [Zen Maru Gothic](https://github.com/googlefonts/zen-marugothic) (インストーラーの画面の文字。Medium と Bold) | SIL Open Font License 1.1 (Copyright 2021 The Zen Maru Gothic Project Authors) | `app\` (`MeltypeSettings.exe` に組み込まれる。ライセンス: `app\ZenMaruGothic-OFL.txt`) |
| Meltype IME の impl に組み込む Rust のライブラリ: Rust の標準ライブラリ・[windows-rs](https://github.com/microsoft/windows-rs) (windows・windows-core など)・[serde](https://github.com/serde-rs/serde)・[serde_json](https://github.com/serde-rs/json)・itoa・memchr・zmij (版は `native/tip/impl/Cargo.lock` で固定) | MIT License か Apache License 2.0 (memchr は MIT License か Unlicense、zmij は MIT License) | `app\tip\` (`MeltypeTipImpl.dll` に組み込まれる) |

ポータブル版も通常版と同じフォルダー構成で配布します。アプリと .NET ランタイムに関するライセンス・第三者通知、および Mozc をビルドに含める場合のライセンス・辞書クレジットは、各配布物に同梱します。Mozc (mozc_server) と llama-server の横に置く VC ランタイム DLL は元のバイナリを変更せずに置き、対象ファイルの一覧をそれぞれの `VC-RUNTIME.txt` に記載します。

## Mac 版 (mac/) に同梱するもの

| 部品 | ライセンス | 使い方 |
| --- | --- | --- |
| .NET ランタイム (NativeAOT) | MIT License | libMeltypeNative.dylib に組み込まれる |
| [Mozc](https://github.com/google/mozc) の変換エンジンと辞書 (`mozc_server`。Windows 版と同じソース) | Windows 版と同じ | `Meltype.app/Contents/Resources/mozc/` (ライセンス: `MOZC-LICENSE.txt`、辞書とライブラリの全文: `MOZC-CREDITS.html`) |
| [Protocol Buffers の C# ライブラリ](https://github.com/protocolbuffers/protobuf) (Google.Protobuf) と、Mozc の命令の定義・品詞の表 (`native/mozc/src`) から生成したコード (Mozc とやり取りするため) | BSD-3-Clause (Copyright Google Inc.) | libMeltypeNative.dylib に組み込まれる |
| [System.IO.Hashing](https://github.com/dotnet/runtime/tree/main/src/libraries/System.IO.Hashing) (xxHash を含む) | MIT License (Copyright (c) .NET Foundation and Contributors)。xxHash: BSD-2-Clause (Copyright (C) 2012-2021 Yann Collet) | libMeltypeNative.dylib に組み込まれる |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) の `llama-server` と dylib (Zenzai に使う。版とハッシュは `native/zenzai/zenzai.env` で固定) | MIT License (Copyright The ggml authors) | `Meltype.app/Contents/Resources/zenzai/` (ライセンス: `LICENSE-llama.cpp.txt`) |
| [zenz-v3.2-small](https://huggingface.co/Miwa-Keita/zenz-v3.2-small-gguf) (Zenzai のモデル) | Apache License 2.0 (Miwa-Keita) | `Meltype.app/Contents/Resources/zenzai/` (ライセンス: `LICENSE-zenz.txt`) |
| 設定アプリの UI ライブラリ: [Avalonia](https://github.com/AvaloniaUI/Avalonia) (DataGrid・ColorPicker を含む)・[FluentAvaloniaUI](https://github.com/amwx/FluentAvalonia)・[SkiaSharp・HarfBuzzSharp](https://github.com/mono/SkiaSharp) | MIT License (Avalonia: Copyright The AvaloniaUI Project。FluentAvaloniaUI: Copyright amwx。SkiaSharp・HarfBuzzSharp: Copyright Microsoft Corporation) | `Meltype Settings.app/Contents/MacOS/` (`MeltypeSettings` に組み込まれる。SkiaSharp・HarfBuzzSharp のネイティブライブラリは横の dylib) |

## Linux 版 (linux/) に同梱するもの

| 部品 | ライセンス | 使い方 |
| --- | --- | --- |
| .NET ランタイム (NativeAOT) | MIT License | libMeltypeNative.so に組み込まれる |
| [Mozc](https://github.com/google/mozc) の変換エンジンと辞書 (`mozc_server`。Windows 版と同じソース) | Windows 版と同じ | `/opt/meltype/mozc/` (ライセンス: `MOZC-LICENSE.txt`、辞書とライブラリの全文: `MOZC-CREDITS.html`) |
| [Protocol Buffers の C# ライブラリ](https://github.com/protocolbuffers/protobuf) (Google.Protobuf) と、Mozc の命令の定義・品詞の表 (`native/mozc/src`) から生成したコード (Mozc とやり取りするため) | BSD-3-Clause (Copyright Google Inc.) | libMeltypeNative.so に組み込まれる |
| [System.IO.Hashing](https://github.com/dotnet/runtime/tree/main/src/libraries/System.IO.Hashing) (xxHash を含む) | MIT License (Copyright (c) .NET Foundation and Contributors)。xxHash: BSD-2-Clause (Copyright (C) 2012-2021 Yann Collet) | libMeltypeNative.so に組み込まれる |
| [llama.cpp](https://github.com/ggml-org/llama.cpp) の `llama-server` と共有ライブラリ (CPU 版。Zenzai に使う。`native/zenzai/zenzai.env` で固定した版のソースからビルド) | MIT License (Copyright The ggml authors) | `/opt/meltype/zenzai/` (ライセンス: `LICENSE-llama.cpp.txt`) |
| [zenz-v3.2-small](https://huggingface.co/Miwa-Keita/zenz-v3.2-small-gguf) (Zenzai のモデル) | Apache License 2.0 (Miwa-Keita) | `/opt/meltype/zenzai/` (ライセンス: `LICENSE-zenz.txt`) |
| 設定アプリの UI ライブラリ: [Avalonia](https://github.com/AvaloniaUI/Avalonia) (DataGrid・ColorPicker を含む)・[FluentAvaloniaUI](https://github.com/amwx/FluentAvalonia)・[SkiaSharp・HarfBuzzSharp](https://github.com/mono/SkiaSharp) | MIT License (Avalonia: Copyright The AvaloniaUI Project。FluentAvaloniaUI: Copyright amwx。SkiaSharp・HarfBuzzSharp: Copyright Microsoft Corporation) | `/opt/meltype/` (`meltype-settings` に組み込まれる。SkiaSharp・HarfBuzzSharp のネイティブライブラリは `libSkiaSharp.so`・`libHarfBuzzSharp.so`) |

## 実行時に使う Windows の機能 (同梱しない)

次は Windows に標準で入っているものを実行時に呼び出すだけで、Meltype には含まれません。

- UI Automation、IMM32、Text Services Framework

## 辞書

### 英訳の候補 (dictionaries/tables/translations.txt)

[JMdict](https://www.edrdg.org/wiki/index.php/JMdict-EDICT_Dictionary_Project) (Japanese-Multilingual Dictionary) の英語版から、よく使う語 (ichi1・news1・spec1・spec2・gai1 の印が付いた語) の書き方・品詞・英訳の一部を `tools/make-translations.ts` で取り出して作りました。

- 著作権: Electronic Dictionary Research and Development Group (EDRDG)
- ライセンス: [Creative Commons Attribution-ShareAlike 4.0 International (CC BY-SA 4.0)](https://creativecommons.org/licenses/by-sa/4.0/)。EDRDG のライセンスの説明: https://www.edrdg.org/edrdg/licence.html
- この派生データ (dictionaries/tables/translations.txt) も CC BY-SA 4.0 です。Meltype のプログラム本体は GPL-3.0-or-later です。

### 読みの一覧 (dictionaries/tables/readings.txt)

英語と日本語の区切りで、ローマ字の読みがよく使う語になるかを調べるのに使います。JMdict のよく使う語 (同じ印) の読みと活用の種類を `tools/make-readings.ts` で取り出して作りました。著作権・ライセンスは英訳の候補と同じ (EDRDG、CC BY-SA 4.0) で、この派生データも CC BY-SA 4.0 です。

### よく使う語でない語の読みの一覧 (dictionaries/tables/readings-rare.txt)

日本語と英語の区切りを決めるときに、日本語の語として読むのに使います。JMdict のよく使う語の印が無い語の、ひらがなで 3 文字以上の読み (3〜4 文字は古語・廃語などを除く) と活用の種類を `tools/make-readings.ts` で取り出して作りました。著作権・ライセンスは英訳の候補と同じ (EDRDG、CC BY-SA 4.0) で、この派生データも CC BY-SA 4.0 です。

### カタカナで書く語の読みの一覧 (dictionaries/tables/katakana.txt)

日英の区切りで、よく使う語の読みに無いカタカナ語 (ホスティング) を日本語の語として読むのに使います。JMdict のカタカナだけの読みを `tools/make-katakana.ts` で取り出して作りました。著作権・ライセンスは英訳の候補と同じ (EDRDG、CC BY-SA 4.0) で、この派生データも CC BY-SA 4.0 です。

### 英字で書く語の候補 (dictionaries/words/loanwords.txt)

リナックス → Linux のように、カタカナで打った語の候補に英字の書き方を出すのに使います。JMdict の英字で書く語 (Ｌｉｎｕｘ、ＧＨＱ) の書き方とカタカナの読みを `tools/make-loanwords.ts` で取り出して作りました。著作権・ライセンスは英訳の候補と同じ (EDRDG、CC BY-SA 4.0) で、この派生データも CC BY-SA 4.0 です。

### 英単語のカタカナ表記 (dictionaries/tables/katakana-spellings.txt)

export → エクスポート のように、英語として打った語の変換の候補にカタカナ表記を出すのに使います。JMdict のカタカナ語の英訳から括弧の説明を外し、よく使う英単語 1 語になるものを `tools/make-katakana-spellings.ts` で取り出して作りました。英訳が一致しただけの別語を減らすため、[CMUdict](https://github.com/cmusphinx/cmudict) の発音とカタカナの子音の並びが一致する組だけを残しています。CMUdict は生成時の照合にだけ使い、実行時には使いません。著作権・ライセンスは英訳の候補と同じ (EDRDG、CC BY-SA 4.0) で、この派生データも CC BY-SA 4.0 です。

CMUdict の LICENSE の全文:

```
Copyright (C) 1993-2015 Carnegie Mellon University. All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions
are met:

1. Redistributions of source code must retain the above copyright
   notice, this list of conditions and the following disclaimer.
   The contents of this file are deemed to be source code.

2. Redistributions in binary form must reproduce the above copyright
   notice, this list of conditions and the following disclaimer in
   the documentation and/or other materials provided with the
   distribution.

This work was supported in part by funding from the Defense Advanced
Research Projects Agency, the Office of Naval Research and the National
Science Foundation of the United States of America, and by member
companies of the Carnegie Mellon Sphinx Speech Consortium. We acknowledge
the contributions of many volunteers to the expansion and improvement of
this dictionary.

THIS SOFTWARE IS PROVIDED BY CARNEGIE MELLON UNIVERSITY ``AS IS'' AND
ANY EXPRESSED OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO,
THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR
PURPOSE ARE DISCLAIMED.  IN NO EVENT SHALL CARNEGIE MELLON UNIVERSITY
NOR ITS EMPLOYEES BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.
```

### 候補の意味 (dictionaries/tables/meanings.txt)

変換中に候補で止まったとき、その候補の日本語の意味を出すのに使います。[ウィクショナリー日本語版](https://ja.wiktionary.org/) の記事から [kaikki.org](https://kaikki.org/jawiktionary/) (wiktextract、Tatu Ylonen) が取り出したデータを元に、英訳の候補と同じよく使う語の意味の最初の文を `tools/make-meanings.ts` で取り出して作りました (長い文は途中で切っています)。

- 著作権: ウィクショナリーの執筆者 (各記事の履歴を参照)
- ライセンス: [Creative Commons Attribution-ShareAlike 4.0 International (CC BY-SA 4.0)](https://creativecommons.org/licenses/by-sa/4.0/)
- この派生データ (dictionaries/tables/meanings.txt) も CC BY-SA 4.0 です。

### よく使う英単語 (dictionaries/tables/english-words.txt)

全 OS で英単語を知るのに使います。[SCOWL](http://wordlist.aspell.net/) (Spell Checker Oriented Word Lists、2020.12.07) の大きさ 80 までの english / american の語のうち、小文字の英字だけの語を `tools/make-english-words.ts` で取り出して作りました (大きさ 40 からは一部の語だけ)。SCOWL の Copyright ファイルの全文:

```
The collective work is Copyright 2000-2018 by Kevin Atkinson as well
as any of the copyrights mentioned below:

  Copyright 2000-2018 by Kevin Atkinson

  Permission to use, copy, modify, distribute and sell these word
  lists, the associated scripts, the output created from the scripts,
  and its documentation for any purpose is hereby granted without fee,
  provided that the above copyright notice appears in all copies and
  that both that copyright notice and this permission notice appear in
  supporting documentation. Kevin Atkinson makes no representations
  about the suitability of this array for any purpose. It is provided
  "as is" without express or implied warranty.

Alan Beale <biljir@pobox.com> also deserves special credit as he has,
in addition to providing the 12Dicts package and being a major
contributor to the ENABLE word list, given me an incredible amount of
feedback and created a number of special lists (those found in the
Supplement) in order to help improve the overall quality of SCOWL.

The 10 level includes the 1000 most common English words (according to
the Moby (TM) Words II [MWords] package), a subset of the 1000 most
common words on the Internet (again, according to Moby Words II), and
frequently class 16 from Brian Kelk's "UK English Wordlist
with Frequency Classification".

The MWords package was explicitly placed in the public domain:

    The Moby lexicon project is complete and has
    been place into the public domain. Use, sell,
    rework, excerpt and use in any way on any platform.

    Placing this material on internal or public servers is
    also encouraged. The compiler is not aware of any
    export restrictions so freely distribute world-wide.

    You can verify the public domain status by contacting

    Grady Ward
    3449 Martha Ct.
    Arcata, CA  95521-4884

    grady@netcom.com
    grady@northcoast.com

The "UK English Wordlist With Frequency Classification" is also in the
Public Domain:

  Date: Sat, 08 Jul 2000 20:27:21 +0100
  From: Brian Kelk <Brian.Kelk@cl.cam.ac.uk>

  > I was wondering what the copyright status of your "UK English
  > Wordlist With Frequency Classification" word list as it seems to
  > be lacking any copyright notice.

  There were many many sources in total, but any text marked
  "copyright" was avoided. Locally-written documentation was one
  source. An earlier version of the list resided in a filespace called
  PUBLIC on the University mainframe, because it was considered public
  domain.

  Date: Tue, 11 Jul 2000 19:31:34 +0100

  > So are you saying your word list is also in the public domain?

  That is the intention.

The 20 level includes frequency classes 7-15 from Brian's word list.

The 35 level includes frequency classes 2-6 and words appearing in at
least 11 of 12 dictionaries as indicated in the 12Dicts package.  All
words from the 12Dicts package have had likely inflections added via
my inflection database.

The 12Dicts package and Supplement is in the Public Domain.

The WordNet database, which was used in the creation of the
Inflections database, is under the following copyright:

  This software and database is being provided to you, the LICENSEE,
  by Princeton University under the following license.  By obtaining,
  using and/or copying this software and database, you agree that you
  have read, understood, and will comply with these terms and
  conditions.:

  Permission to use, copy, modify and distribute this software and
  database and its documentation for any purpose and without fee or
  royalty is hereby granted, provided that you agree to comply with
  the following copyright notice and statements, including the
  disclaimer, and that the same appear on ALL copies of the software,
  database and documentation, including modifications that you make
  for internal use or for distribution.

  WordNet 1.6 Copyright 1997 by Princeton University.  All rights
  reserved.

  THIS SOFTWARE AND DATABASE IS PROVIDED "AS IS" AND PRINCETON
  UNIVERSITY MAKES NO REPRESENTATIONS OR WARRANTIES, EXPRESS OR
  IMPLIED.  BY WAY OF EXAMPLE, BUT NOT LIMITATION, PRINCETON
  UNIVERSITY MAKES NO REPRESENTATIONS OR WARRANTIES OF MERCHANT-
  ABILITY OR FITNESS FOR ANY PARTICULAR PURPOSE OR THAT THE USE OF THE
  LICENSED SOFTWARE, DATABASE OR DOCUMENTATION WILL NOT INFRINGE ANY
  THIRD PARTY PATENTS, COPYRIGHTS, TRADEMARKS OR OTHER RIGHTS.

  The name of Princeton University or Princeton may not be used in
  advertising or publicity pertaining to distribution of the software
  and/or database.  Title to copyright in this software, database and
  any associated documentation shall at all times remain with
  Princeton University and LICENSEE agrees to preserve same.

The 40 level includes words from Alan's 3esl list found in version 4.0
of his 12dicts package.  Like his other stuff the 3esl list is also in the
public domain.

The 50 level includes Brian's frequency class 1, words appearing
in at least 5 of 12 of the dictionaries as indicated in the 12Dicts
package, and uppercase words in at least 4 of the previous 12
dictionaries.  A decent number of proper names is also included: The
top 1000 male, female, and Last names from the 1990 Census report; a
list of names sent to me by Alan Beale; and a few names that I added
myself.  Finally a small list of abbreviations not commonly found in
other word lists is included.

The name files form the Census report is a government document which I
don't think can be copyrighted.

The file special-jargon.50 uses common.lst and word.lst from the
"Unofficial Jargon File Word Lists" which is derived from "The Jargon
File".  All of which is in the Public Domain.  This file also contain
a few extra UNIX terms which are found in the file "unix-terms" in the
special/ directory.

The 55 level includes words from Alan's 2of4brif list found in version
4.0 of his 12dicts package.  Like his other stuff the 2of4brif is also
in the public domain.

The 60 level includes all words appearing in at least 2 of the 12
dictionaries as indicated by the 12Dicts package.

The 70 level includes Brian's frequency class 0 and the 74,550 common
dictionary words from the MWords package.  The common dictionary words,
like those from the 12Dicts package, have had all likely inflections
added.  The 70 level also included the 5desk list from version 4.0 of
the 12Dics package which is in the public domain.

The 80 level includes the ENABLE word list, all the lists in the
ENABLE supplement package (except for ABLE), the "UK Advanced Cryptics
Dictionary" (UKACD), the list of signature words from the YAWL package,
and the 10,196 places list from the MWords package.

The ENABLE package, mainted by M\Cooper <thegrendel@theriver.com>,
is in the Public Domain:

  The ENABLE master word list, WORD.LST, is herewith formally released
  into the Public Domain. Anyone is free to use it or distribute it in
  any manner they see fit. No fee or registration is required for its
  use nor are "contributions" solicited (if you feel you absolutely
  must contribute something for your own peace of mind, the authors of
  the ENABLE list ask that you make a donation on their behalf to your
  favorite charity). This word list is our gift to the Scrabble
  community, as an alternate to "official" word lists. Game designers
  may feel free to incorporate the WORD.LST into their games. Please
  mention the source and credit us as originators of the list. Note
  that if you, as a game designer, use the WORD.LST in your product,
  you may still copyright and protect your product, but you may *not*
  legally copyright or in any way restrict redistribution of the
  WORD.LST portion of your product. This *may* under law restrict your
  rights to restrict your users' rights, but that is only fair.

UKACD, by J Ross Beresford <ross@bryson.demon.co.uk>, is under the
following copyright:

  Copyright (c) J Ross Beresford 1993-1999. All Rights Reserved.

  The following restriction is placed on the use of this publication:
  if The UK Advanced Cryptics Dictionary is used in a software package
  or redistributed in any form, the copyright notice must be
  prominently displayed and the text of this document must be included
  verbatim.

  There are no other restrictions: I would like to see the list
  distributed as widely as possible.

The 95 level includes the 354,984 single words, 256,772 compound
words, 4,946 female names and the 3,897 male names, and 21,986 names
from the MWords package, ABLE.LST from the ENABLE Supplement, and some
additional words found in my part-of-speech database that were not
found anywhere else.

Accent information was taken from UKACD.

The VarCon package was used to create the American, British, Canadian,
and Australian word list.  It is under the following copyright:

  Copyright 2000-2016 by Kevin Atkinson

  Permission to use, copy, modify, distribute and sell this array, the
  associated software, and its documentation for any purpose is hereby
  granted without fee, provided that the above copyright notice appears
  in all copies and that both that copyright notice and this permission
  notice appear in supporting documentation. Kevin Atkinson makes no
  representations about the suitability of this array for any
  purpose. It is provided "as is" without express or implied warranty.

  Copyright 2016 by Benjamin Titze

  Permission to use, copy, modify, distribute and sell this array, the
  associated software, and its documentation for any purpose is hereby
  granted without fee, provided that the above copyright notice appears
  in all copies and that both that copyright notice and this permission
  notice appear in supporting documentation. Benjamin Titze makes no
  representations about the suitability of this array for any
  purpose. It is provided "as is" without express or implied warranty.

  Since the original words lists come from the Ispell distribution:

  Copyright 1993, Geoff Kuenning, Granada Hills, CA
  All rights reserved.

  Redistribution and use in source and binary forms, with or without
  modification, are permitted provided that the following conditions
  are met:

  1. Redistributions of source code must retain the above copyright
     notice, this list of conditions and the following disclaimer.
  2. Redistributions in binary form must reproduce the above copyright
     notice, this list of conditions and the following disclaimer in the
     documentation and/or other materials provided with the distribution.
  3. All modifications to the source code must be clearly marked as
     such.  Binary redistributions based on modified source code
     must be clearly marked as modified versions in the documentation
     and/or other materials provided with the distribution.
  (clause 4 removed with permission from Geoff Kuenning)
  5. The name of Geoff Kuenning may not be used to endorse or promote
     products derived from this software without specific prior
     written permission.

  THIS SOFTWARE IS PROVIDED BY GEOFF KUENNING AND CONTRIBUTORS ``AS IS'' AND
  ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
  IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
  ARE DISCLAIMED.  IN NO EVENT SHALL GEOFF KUENNING OR CONTRIBUTORS BE LIABLE
  FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR CONSEQUENTIAL
  DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS
  OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS INTERRUPTION)
  HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT
  LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY
  OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF
  SUCH DAMAGE.
```

### 絵文字の辞書 (dictionaries/words/emoji-cldr.txt)

Unicode CLDR の絵文字の日本語の名前・キーワード (common/annotations/ja.xml, common/annotationsDerived/ja.xml) から、読みを付けて作りました。Unicode License v3 (SPDX: Unicode-3.0) です。

```
UNICODE LICENSE V3

COPYRIGHT AND PERMISSION NOTICE

Copyright © 1991-2026 Unicode, Inc.

NOTICE TO USER: Carefully read the following legal agreement. BY
DOWNLOADING, INSTALLING, COPYING OR OTHERWISE USING DATA FILES, AND/OR
SOFTWARE, YOU UNEQUIVOCALLY ACCEPT, AND AGREE TO BE BOUND BY, ALL OF THE
TERMS AND CONDITIONS OF THIS AGREEMENT. IF YOU DO NOT AGREE, DO NOT
DOWNLOAD, INSTALL, COPY, DISTRIBUTE OR USE THE DATA FILES OR SOFTWARE.

Permission is hereby granted, free of charge, to any person obtaining a
copy of data files and any associated documentation (the "Data Files") or
software and any associated documentation (the "Software") to deal in the
Data Files or Software without restriction, including without limitation
the rights to use, copy, modify, merge, publish, distribute, and/or sell
copies of the Data Files or Software, and to permit persons to whom the
Data Files or Software are furnished to do so, provided that either (a)
this copyright and permission notice appear with all copies of the Data
Files or Software, or (b) this copyright and permission notice appear in
associated Documentation.

THE DATA FILES AND SOFTWARE ARE PROVIDED "AS IS", WITHOUT WARRANTY OF ANY
KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF
MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT OF
THIRD PARTY RIGHTS.

IN NO EVENT SHALL THE COPYRIGHT HOLDER OR HOLDERS INCLUDED IN THIS NOTICE
BE LIABLE FOR ANY CLAIM, OR ANY SPECIAL INDIRECT OR CONSEQUENTIAL DAMAGES,
OR ANY DAMAGES WHATSOEVER RESULTING FROM LOSS OF USE, DATA OR PROFITS,
WHETHER IN AN ACTION OF CONTRACT, NEGLIGENCE OR OTHER TORTIOUS ACTION,
ARISING OUT OF OR IN CONNECTION WITH THE USE OR PERFORMANCE OF THE DATA
FILES OR SOFTWARE.

Except as contained in this notice, the name of a copyright holder shall
not be used in advertising or otherwise to promote the sale, use or other
dealings in these Data Files or Software without prior written
authorization of the copyright holder.

SPDX-License-Identifier: Unicode-3.0
```

### 通貨の換算に使うレート (dictionaries/tables/exchange-rates.txt)

欧州中央銀行 (European Central Bank) が公開している参照レート (https://www.ecb.europa.eu/stats/eurofxref/eurofxref-daily.xml) を、`tools/make-exchange-rates.ts` で取り出して作りました。ECB のウェブサイトの情報は、正確に載せ、ECB を出典として書けば自由に使えます (https://www.ecb.europa.eu/home/disclaimer/html/index.en.html の「Copyright」)。値は変えずに載せています。

- 出典: European Central Bank

### 漢字の構成要素 (dictionaries/tables/kanji-parts.txt)

部首の呼び名から漢字を探すのに使います。[KRADFILE](https://www.edrdg.org/krad/kradinf.html) (漢字の構成要素) と [KANJIDIC2](https://www.edrdg.org/wiki/index.php/KANJIDIC_Project) (使われる頻度・画数) から `tools/make-kanji-parts.ts` で作りました。著作権・ライセンスは英訳の候補と同じ (EDRDG、CC BY-SA 4.0) で、この派生データも CC BY-SA 4.0 です。KRADFILE の著作権: Copyright 2001/2007 Michael Raine, James Breen and the Electronic Dictionary Research & Development Group。

### 国名の語 (dictionaries/tables/countries.txt)

かなに割れる国名 (Bermuda → Bermuだ) を英語にするのに使います (ローマ字として最後まで読める語は今は使わない。#1869)。[Unicode CLDR](https://github.com/unicode-org/cldr) の `common/main/en.xml` の国・地域名を `tools/make-countries.ts` で語に分けて作りました。著作権・ライセンスは絵文字の辞書と同じ (Unicode, Inc.、Unicode License v3) です。

### 助数詞の読みの一覧 (dictionaries/tables/counters.txt)

日英の区切りで、数字の直後の読み (30pungo の ぷん) を日本語の語として読むのに使います。[Mozc](https://github.com/google/mozc) の辞書 (`src/data/dictionary_oss`) の、品詞が助数詞で表記に漢字を含む語の読みを `tools/make-counters.ts` で取り出して作りました。Mozc の辞書は IPAdic (mecab-ipadic-2.7.0-20070801) をもとにしており、Google が足した語は Mozc と同じ BSD-3-Clause (Copyright Google Inc.) です。IPAdic のライセンスは次のとおりです。

```
Copyright 2000, 2001, 2002, 2003 Nara Institute of Science
and Technology.  All Rights Reserved.

Use, reproduction, and distribution of this software is permitted.
Any copy of this software, whether in its original form or modified,
must include both the above copyright notice and the following
paragraphs.

Nara Institute of Science and Technology (NAIST),
the copyright holders, disclaims all warranties with regard to this
software, including all implied warranties of merchantability and
fitness, in no event shall NAIST be liable for
any special, indirect or consequential damages or any damages
whatsoever resulting from loss of use, data or profits, whether in an
action of contract, negligence or other tortuous action, arising out
of or in connection with the use or performance of this software.

A large portion of the dictionary entries
originate from ICOT Free Software.  The following conditions for ICOT
Free Software applies to the current dictionary as well.

Each User may also freely distribute the Program, whether in its
original form or modified, to any third party or parties, PROVIDED
that the provisions of Section 3 ("NO WARRANTY") will ALWAYS appear
on, or be attached to, the Program, which is distributed substantially
in the same form as set out herein and that such intended
distribution, if actually made, will neither violate or otherwise
contravene any of the laws and regulations of the countries having
jurisdiction over the User or the intended distribution itself.

NO WARRANTY

The program was produced on an experimental basis in the course of the
research and development conducted during the project and is provided
to users as so produced on an experimental basis.  Accordingly, the
program is provided without any warranty whatsoever, whether express,
implied, statutory or otherwise.  The term "warranty" used herein
includes, but is not limited to, any warranty of the quality,
performance, merchantability and fitness for a particular purpose of
the program and the nonexistence of any infringement or violation of
any right of any third party.

Each user of the program will agree and understand, and be deemed to
have agreed and understood, that there is no warranty whatsoever for
the program and, accordingly, the entire risk arising from or
otherwise connected with the program is assumed by the user.

Therefore, neither ICOT, the copyright holder, or any other
organization that participated in or was otherwise related to the
development of the program and their respective officials, directors,
officers and other employees shall be held liable for any and all
damages, including, without limitation, general, special, incidental
and consequential damages, arising out of or otherwise in connection
with the use or inability to use the program or any product, material
or result produced or otherwise obtained by using the program,
regardless of whether they have been advised of, or otherwise had
knowledge of, the possibility of such damages at any time during the
project or thereafter.  Each user will be deemed to have agreed to the
foregoing by his or her commencement of use of the program.  The term
"use" as used herein includes, but is not limited to, the use,
modification, copying and distribution of the program and the
production of secondary products from the program.

In the case where the program, whether in its original form or
modified, was distributed or delivered to or received by a user from
any person, organization or entity other than ICOT, unless it makes or
grants independently of ICOT any specific warranty to the user in
writing, such person, organization or entity, will also be exempted
from and not be held liable to the user for any such damages as noted
above as far as the program is concerned.
```

### 分野の辞書 (dictionaries/words/domain-*.txt)

変換の候補に専門用語・固有名詞を足すのに使います。`tools/make-domain-dictionaries.py` で、元の辞書から読みと表記を取り出し、読みで 1 行にまとめ、かなだけで書く語とよく使う語の読みを除いて作りました。

| ファイル | 元データ | 著作権 | ライセンス |
| --- | --- | --- | --- |
| `domain-medical.txt` | [JMED-DICT-mini](https://sociocom.naist.jp/jmed-dict/) ver 1.1.2 (病名・医薬品・部位の各データの上位 10,000 行) | 奈良先端科学技術大学院大学 ソーシャル・コンピューティング研究室 | [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) |
| `domain-it.txt` | [IDiME](https://github.com/ssvp003/IDiME) (情報処理学会 情報入試委員会「情報科全教科書用語リスト 第2版」をもとにしたもの) | ssvp003、情報処理学会 情報入試委員会 | [CC BY-SA 4.0](https://creativecommons.org/licenses/by-sa/4.0/)。この派生データも CC BY-SA 4.0 |
| `domain-stations.txt` | [SKK 辞書](https://github.com/skk-dev/dict) SKK-JISYO.station | MITA Yuusuke、SKK Development Team | GPL-2.0-or-later (Meltype では GPL-3.0-or-later で使う) |
| `domain-propernouns.txt` | SKK 辞書 SKK-JISYO.propernoun | MITA Yuusuke、SKK Development Team | GPL-2.0-or-later (同上) |
| `domain-names.txt` | SKK 辞書 SKK-JISYO.jinmei・SKK-JISYO.fullname | Wnn Consortium、SKK Development Team、Akie Kaidoh | GPL-2.0-or-later (同上) |
| `names.txt` | SKK 辞書 SKK-JISYO.jinmei の読み | Wnn Consortium、SKK Development Team | GPL-2.0-or-later (同上) |
| `domain-propernouns-sudachi.txt`・`domain-words-sudachi.txt` | [SudachiDict](https://github.com/WorksApplications/SudachiDict) core (20261015) の固有名詞 (一般)・普通名詞 (正規化表記と同じ表記だけ) | Works Applications Co., Ltd.。一部は UniDic (Copyright (c) 2011-2013, The UniDic Consortium) | Apache License 2.0。UniDic 由来の部分は BSD-3-Clause (下の全文) |
| `domain-laws.txt` | [e-Gov 法令検索](https://laws.e-gov.go.jp/) の法令 API の、今ある法律の題名と読み | デジタル庁 | [公共データ利用規約 (第1.0版)](https://www.digital.go.jp/resources/open_data/public_data_license_v1.0) (CC BY 4.0 と互換)。出典: e-Gov 法令検索。題名と読みを取り出して加工した |

どの辞書も、Mozc が読みから出せる語を除いています (Mozc に読みを変換させて比べた)。SudachiDict は漢字を含む表記だけを入れ、人名 (固有名詞,人名。まれな字の組み合わせが多く、名前として確かめられない) と地名 (固有名詞,地名,一般。町名・字名がほとんど) は入れていません。

SudachiDict に含まれる UniDic のライセンス (SudachiDict の LEGAL):

```
Copyright (c) 2011-2013, The UniDic Consortium
All rights reserved.

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

 * Redistributions of source code must retain the above copyright
   notice, this list of conditions and the following disclaimer.

 * Redistributions in binary form must reproduce the above copyright
   notice, this list of conditions and the following disclaimer in the
   documentation and/or other materials provided with the
   distribution.

 * Neither the name of the UniDic Consortium nor the names of its
   contributors may be used to endorse or promote products derived
   from this software without specific prior written permission.

THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS
"AS IS" AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT
LIMITED TO, THE IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR
A PARTICULAR PURPOSE ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT
OWNER OR CONTRIBUTORS BE LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL,
SPECIAL, EXEMPLARY, OR CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT
LIMITED TO, PROCUREMENT OF SUBSTITUTE GOODS OR SERVICES; LOSS OF USE,
DATA, OR PROFITS; OR BUSINESS INTERRUPTION) HOWEVER CAUSED AND ON ANY
THEORY OF LIABILITY, WHETHER IN CONTRACT, STRICT LIABILITY, OR TORT
(INCLUDING NEGLIGENCE OR OTHERWISE) ARISING IN ANY WAY OUT OF THE USE
OF THIS SOFTWARE, EVEN IF ADVISED OF THE POSSIBILITY OF SUCH DAMAGE.


- src/main/text/core_lex.csv and src/main/text/notcore_lex.csv contain
a part of NEologd (https://github.com/neologd/mecab-unidic-neologd).

Copyright (C) 2015-2019 Toshinori Sato (@overlast)

      https://github.com/neologd/mecab-unidic-neologd

    i. 本データは、株式会社はてなが提供するはてなキーワード一覧ファイル
       中の表記、及び、読み仮名の大半を使用している。

       はてなキーワード一覧ファイルの著作権は、株式会社はてなにある。

       はてなキーワード一覧ファイルの使用条件に基づき、また、
       データ使用の許可を頂いたことに対する感謝の意を込めて、
       以下に株式会社はてなおよびはてなキーワードへの参照をURLで示す。

       株式会社はてな : http://hatenacorp.jp/information/outline

       はてなキーワード :
       http://developer.hatena.ne.jp/ja/documents/keyword/misc/catalog

   ii. 本データは、日本郵便株式会社が提供する郵便番号データ中の表記、
       及び、読み仮名を使用している。

       日本郵便株式会社は、郵便番号データに限っては著作権を主張しないと
       述べている。

       日本郵便株式会社の郵便番号データに対する感謝の意を込めて、
       以下に日本郵便株式会社および郵便番号データへの参照をURLで示す。

       日本郵便株式会社 :
         http://www.post.japanpost.jp/about/profile.html

       郵便番号データ :
         http://www.post.japanpost.jp/zipcode/dl/readme.html

  iii. 本データは、スナフキん氏が提供する日本全国駅名一覧中の表記、及び
       読み仮名を使用している。

       日本全国駅名一覧の著作権は、スナフキん氏にある。

       スナフキん氏は 「このデータを利用されるのは自由ですが、その際に
       不利益を被ったりした場合でも、スナフキんは一切責任は負えません
       ことをご承知おき下さい」と述べている。

       スナフキん氏に対する感謝の意を込めて、
       以下に日本全国駅名一覧のコーナーへの参照をURLで示す。

       日本全国駅名一覧のコーナー :
         http://www5a.biglobe.ne.jp/~harako/data/station.htm

   iv. 本データは、工藤拓氏が提供する人名(姓/名)エントリデータ中の、
       漢字表記の姓・名とそれに対応する読み仮名を使用している。

       人名(姓/名)エントリデータは被災者・安否不明者の人名の
       表記揺れ対策として、Mozcの人名辞書を活用できるという
       工藤氏の考えによって提供されている。

       工藤氏に対する感謝の意を込めて、
       以下にデータ本体と経緯が分かる情報への参照をURLで示す。

       人名(姓/名)エントリデータ :
         http://chasen.org/~taku/software/misc/personal_name.zip

       上記データが提供されることになった経緯
         http://togetter.com/li/111529

    v. 本データは、Web上からクロールした大量の文書データから抽出した
       表記とそれに対応する読み仮名のデータを含んでいる。

       抽出した表記とそれに対応する読み仮名の組は、上記の i. から iv.
       の言語資源の組み合わせによって得られる組のみを採録した。

       Web 上に文書データを公開して下さっている皆様に感謝いたします。

Licensed under the Apache License, Version 2.0 (the "License");
you may not use this file except in compliance with the License.
You may obtain a copy of the License at

      http://www.apache.org/licenses/LICENSE-2.0

Unless required by applicable law or agreed to in writing, software
distributed under the License is distributed on an "AS IS" BASIS,
WITHOUT WARRANTIES OR CONDITIONS OF ANY KIND, either express or implied.
See the License for the specific language governing permissions and
limitations under the License.
```

### 化学物質の一覧 (dictionaries/tables/chemical-compounds.txt)

日本語名・化学式・出典の URL を Meltype のために作成しました。出典は、物質の同定に [PubChem](https://pubchem.ncbi.nlm.nih.gov/) の CID のページ、PubChem に CID が無い物質は [Wikidata](https://www.wikidata.org/) の項目のページです。高分子・混合物など単一の物質でない名前は、その種類を表す Wikidata の項目を出典にしています。出典の照合には Wikidata の日本語・英語のラベルと[日本語版 Wikipedia](https://ja.wikipedia.org/) の記事名を使いました。

- PubChem のデータは、米国国立衛生研究所 (NIH) の PubChem から取得しました。利用条件: https://pubchem.ncbi.nlm.nih.gov/docs/legal-notices
- Wikidata のデータは CC0 1.0 です。https://www.wikidata.org/wiki/Wikidata:Licensing
- 日本語版 Wikipedia の記事名は出典の照合にだけ使い、記事の本文は含みません。Wikipedia の文章は CC BY-SA 4.0 と GFDL で提供されています。https://ja.wikipedia.org/wiki/Wikipedia:著作権

### そのほかの辞書

`dictionaries/` の辞書 (日本語・英語の単語、固有名詞、同音異義語の候補、文脈の手がかり) は Meltype のために作成したもので、
Meltype 本体と同じライセンス (GPL-3.0-or-later) です。
固有名詞の辞書に含まれる製品名・会社名は各社の商標です。

### Mozc-UT 辞書 (同梱しない。ユーザーが任意で用意するもの)

Meltype は **Mozc-UT 辞書を同梱していません**。Mozc-UT 辞書 (mozcdic-ut.txt など) は、[merge-ut-dictionaries](https://github.com/utuhiro78/merge-ut-dictionaries) などを使ってユーザー自身が用意する任意のデータです。Meltype は、環境変数 `MELTYPE_UT_DICTIONARY` で指定されたファイルを、そのユーザーの手元の Mozc ビルドにマージするだけです。Meltype の配布物には UT 辞書のデータは含まれず、Meltype が UT 辞書をダウンロードすることもありません。

| 部品 | ライセンス | 同梱先 |
| --- | --- | --- |
| Mozc-UT 辞書 (mozcdic-ut.txt など。複数の辞書を連結したもの) | 辞書ごとに異なります (下の表)。CC BY-SA・Apache-2.0・パブリックドメイン・GPL-2.0-only などが混在しています | 同梱しません。`MELTYPE_UT_DICTIONARY` でユーザーが指定したファイルだけを、そのユーザーの環境でビルドする Mozc にマージします |

#### UT 辞書を構成する辞書

| 辞書 | ライセンス | 入手元 |
| --- | --- | --- |
| 人名辞書 (personal names) | Apache-2.0 (リポジトリの表示) | https://github.com/utuhiro78/mozcdic-ut-personal-names |
| 地名辞書 (place names) | パブリックドメイン相当 (日本郵便が郵便番号データについて著作権を主張していない) | https://github.com/utuhiro78/mozcdic-ut-place-names / 日本郵便「郵便番号データの説明」 https://www.post.japanpost.jp/zipcode/dl/readme.html |
| SudachiDict | Apache-2.0 (UniDic の BSD-3-Clause のデータと、NEologd 由来のデータを含みます) | https://github.com/utuhiro78/mozcdic-ut-sudachidict / https://github.com/WorksApplications/SudachiDict/blob/develop/LEGAL |
| jawiki (日本語版ウィキペディア由来) | CC BY-SA (**バージョンの記載がありません**) | https://github.com/utuhiro78/mozcdic-ut-jawiki / https://ja.wikipedia.org/wiki/Wikipedia:ウィキペディアを二次利用する |
| NEologd | Apache-2.0 (はてなキーワード・駅名一覧・人名データなど、第三者のデータを含みます) | https://github.com/utuhiro78/mozcdic-ut-neologd / https://github.com/neologd/mecab-ipadic-neologd/blob/master/COPYING |
| EDICT2 | CC BY-SA 4.0 (Electronic Dictionary Research and Development Group) | https://github.com/utuhiro78/mozcdic-ut-edict2 / https://www.edrdg.org/edrdg/licence.html |
| SKK-JISYO | GPL-2.0-or-later | https://github.com/utuhiro78/mozcdic-ut-skk-jisyo / https://github.com/skk-dev/dict |
| alt-cannadic | GPL-2.0 (only。**Meltype では使用できません**) | https://github.com/utuhiro78/mozcdic-ut-alt-cannadic |

#### UT 辞書を有効にしたビルドを配布する場合

Meltype は UT 辞書入りのビルドを配布しません。配布するのは、そのビルドを作ったあなた自身です。

- **CC BY-SA の部分 (jawiki・EDICT2)**: 出典 (ウィキペディアの記事へのリンク、EDRDG への謝辞) を表示し、改変したこと (コスト・品詞 ID の書き換え、重複の削除、語の取捨選択) を明示し、ライセンス正文または URI を同梱し、二次的著作物も同じ条件で許諾してください (ShareAlike)。EDRDG の辞書は「最新版に更新する手続きを用意すること」「EDRDG の著作権を自分のものと主張しないこと」も求めています。jawiki 辞書は CC BY-SA のバージョンを明記しておらず、CC BY-SA 3.0 のデータは GPLv3 と組み合わせることができません。
- **Apache-2.0 の部分 (SudachiDict・NEologd・人名辞書・UT のコード)**: 著作権表示・ライセンス正文・NOTICE を保持してください。SudachiDict と NEologd には、UniDic (BSD-3-Clause) と、はてなキーワード・駅名一覧・人名データなど第三者のデータが含まれます。上流の `LEGAL` と `COPYING` の帰属表示もあわせて同梱してください。
- **GPL-2.0-or-later の部分 (SKK-JISYO)**: GPL の条件 (ソースの提供など) に従ってください。
- **GPL-2.0 (only) の部分 (alt-cannadic)**: GPLv2 は GPLv3 と互換ではないため、**Meltype (GPL-3.0-or-later) と組み合わせて配布することはできません**。alt-cannadic を含む UT 辞書は使用しないでください。
- **パブリックドメイン相当の部分 (地名辞書)**: 日本郵便は郵便番号データについて著作権を主張していませんが、日本郵便への謝意を明記することをおすすめします。
- **GPLv3 (Meltype 本体)**: UT 辞書を入れたバイナリを配布する場合、Meltype 本体の GPL-3.0-or-later の条件 (対応するソースの提供など) も満たす必要があります。

#### Mozc 本体の辞書

Mozc の変換エンジンに同梱される Mozc 本体の辞書 (IPAdic (NAIST)・ICOT・沖縄辞書) のライセンスは、UT 辞書を追加しても変わりません。`app\mozc\MOZC-CREDITS.html` の記載を引き続き同梱してください。

#### 公式の成果物ではありません

UT 辞書を有効にしてビルドしたバイナリは、**あなた自身のビルド**です。Meltype の公式な配布物ではなく、Meltype のサポートや動作保証の対象でもありません。

### README の画像

- `docs/meltype.jpg`・`docs/images/logo.png` (Meltype のロゴ) は [@Crysta1221](https://github.com/Crysta1221) さんの作品です。
- `docs/images/headings/` の画像 (README と docs/ の見出し) と `docs/images/demo.svg`・`docs/images/features.svg` の文字は、M PLUS Rounded 1c (Copyright 2016 The M+ Project Authors、SIL Open Font License 1.1) の字形を図形にしたものです。
