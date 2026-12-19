<p align="center">
  <img src="images/logo.png" alt="Meltype" width="360">
</p>

<a name="meltype-for-linux"></a>

# Meltype for Linux

<p align="center"><b>雪解けのように、半角/全角の壁を溶かす日本語入力。</b></p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><img src="https://img.shields.io/github/v/release/meltype/Meltype?color=5ec4f0" alt="release"></a>
  <img src="https://img.shields.io/badge/Linux-IBus%20%2F%20fcitx5-7a96f0?logo=linux&logoColor=white" alt="IBus / fcitx5">
</p>

<p align="center">
  <a href="https://github.com/meltype/Meltype/releases/latest"><b>ダウンロード</b></a>
  &nbsp;·&nbsp;
  <a href="../README.md">トップの README</a>
  &nbsp;·&nbsp;
  <a href="https://github.com/meltype/Meltype/issues/new/choose">不具合の報告・提案</a>
</p>

<p align="center">
  <a href="WINDOWS.md"><img src="images/cards/os-windows.svg" alt="Windows" width="30%"></a>
  <a href="MACOS.md"><img src="images/cards/os-mac.svg" alt="Mac" width="30%"></a>
  <a href="LINUX.md"><img src="images/cards/os-linux.svg" alt="Linux" width="30%"></a>
</p>

Linux 版のインストール・設定・困ったときの説明です。IBus と fcitx5 で動きます。キー操作と、どの OS でも共通の機能は [USAGE.md](USAGE.md) にあります。GUI の無いコンソールで使う端末版は [TTY.md](TTY.md) にあります。

<a name="動く環境"></a>

## 動く環境

- Ubuntu 24.04・Debian・Fedora 44・AlmaLinux 9 などの RHEL 9 系 (x86_64 / ARM64)
- Arch Linux (x86_64)
- Flathub の fcitx5 (`org.fcitx.Fcitx5`) の Flatpak を使う環境 (SteamOS など。x86_64 / ARM64)
- glibc 2.34 以降、ICU。IBus は Python 3.9 以降と PyGObject も使います (パッケージから入れると依存関係も入ります)
- 入力の仕組みが IBus (GNOME、Ubuntu の標準) か fcitx5 (KDE など) のもの

fcitx5 のアドオンは、`.deb` は Ubuntu 24.04 の fcitx5 5.1、`.rpm` は Fedora 44 の fcitx5 5.1、Arch Linux のパッケージはリリースした時点の Arch Linux の fcitx5、Flatpak はリリースした時点の Flathub の fcitx5 で作っています。版が大きく違う fcitx5 では動かないことがあります。

GUI の無いコンソールでは、端末版 `meltype-tty` を使います。[TTY.md](TTY.md) を見てください。

<a name="インストール"></a>

## インストール

Ubuntu・Debian は apt で、Fedora と RHEL 9 系は dnf で、Arch Linux は pacman で、NixOS は flake で、fcitx5 を Flatpak で使う環境は Flatpak で入れます。IBus と fcitx5 の両方に入れます (RHEL 9 系は IBus だけ、Flatpak は fcitx5 だけ)。

以前の版の zip にあった `install.sh` / `uninstall.sh`（後の `*-legacy.sh`）は廃止しました。今後の zip にはインストール・アンインストール用スクリプトを同梱しません。以前のスクリプトで入れた人も、先に外す必要はありません。apt / dnf で入れると、旧スクリプトが配置したファイルはパッケージのものに置き換わり、apt / dnf で外すときにまとめて消えます。

<a name="ubuntu--debian"></a>

### Ubuntu / Debian

apt リポジトリから入れると、以後 `sudo apt update && sudo apt upgrade` で更新できます。初回だけ、公開鍵とリポジトリを登録します。

```bash
sudo install -d -m 0755 /etc/apt/keyrings
curl -fsSL https://pkg.meltype.moe/apt/meltype-archive-key.asc | sudo tee /etc/apt/keyrings/meltype-archive-key.asc >/dev/null
sudo chmod 0644 /etc/apt/keyrings/meltype-archive-key.asc
sudo tee /etc/apt/sources.list.d/meltype.sources >/dev/null <<'EOF'
Types: deb
URIs: https://pkg.meltype.moe/apt
Suites: stable
Components: main
Architectures: amd64 arm64
Signed-By: /etc/apt/keyrings/meltype-archive-key.asc
EOF
sudo apt update
sudo apt install meltype
```

リポジトリを登録せずに入れるときは、[Releases](https://github.com/meltype/Meltype/releases/latest) から CPU に合う `.deb` (x86_64 は `meltype_<version>_amd64.deb`、ARM64 は `meltype_<version>_arm64.deb`) をダウンロードして、次のコマンドでインストールします。

```bash
sudo apt install ./meltype_<version>_amd64.deb
```

IBus の部品は「おすすめ」なので、ふつうは一緒に入ります。

<a name="fedora"></a>

### Fedora

dnf リポジトリから入れると、以後 `sudo dnf upgrade` で更新できます。初回だけ、リポジトリを登録します (公開鍵は最初のインストールのときに確認を求められます)。

```bash
sudo dnf config-manager addrepo --from-repofile=https://pkg.meltype.moe/rpm/meltype.repo
sudo dnf install meltype
```

AlmaLinux 9・Rocky Linux 9 などの RHEL 9 系では、リポジトリを次のコマンドで登録します。

```bash
sudo dnf install dnf-plugins-core
sudo dnf config-manager --add-repo https://pkg.meltype.moe/rpm/meltype.repo
sudo dnf install meltype
```

fcitx5 のアドオンは別のパッケージ `meltype-fcitx5` です。fcitx5 が入っていれば、dnf が `meltype` と一緒に入れます。

リポジトリを登録せずに入れるときは、[Releases](https://github.com/meltype/Meltype/releases/latest) から CPU に合う `.rpm` (x86_64 は `meltype-<version>-1.x86_64.rpm`、ARM64 は `meltype-<version>-1.aarch64.rpm`) をダウンロードして、次のコマンドでインストールします。fcitx5 で使うときは、`meltype-fcitx5-<version>-1.x86_64.rpm` も一緒に入れます。

```bash
sudo dnf install ./meltype-<version>-1.x86_64.rpm
sudo dnf install ./meltype-<version>-1.x86_64.rpm ./meltype-fcitx5-<version>-1.x86_64.rpm  # fcitx5 で使うとき
```

<a name="arch-linux"></a>

### Arch Linux

pacman のリポジトリから入れると、以後 `sudo pacman -Syu` で更新できます。初回だけ、公開鍵を取り込み、リポジトリを `/etc/pacman.conf` に登録します。公開鍵のフィンガープリントは `6841 1765 5A8D 1861 B301  E549 A8D0 AA87 CA89 20F5` です。

```bash
curl -fsSL https://pkg.meltype.moe/arch/meltype-archive-key.asc | sudo pacman-key --add -
sudo pacman-key --lsign-key 684117655A8D1861B301E549A8D0AA87CA8920F5
sudo tee -a /etc/pacman.conf >/dev/null <<'EOF'

[meltype]
Server = https://pkg.meltype.moe/arch/$arch
EOF
sudo pacman -Syu meltype
```

以前の版の zip のファイルを手で置いていた・`install.sh` で入れていたときは、pacman がファイルの衝突で止まります。そのときは、次のコマンドでパッケージのファイルに置き換えます。

```bash
sudo pacman -Syu --overwrite '/opt/meltype/*,/usr/bin/meltype-settings,/usr/share/applications/ibus-setup-meltype.desktop,/usr/share/ibus/component/meltype.xml,/usr/lib/fcitx5/meltype.so,/usr/share/fcitx5/*/meltype.conf' meltype
```

リポジトリを登録せずに入れるときは、[Releases](https://github.com/meltype/Meltype/releases/latest) から `meltype-<version>-1-x86_64.pkg.tar.zst` をダウンロードして、次のコマンドでインストールします。

```bash
sudo pacman -U ./meltype-<version>-1-x86_64.pkg.tar.zst
```

IBus と fcitx5 は依存に入れていないので、使う方 (`ibus` か `fcitx5`) を入れておきます。

<a name="nixos--home-manager"></a>

### NixOS / home-manager

このリポジトリの flake の overlay を当てて、NixOS の `i18n.inputMethod` に足します。overlay は利用者の nixpkgs でビルドするので、nixpkgs は nixos-unstable を使います (安定版の channel では、.NET の式が古くてビルドできないことがあります)。

Mozc と llama.cpp はビルドに 30 分ほどかかるので、ビルド済みのものを Cachix の `meltype` から取れるようにしておきます。

```nix
# flake.nix の inputs (リリースの版に固定するときは github:meltype/Meltype/v<version>)
meltype.url = "github:meltype/Meltype";
```

```nix
# NixOS の設定
nixpkgs.overlays = [ inputs.meltype.overlays.default ];

nix.settings = {
  extra-substituters = [ "https://meltype.cachix.org" ];
  extra-trusted-public-keys = [ "meltype.cachix.org-1:6ebYVEN5YbzCI65/He8QbjiSzZPI7tkwni3E3kky9ao=" ];
};

# fcitx5 のとき
i18n.inputMethod = {
  enable = true;
  type = "fcitx5";
  fcitx5.addons = [ pkgs.fcitx5-meltype ];
};

# IBus のとき
i18n.inputMethod = {
  enable = true;
  type = "ibus";
  ibus.engines = [ pkgs.ibus-engines.meltype ];
};
```

home-manager では、overlay を当てて、上の fcitx5 のときと同じ `i18n.inputMethod` を書きます。NixOS 以外で Cachix の `meltype` を使うには、`/etc/nix/nix.conf` に次を書いて nix-daemon を再起動します (home-manager の `nix.settings` に書いたものは、nix-daemon の `trusted-users` に入っていないと使われません)。

```
extra-substituters = https://meltype.cachix.org
extra-trusted-public-keys = meltype.cachix.org-1:6ebYVEN5YbzCI65/He8QbjiSzZPI7tkwni3E3kky9ao=
```

NixOS 以外では、home-manager が入れる nixpkgs の fcitx5 で動きます (ディストリビューションの fcitx5 は、Nix で入れたアドオンを読めません)。

<a name="fcitx5-の-flatpak-steamos-など"></a>

### fcitx5 の Flatpak (SteamOS など)

Flathub の fcitx5 (`org.fcitx.Fcitx5`) を使う環境では、fcitx5 の Flatpak の extension `org.fcitx.Fcitx5.Addon.Meltype` を入れます。Flatpak のリポジトリから入れると、以後 `flatpak update` で更新できます。初回だけ、リポジトリを登録します。

```bash
flatpak install flathub org.fcitx.Fcitx5  # fcitx5 の Flatpak をまだ入れていなければ
flatpak remote-add --if-not-exists meltype https://pkg.meltype.moe/flatpak/meltype.flatpakrepo
flatpak install meltype org.fcitx.Fcitx5.Addon.Meltype
```

リポジトリを登録せずに入れるときは、[Releases](https://github.com/meltype/Meltype/releases/latest) から CPU に合う `.flatpak` (x86_64 は `meltype-<version>-x86_64.flatpak`、ARM64 は `meltype-<version>-aarch64.flatpak`) をダウンロードして、次のコマンドでインストールします。この入れ方では `flatpak update` で更新されません。

```bash
flatpak install ./meltype-<version>-x86_64.flatpak
```

Meltype は fcitx5 の Flatpak のサンドボックスの中で動きます。ほかの入れ方と次の点が違います。

- アプリの一覧に「Meltype」は出ません。設定は、fcitx5 のトレイのメニューの「Meltype の設定…」か、fcitx5 の設定の Meltype の「設定」で開きます
- 設定と学習データは `~/.var/app/org.fcitx.Fcitx5/data/Meltype` にあります。ほかの入れ方の Meltype (`~/.local/share/Meltype`) とは共有しません
- `config.json` の `"ZenzaiServerPath"`・`"ZenzaiModelPath"` には、サンドボックスの中から見える場所 (`~/.var/app/org.fcitx.Fcitx5/` の下など) を書きます

<a name="以前の-url-で登録した人"></a>

### 以前の URL で登録した人

リポジトリの URL が `https://yksr-melt.github.io/Meltype/` から `https://pkg.meltype.moe/` に変わりました。以前の URL のままだと更新が届かないので、一度だけ次のコマンドで書き換えます。公開鍵は変わっていません。

```bash
# Ubuntu / Debian
sudo sed -i 's#yksr-melt.github.io/Meltype#pkg.meltype.moe#' /etc/apt/sources.list.d/meltype.sources
sudo apt update && sudo apt upgrade

# Fedora・RHEL 9 系
sudo sed -i 's#yksr-melt.github.io/Meltype#pkg.meltype.moe#' /etc/yum.repos.d/meltype.repo
sudo dnf upgrade --refresh
```

<a name="ほかのディストリビューション"></a>

### ほかのディストリビューション

ほかのディストリビューション向けのパッケージはまだありません。パッケージを作るときは、[Releases](https://github.com/meltype/Meltype/releases/latest) の `Meltype-<version>-linux.zip` (ARM64 は `Meltype-<version>-linux-arm64.zip`) を展開したフォルダーを、同じ版のソースの [linux/stage.sh](../linux/stage.sh) でパッケージの中身として並べます。使い方は `stage.sh` の先頭にあります。zip の fcitx5 のアドオン (`fcitx5/meltype.so`) は Ubuntu 24.04 の fcitx5 向けなので、そのディストリビューションの fcitx5 に対してビルドし直したものに差し替えます。Arch Linux のパッケージの [linux/pacman/PKGBUILD](../linux/pacman/PKGBUILD) が、この手順で作る例です。
ソースからビルドする方法は [linux/README.md](../linux/README.md) にあります。

<a name="ibus-のとき"></a>

### IBus のとき

1. いったんログアウトしてログインし直す
2. 設定 → キーボード → 入力ソース →「+ 入力ソースを追加」→ 日本語 → Meltype を追加
3. 画面右上の入力ソースのメニュー (または <kbd>Super</kbd> + <kbd>Space</kbd>) で Meltype を選ぶ

<a name="fcitx5-のとき"></a>

### fcitx5 のとき

1. いったんログアウトしてログインし直す (動いている fcitx5 は、起動し直すまで新しい Meltype を読み込みません)
2. fcitx5 の設定 (`fcitx5-configtool`) →「入力メソッド」で Meltype を追加する
3. <kbd>Ctrl</kbd> + <kbd>Space</kbd> などで Meltype に切り替える

<a name="更新"></a>

## 更新

「Meltype」の設定の「更新」→「今すぐ更新を確認」で、新しい版が出ているか確かめられます。新しい版は、入れたときのパッケージマネージャーで入れます (「今すぐ更新を確認」も、入れ方に合ったコマンドを出します)。

| 入れ方 | 更新のコマンド |
| --- | --- |
| apt | `sudo apt update && sudo apt upgrade` |
| dnf | `sudo dnf upgrade` |
| pacman | `sudo pacman -Syu` |
| Flatpak | `flatpak update` |
| NixOS / home-manager | flake.nix のあるフォルダーで `nix flake update meltype` を実行し、NixOS (home-manager) の設定を作り直す |

リポジトリを登録せずにファイルから入れたときは、[Releases](https://github.com/meltype/Meltype/releases/latest) から新しいファイルをダウンロードして、入れたときと同じコマンドで入れます。

<a name="使い方"></a>

## 使い方

<kbd>半角/全角</kbd> で英数と日本語を切り替えます。<kbd>英数</kbd>・<kbd>無変換</kbd> で英数に、<kbd>ひらがな/カタカナ</kbd>・<kbd>変換</kbd> で日本語になります。切り替えたときは、入力位置の近くに「あ」か「A」を少しの間出します。入力欄に入ったときも出すには、設定 `ModeIndicator` を `OnSwitchAndFocus` にします。

設定は、アプリの一覧の「Meltype」か、IBus のパネル・fcitx5 のトレイのメニューの「Meltype の設定…」で変えられます。

かな漢字変換は、同梱の Mozc で行います。Zenzai (llama.cpp の llama-server と zenz-v3.2-small、同梱) で、キャレットの前の文を文脈にして変換します (既定で ON。CPU で計算します)。CPU の負荷が気になるときは、設定の「Zenzai を使う」を OFF にしてください。自分の llama-server・モデルを使うときは、`config.json` の `"ZenzaiServerPath"`・`"ZenzaiModelPath"` に場所を書きます。

設定「カッコを打ったら中にカーソルを移動」が ON のとき、`「」`・`（）`・`()`・`“”`・`''` などの空の括弧・引用符を <kbd>Enter</kbd> で確定すると、改行せず括弧の中へ移ります。

ユーザー辞書・定型文・学習データも「Meltype」で扱います。Meltype を初めて起動したときは、使い方を出します (「Meltype」の最初のページの「使い方…」でまた開けます)。更新したあとに Meltype が最初に起動したときは、その版のリリースノートを一度だけ出します。あとから見るときは、「Meltype」の最初のページの「リリースノート…」から開けます。自動で出すかは、設定の「更新」→「更新後にリリースノートを表示する」か、リリースノートの画面の「今後表示しない」で変えられます。設定と学習データは `~/.local/share/Meltype` (Flatpak は `~/.var/app/org.fcitx.Fcitx5/data/Meltype`) にあります。

<a name="困ったとき"></a>

## 困ったとき

IBus でパスワード欄や PIN 欄として通知された欄は、パスワードを表示してもフォーカスが外れるまで変換しません。最初から通常の欄として通知される場合は判別できません。

不具合は、「Meltype」の最初のページの「不具合の報告・提案」から報告できます (Meltype の版と実行環境が入ります)。どのアプリで・何と打って・どうなったか (できればスクリーンショットも) を教えてください。

設定「ファイルにログを書く」を ON にしてから操作し、「Meltype」の「打鍵数・ログ」→「ログ」→「コピー」で、ログも貼り付けてもらえるとさらに助かります。入力した文字は設定「ログに入力した文字を残す」が ON のときだけ残ります。アプリ名なども含まれるので、中身を確認し、見られて困る部分を消してから送ってください。

IBus で動かないときは、端末で次を実行してから操作すると、エラーが表示されます。表示された内容を送ってください (終わるときは <kbd>Ctrl</kbd> + <kbd>C</kbd>)。

```bash
ibus restart
sleep 2
pkill -f ibus-engine-meltype || true
/opt/meltype/ibus-engine-meltype
```

「Meltype」が開かないときは、`~/.local/share/Meltype/crash.log` (Flatpak は `~/.var/app/org.fcitx.Fcitx5/data/Meltype/crash.log`) の内容を送ってください。

fcitx5 では、ログアウト・ログイン後も動かなければ、fcitx5 の設定に Meltype が追加されているか、IBus と fcitx5 を同時に使っていないかを確かめてください。

入れた後に入力ソースの一覧に Meltype が出てこないときは、いったんログアウトしてログインし直してください。

<a name="アンインストール"></a>

## アンインストール

Ubuntu / Debian は `sudo apt remove meltype`、Fedora・RHEL 9 系は `sudo dnf remove meltype meltype-fcitx5`、Arch Linux は `sudo pacman -R meltype`、Flatpak は `flatpak uninstall org.fcitx.Fcitx5.Addon.Meltype` で外します。Fedora・RHEL 9 系で fcitx5 のアドオンを入れていなければ `meltype` だけを指定します。設定と学習データ `~/.local/share/Meltype` (Flatpak は `~/.var/app/org.fcitx.Fcitx5/data/Meltype`) は残るので、要らなければ消してください。Flatpak のリポジトリの登録は `flatpak remote-delete meltype` で消します。
