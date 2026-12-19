# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# NixOS や home-manager で nixpkgs の fcitx5 を使う人向け。
# このコミットのソースからビルドする。
# Nix 式は nix/ に配置する (構成は nix/AGENTS.md)。
{
  description = "Meltype: 半角/全角 を押さずに日本語と英語を打ち分ける日本語入力";

  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";

  outputs =
    { self, nixpkgs }:
    let
      inherit (nixpkgs) lib;
      # .NET NativeAOT と Mozc (Bazel) のビルドを検証済みの CPU アーキテクチャ (.github/workflows/nix.yml)
      systems = [
        "x86_64-linux"
        "aarch64-linux"
      ];
      forAllSystems =
        f: lib.genAttrs systems (system: f (nixpkgs.legacyPackages.${system}.extend self.overlays.default));
    in
    {
      # ABI の不一致を防ぐため、fcitx5 とそのアドオンは同じ pkgs でビルドする。
      # 利用者は overlay を適用した pkgs を使う。
      overlays.default =
        final: prev:
        import ./nix/overlay.nix {
          lockedPkgs = nixpkgs.legacyPackages.${final.stdenv.hostPlatform.system};
        } final prev;

      packages = forAllSystems (
        pkgs:
        lib.filterAttrs (_: lib.isDerivation) pkgs.meltypePackages
        // {
          default = pkgs.meltypePackages.meltype;
        }
      );

      # パッケージのビルド時にテストを実行する。
      # fcitx5-meltype は fcitx5 の ctest、meltype は IBus の linux/tests を使う。
      # meltype-devtools はテストを持たないが、Discord bot が Cachix から取得するため、
      # nix.yml のビルド対象に含める。
      checks = forAllSystems (pkgs: {
        inherit (pkgs.meltypePackages) meltype fcitx5-meltype meltype-devtools;
      });

      formatter = forAllSystems (pkgs: pkgs.nixfmt-tree);
    };
}
