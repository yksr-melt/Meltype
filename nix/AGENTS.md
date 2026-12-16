# Nix のパッケージ

`overlay.nix` の `meltypePackages` (scope) に部品のパッケージを並べ、`meltype/package.nix` が `linux/build.sh` の出力 (fcitx5/ を除く) と同じ形に組み立てて `linux/stage.sh` で並べる。fcitx5 のアドオン (`fcitx5-meltype`) は別のパッケージで、`linux/fcitx5/CMakeLists.txt` の install() で fcitx5 のアドオンの決まりの場所に置く。ほかの配置は `stage.sh` だけに書き、Nix 側で配置を書かない。

- 部品のソースは `lib.fileset` でリポジトリの一部だけを渡す。部品が新しくリポジトリのほかの場所のファイルを読むようになったら、その `package.nix` の fileset に足す (足さないとビルドが失敗する)。
- flake は git が追跡しているファイルしか見ない。新しく作ったファイルは `git add` してからビルドする。
- `deps.json` (NuGet の lock) は、PackageReference のほか、.NET の SDK の版を上げたとき (`.github/workflows/dotnet-update.yml`) も作り直しが要ることがある。コマンドは各 `package.nix` の先頭。`nix.yml` は Core・設定アプリを変えた PR では走らないので、作り直し漏れ (Dependabot の PR を含む) は main の `nix` の失敗で分かる。
- 版とハッシュは `native/zenzai/zenzai.env` と `native/mozc/MOZC_COMMIT`・`MOZC_COMMIT.hash.nix` から読む。
- `llama-server/package.nix` は nixpkgs の `llama-cpp` の `overrideAttrs` なので、nixpkgs の `llama-cpp` の式が変わると壊れることがある。
- aarch64-linux は `.github/workflows/nix.yml` の `ubuntu-24.04-arm` で確かめる。
