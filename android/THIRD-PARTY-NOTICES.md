# サードパーティの表示

## Mozc

- 名前: Mozc（かな漢字変換エンジンと辞書）
- 入手元: https://github.com/google/mozc （版は `mozc/MOZC_COMMIT` に書いてある）
- 使っているもの: `libmozc.so`（変換エンジン）、`mozc.data`（辞書）、`mozc/src/main/proto/protocol/*.proto`（命令定義の写し）
- ライセンス: BSD 3-Clause。辞書のデータ（`src/data/dictionary*`）には、NAIST（IPAdic）と ICOT の条件が加わる。Mozc に組み込まれているほかのソフトウェア（Abseil など）の表示は Mozc のクレジット（`credits_en.html`）にある。
- 著作権表示:
  - Copyright 2010-2018, Google Inc. All rights reserved.
  - Copyright 2000, 2001, 2002, 2003 Nara Institute of Science and Technology. All Rights Reserved.
  - ICOT（財団法人 新世代コンピュータ技術開発機構）の辞書に由来する部分を含む。
- 全文: アプリに入れている `MOZC_NOTICES.txt`（Mozc の `LICENSE` と `credits_en.html` をつなげたもの。`tools/build-mozc.sh` が作る）にある。

## Protocol Buffers

- 名前: Protocol Buffers（Java lite ランタイム `com.google.protobuf:protobuf-javalite`。`libmozc.so` の中にも C++ 版が、`libMeltypeNative.so` の中にも C# 版 `Google.Protobuf` が入っている）
- 入手元: https://github.com/protocolbuffers/protobuf
- ライセンス: BSD 3-Clause
- 著作権表示: Copyright 2008, Google Inc. All rights reserved.
- 全文: `MOZC_NOTICES.txt` の中の Protocol Buffers の節にある。

## System.IO.Hashing と xxHash

クリップボードのメディアの重複を調べるため、.NET の System.IO.Hashing に含まれる XxHash128 を使う。

```
The MIT License (MIT)

Copyright (c) .NET Foundation and Contributors

All rights reserved.

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.

xxHash - Extremely Fast Hash algorithm
Header File
Copyright (C) 2012-2021 Yann Collet

BSD 2-Clause License (https://www.opensource.org/licenses/bsd-license.php)

Redistribution and use in source and binary forms, with or without
modification, are permitted provided that the following conditions are
met:

   * Redistributions of source code must retain the above copyright
     notice, this list of conditions and the following disclaimer.
   * Redistributions in binary form must reproduce the above
     copyright notice, this list of conditions and the following disclaimer
     in the documentation and/or other materials provided with the
     distribution.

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
```

## Kotlin

- 名前: Kotlin 標準ライブラリ（`org.jetbrains.kotlin:kotlin-stdlib`）と、それが依存する JetBrains Annotations（`org.jetbrains:annotations`）
- 入手元: https://github.com/JetBrains/kotlin 、https://github.com/JetBrains/java-annotations
- ライセンス: Apache License 2.0（https://www.apache.org/licenses/LICENSE-2.0）
- 著作権表示: Copyright JetBrains s.r.o. and Kotlin Programming Language contributors

## Material Symbols

- 名前: Material Symbols（Google のアイコン。Outlined、太さ 400）
- 入手元: https://github.com/google/material-design-icons （npm の `@material-symbols/svg-400` 0.49.0 の SVG）
- 使っているもの: `app/src/main/res/drawable/ms_*.xml`（使うアイコンだけを SVG から Android の VectorDrawable に形を変えたもの。各ファイルの先頭にアイコンの名前を書いてある）。クリップボード履歴のボタンとアイコンに使う。
- ライセンス: Apache License 2.0（https://www.apache.org/licenses/LICENSE-2.0）
- 著作権表示: Copyright 2022 Google LLC

## Unicode の絵文字の一覧

- 名前: Unicode Emoji 18.0 の `emoji-test.txt`（Emoji Keyboard/Display Test Data for UTS #51、Date: 2026-04-30）
- 入手元: https://unicode.org/Public/18.0.0/emoji/emoji-test.txt
- 使っているもの: `app/src/main/assets/emoji.txt`（上のファイルから fully-qualified の絵文字とグループ名だけを取り出し、形を変えたもの。`tools/make-emoji-asset.ts` が作る）。絵文字の画面の一覧と、種類への振り分けに使う。
- ライセンス: Unicode License v3（https://www.unicode.org/license.txt）
- 著作権表示と許諾の全文:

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
```
