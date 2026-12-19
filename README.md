<p align="center">
  <img src="docs/images/logo.png" alt="Meltype" width="480"><br>
  <sub>Logo by <a href="https://github.com/Crysta1221">@Crysta1221</a></sub>
</p>

<p align="center"><b>雪解けのように、半角/全角の壁を溶かす日本語入力。</b></p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><img src="https://img.shields.io/github/v/release/meltype/Meltype?color=5ec4f0" alt="release"></a>
  <a href="https://github.com/meltype/Meltype/releases"><img src="https://img.shields.io/github/downloads/meltype/Meltype/total?color=ff8ab4" alt="downloads"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-7a96f0" alt="license"></a>
  <a href="https://discord.gg/y44wBbBgHt"><img src="https://img.shields.io/badge/Discord-参加する-5865F2?logo=discord&logoColor=white" alt="Discord"></a>
  <a href="https://github.com/sponsors/yksr-melt"><img src="https://img.shields.io/badge/Sponsor-応援する-ff8ab4?logo=githubsponsors&logoColor=white" alt="GitHub Sponsors"></a>
</p>

<p align="center" style="display: flex; justify-content: center; gap: 12px; flex-wrap: wrap;">
  <a href="https://trendshift.io/repositories/284759?utm_source=trendshift-badge&utm_medium=badge&utm_campaign=badge-trendshift-284759" target="_blank" rel="noopener noreferrer">
    <img src="https://trendshift.io/api/badge/trendshift/repositories/284759/daily?language=C%23" alt="meltype%2FMeltype | Trendshift" width="250" height="55"/>
  </a>
  <a href="https://trendshift.io/repositories/284759?utm_source=trendshift-badge&utm_medium=badge&utm_campaign=badge-trendshift-284759" target="_blank" rel="noopener noreferrer">
    <img src="https://trendshift.io/api/badge/trendshift/repositories/284759/weekly?language=C%23" alt="meltype%2FMeltype | Trendshift" width="250" height="55"/>
  </a>
</p>

<h3 align="center">半角/全角 キーは、もう押さなくていい！</h3>

<p align="center">
ローマ字で打つだけ。日本語か英語かは Meltype が見分けて、その場で切り替えます！
</p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><b>ダウンロード</b></a>
  &nbsp;·&nbsp;
  <a href="docs/USAGE.md">使い方</a>
  &nbsp;·&nbsp;
  <a href="https://github.com/meltype/Meltype/issues/new/choose">不具合の報告・提案</a>
  &nbsp;·&nbsp;
  <a href="https://discord.gg/y44wBbBgHt">Discord</a>
  &nbsp;·&nbsp;
  <a href="https://github.com/sponsors/yksr-melt">応援する</a>
</p>

<p align="center">
  <img src="docs/images/demo.svg" alt="kyouhagoogledekensaku と打つと、今日はgoogleで検索 になる" width="640">
</p>

<br><br>

<img src="docs/images/headings/features.svg" alt="できること" width="480"><br>

<p align="center">
  <img src="docs/images/features.svg" alt="混ぜたまま打てる / コードの手も止めない / ぜんぶ PC の中で" width="100%">
</p>

<a name="たとえば"></a>
<img src="docs/images/headings/readme/s01.svg" alt="たとえば" height="40">


```
kyouhagoogledekensaku    →  今日はgoogleで検索
ashitanomeetingwotsuika  →  明日のmeetingを追加
I want to go to the park →  I want to go to the park
```

英単語は英字のまま、日本語はかな・漢字に。英文だってそのまま入ります！
VS Code やターミナルでは英数が基本で、コメントと文字列の中だけ日本語に。AI エージェントの `/command`・`$skill`・`@ファイル名` も、変換されずにそのまま入ります。

<a name="ほかにも"></a>
<img src="docs/images/headings/readme/s02.svg" alt="ほかにも" height="40">


えがお → 😊 の絵文字変換、ブレスレッド → ブレスレット のような書き間違いの指摘、予測変換、アプリごとの設定など。

<sub>Windows 10 / 11 (ARM64 は Windows 11)・Mac・Linux に対応。Android 版はプレビュー版です。</sub>

<br><br>

<img src="docs/images/headings/install.svg" alt="インストール" width="480"><br>

<p align="center">
  <a href="docs/WINDOWS.md"><img src="docs/images/cards/os-windows.svg" alt="Windows" width="30%"></a>
  <a href="docs/MACOS.md"><img src="docs/images/cards/os-mac.svg" alt="Mac" width="30%"></a>
  <a href="docs/LINUX.md"><img src="docs/images/cards/os-linux.svg" alt="Linux" width="30%"></a>
</p>

<p align="center"><sub>カードを押すと、それぞれの OS の説明 (インストール・使い方・困ったとき) が開きます</sub></p>

Windows は、[Releases](https://github.com/meltype/Meltype/releases/latest) から `Meltype-<version>-setup.exe` をダウンロードして、案内どおりに進めるだけ！
Android は [Android の案内](docs/ANDROID.md)、GUI のない Linux 端末では [TTY の案内](docs/TTY.md) を参照してください。文書の一覧は [docs/README.md](docs/README.md) にあります。
Windows のコード署名の方針は [Code signing policy](docs/CODE-SIGNING.md) にあります。
あとは、いつもどおりローマ字で打つだけです。キー操作と機能は [docs/USAGE.md](docs/USAGE.md) にあります。

<br><br>

<a name="プライバシー"></a>
<img src="docs/images/headings/privacy.svg" alt="プライバシー" width="480"><br>

| 項目 | 扱い |
| --- | --- |
| 日英判定・かな漢字変換・学習 | 端末内で処理。デスクトップ・TTY は Mozc と Zenzai、Android は Mozc |
| 自動更新 | Windows のインストール版が GitHub へ確認。設定で停止可能。どの OS も「今すぐ更新を確認」を押したときは GitHub へ確認 |
| 不具合の報告 | 自分で開き、内容を確認して送信 |
| 任意の連携 | 設定した GitHub のリポジトリ・番号の照会、ON にした Discord の打鍵数表示 (Windows・Mac・Linux) など |
| 保存先 | Windows は `%LOCALAPPDATA%\Meltype`、ポータブル版・Mac・Linux・TTY・Android は [データと学習](docs/USAGE.md#データと学習) を参照 |

打った文字は、利用者が自分で送信する不具合の報告と、設定した連携を除いて外部に送りません。ログと保存データ、各 OS のパスワード欄の対応、脆弱性の連絡先は [SECURITY.md](SECURITY.md) にあります。

<br><br>

<img src="docs/images/headings/license.svg" alt="ライセンス" width="480"><br>

<p>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0-7a96f0?style=for-the-badge" alt="GPL-3.0"></a>
  <img src="https://img.shields.io/badge/%E5%80%8B%E4%BA%BA%E3%83%BB%E4%BC%9A%E7%A4%BE-%E7%84%A1%E6%96%99-5ec4f0?style=for-the-badge" alt="個人・会社 無料">
  <img src="https://img.shields.io/badge/%E6%94%B9%E9%80%A0%E3%83%BB%E5%86%8D%E9%85%8D%E5%B8%83-OK-ff8ab4?style=for-the-badge" alt="改造・再配布 OK">
</p>

[GNU GPL v3.0](LICENSE)。個人でも会社でも無料。GPL v3 の条件 (改造版もソースを公開) で、改造・再配布も自由です。

ソースを公開せずに製品へ組み込みたいなど、GPL v3 で使えない場合はご相談ください: ibutya0319@gmail.com

<details>
<summary>著作権表示・同梱物</summary>

```
Meltype
Copyright (C) 2026 雪代 / Yukishiro (@yksr_melt / @yksr-melt)

This program is free software: you can redistribute it and/or modify it under the terms of the
GNU General Public License as published by the Free Software Foundation, either version 3 of the
License, or (at your option) any later version.

This program is distributed in the hope that it will be useful, but WITHOUT ANY WARRANTY; without
even the implied warranty of MERCHANTABILITY or FITNESS FOR A PARTICULAR PURPOSE. See the GNU
General Public License for more details.
```

ソースファイルには `SPDX-License-Identifier: GPL-3.0-or-later` を付けています。
同梱している .NET ランタイム (MIT) と、使っている Windows の機能については [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) を見てください。
ロゴ ([docs/meltype.jpg](docs/meltype.jpg)・[docs/images/logo.png](docs/images/logo.png)) は [@Crysta1221](https://github.com/Crysta1221) さんに描いていただきました。

</details>

<br><br>

<img src="docs/images/headings/thanks.svg" alt="協力してくださった方々" width="480"><br>

<a name="super-thanks"></a>
<img src="docs/images/headings/readme/s04.svg" alt="Super Thanks" height="40">

<table>
  <tr>
    <td align="center">
      <a href="https://github.com/Crysta1221"><img src="https://github.com/Crysta1221.png?size=200" width="100" alt="@Crysta1221"><br><b>@Crysta1221</b></a><br>
      <sub>Meltype のロゴ</sub>
    </td>
    <td align="center">
      <a href="https://github.com/lnkiai"><img src="https://github.com/lnkiai.png?size=200" width="100" alt="@lnkiai"><br><b>@lnkiai</b></a><br>
      <sub>Meltype IME</sub>
    </td>
    <td align="center">
      <a href="https://github.com/MuNeNiCK"><img src="https://github.com/MuNeNiCK.png?size=200" width="100" alt="@MuNeNiCK"><br><b>@MuNeNiCK</b></a><br>
      <sub>Meltype IME の登録 (インストーラー)</sub>
    </td>
    <td align="center">
      <a href="https://github.com/konayukiw"><img src="https://github.com/konayukiw.png?size=200" width="100" alt="@konayukiw"><br><b>@konayukiw</b></a><br>
      <sub>メインメンテナー/公式サイト作者</sub>
    </td>
  </tr>
</table>

<a name="寄付してくださった方々"></a>
<img src="docs/images/headings/readme/s06.svg" alt="寄付してくださった方々" height="40">

[GitHub Sponsors](https://github.com/sponsors/yksr-melt) で応援してくださった方々です。開発を続ける力になっています、本当にありがとうございます！

<!-- sponsors:start -->
<p align="center">
  <a href="https://github.com/cpthgli"><img src="https://github.com/cpthgli.png?size=120" width="60" alt="@cpthgli" title="@cpthgli"></a>
  <a href="https://github.com/MuNeNiCK"><img src="https://github.com/MuNeNiCK.png?size=120" width="60" alt="@MuNeNiCK" title="@MuNeNiCK"></a>
  <a href="https://github.com/whitewater-png"><img src="https://github.com/whitewater-png.png?size=120" width="60" alt="@whitewater-png" title="@whitewater-png"></a>
  <a href="https://github.com/kumapuni"><img src="https://github.com/kumapuni.png?size=120" width="60" alt="@kumapuni" title="@kumapuni"></a>
  <a href="https://github.com/Maguro-Tsukiji"><img src="https://github.com/Maguro-Tsukiji.png?size=120" width="60" alt="@Maguro-Tsukiji" title="@Maguro-Tsukiji"></a>
  <a href="https://github.com/aokuraiauau"><img src="https://github.com/aokuraiauau.png?size=120" width="60" alt="@aokuraiauau" title="@aokuraiauau"></a>
  <a href="https://github.com/daddydaddy"><img src="https://github.com/daddydaddy.png?size=120" width="60" alt="@daddydaddy" title="@daddydaddy"></a>
  <a href="https://github.com/Kuraido1018"><img src="https://github.com/Kuraido1018.png?size=120" width="60" alt="@Kuraido1018" title="@Kuraido1018"></a>
  <a href="https://github.com/overdozer1124"><img src="https://github.com/overdozer1124.png?size=120" width="60" alt="@overdozer1124" title="@overdozer1124"></a>
  <a href="https://github.com/01mercurylampe"><img src="https://github.com/01mercurylampe.png?size=120" width="60" alt="@01mercurylampe" title="@01mercurylampe"></a>
  <a href="https://github.com/aster-void"><img src="https://github.com/aster-void.png?size=120" width="60" alt="@aster-void" title="@aster-void"></a>
  <a href="https://github.com/Kawayan"><img src="https://github.com/Kawayan.png?size=120" width="60" alt="@Kawayan" title="@Kawayan"></a>
  <a href="https://github.com/STD17g"><img src="https://github.com/STD17g.png?size=120" width="60" alt="@STD17g" title="@STD17g"></a>
  <a href="https://github.com/Fugu0141"><img src="https://github.com/Fugu0141.png?size=120" width="60" alt="@Fugu0141" title="@Fugu0141"></a>
  <a href="https://github.com/ryesryuuichi"><img src="https://github.com/ryesryuuichi.png?size=120" width="60" alt="@ryesryuuichi" title="@ryesryuuichi"></a>
  <a href="https://github.com/moozaru-ch"><img src="https://github.com/moozaru-ch.png?size=120" width="60" alt="@moozaru-ch" title="@moozaru-ch"></a>
  <a href="https://github.com/harapeko"><img src="https://github.com/harapeko.png?size=120" width="60" alt="@harapeko" title="@harapeko"></a>
  <a href="https://github.com/milkeclair"><img src="https://github.com/milkeclair.png?size=120" width="60" alt="@milkeclair" title="@milkeclair"></a>
  <a href="https://github.com/r67018"><img src="https://github.com/r67018.png?size=120" width="60" alt="@r67018" title="@r67018"></a>
  <a href="https://github.com/itouuuuuuuuu"><img src="https://github.com/itouuuuuuuuu.png?size=120" width="60" alt="@itouuuuuuuuu" title="@itouuuuuuuuu"></a>
  <a href="https://github.com/organic817"><img src="https://github.com/organic817.png?size=120" width="60" alt="@organic817" title="@organic817"></a>
  <a href="https://github.com/amanetoki7"><img src="https://github.com/amanetoki7.png?size=120" width="60" alt="@amanetoki7" title="@amanetoki7"></a>
  <a href="https://github.com/YukiWorks432"><img src="https://github.com/YukiWorks432.png?size=120" width="60" alt="@YukiWorks432" title="@YukiWorks432"></a>
  <a href="https://github.com/kagankan"><img src="https://github.com/kagankan.png?size=120" width="60" alt="@kagankan" title="@kagankan"></a>
  <a href="https://github.com/manji6"><img src="https://github.com/manji6.png?size=120" width="60" alt="@manji6" title="@manji6"></a>
  <a href="https://github.com/SamurAI-234"><img src="https://github.com/SamurAI-234.png?size=120" width="60" alt="@SamurAI-234" title="@SamurAI-234"></a>
  <a href="https://github.com/takahashikzn"><img src="https://github.com/takahashikzn.png?size=120" width="60" alt="@takahashikzn" title="@takahashikzn"></a>
  <a href="https://github.com/axasia"><img src="https://github.com/axasia.png?size=120" width="60" alt="@axasia" title="@axasia"></a>
  <a href="https://github.com/FlaSh000-ooo"><img src="https://github.com/FlaSh000-ooo.png?size=120" width="60" alt="@FlaSh000-ooo" title="@FlaSh000-ooo"></a>
  <a href="https://github.com/flcYtb"><img src="https://github.com/flcYtb.png?size=120" width="60" alt="@flcYtb" title="@flcYtb"></a>
  <a href="https://github.com/leeneely744"><img src="https://github.com/leeneely744.png?size=120" width="60" alt="@leeneely744" title="@leeneely744"></a>
</p>
<!-- sponsors:end -->
<sub>名前を公開にして応援してくださった方を載せています。</sub>

<a name="テスト版で協力してくださった方々"></a>
<img src="docs/images/headings/readme/s05.svg" alt="テスト版で協力してくださった方々" height="40">

テスト版で不具合の報告や意見をくださった皆さん、本当にありがとうございました！ (敬称略)

- くらいど！ ([@Kuraido8888](https://x.com/Kuraido8888))
- しぐれ ([@Akisameee0465](https://x.com/Akisameee0465))
- 琴音Link
- あげちゃ
- うな ([@una08142009](https://x.com/una08142009))
- かふぇらて ([@cafely_latte](https://x.com/cafely_latte))
- ウパー ([@upah_setu](https://x.com/upah_setu))
- Ray
- うぽつです ([@up2ds](https://x.com/up2ds))

<a name="コードで協力してくださった方々"></a>
<img src="docs/images/headings/readme/s03.svg" alt="コードで協力してくださった方々" height="40">

<a href="https://github.com/meltype/Meltype/graphs/contributors">
  <img src="https://contrib.rocks/image?repo=meltype/Meltype&max=60" alt="コードで協力してくださった方々">
</a>

<br><br>

<img src="docs/images/headings/develop.svg" alt="開発に参加する" width="480"><br>

不具合の報告、辞書の追加、Pull Request、どれも大歓迎です！

<p align="center">
  <a href="https://github.com/meltype/Meltype/issues/new/choose"><img src="docs/images/cards/contribute-issue.svg" alt="不具合の報告" width="32%"></a>
  <a href="CONTRIBUTING.md#辞書の追加"><img src="docs/images/cards/contribute-dictionary.svg" alt="辞書の追加" width="32%"></a>
  <a href="CONTRIBUTING.md"><img src="docs/images/cards/contribute-code.svg" alt="コードで協力" width="32%"></a>
</p>

- 送り方 → [CONTRIBUTING.md](CONTRIBUTING.md)
- ビルド・仕組み → [docs/dev/DEVELOPMENT.md](docs/dev/DEVELOPMENT.md)
- Android 版のビルド → [android/README.md](android/README.md)
- Mac 版のビルド → [mac/README.md](mac/README.md)、Linux 版 (WSL を含む) のビルド → [linux/README.md](linux/README.md)、TTY 版のビルド → [tui/README.md](tui/README.md)

<br><br>

<a name="コミュニティ応援"></a>
<img src="docs/images/headings/community.svg" alt="コミュニティ・応援" width="480"><br>

使い方の相談や雑談は Discord で！ Meltype を気に入ってもらえたら、GitHub Sponsors で応援していただけると開発の励みになります！

<p align="center">
  <a href="https://discord.gg/y44wBbBgHt"><img src="docs/images/cards/community-discord.svg" alt="Discord" width="40%"></a>
  <a href="https://github.com/sponsors/yksr-melt"><img src="docs/images/cards/support-sponsors.svg" alt="GitHub Sponsors" width="40%"></a>
</p>

<br><br>

<img src="docs/images/headings/stars.svg" alt="Star History" width="480"><br>

<a href="https://www.star-history.com/?repos=meltype%2FMeltype&type=date&legend=top-left">
 <picture>
   <source media="(prefers-color-scheme: dark)" srcset="https://api.star-history.com/chart?repos=meltype/Meltype&type=date&theme=dark&legend=top-left" />
   <source media="(prefers-color-scheme: light)" srcset="https://api.star-history.com/chart?repos=meltype/Meltype&type=date&legend=top-left" />
   <img alt="Star History Chart" src="https://api.star-history.com/chart?repos=meltype/Meltype&type=date&legend=top-left" />
 </picture>
</a>
