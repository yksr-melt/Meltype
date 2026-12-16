# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# NixOS と、home-manager で nixpkgs の fcitx5 を使う人向けの Meltype。このコミットのソースからビルドする。
# Nix 式は nix/ (構成は nix/AGENTS.md)。
{
  description = "Meltype: 半角/全角 を押さずに日本語と英語を打ち分ける日本語入力";

  inputs.nixpkgs.url = "github:NixOS/nixpkgs/nixos-unstable";

  outputs =
    { self, nixpkgs }:
    let
      inherit (nixpkgs) lib;
      # .NET の NativeAOT と Mozc の Bazel のビルドを確かめた CPU (.github/workflows/nix.yml)
      systems = [
        "x86_64-linux"
        "aarch64-linux"
      ];
      forAllSystems =
        f: lib.genAttrs systems (system: f (nixpkgs.legacyPackages.${system}.extend self.overlays.default));
    in
    {
      # fcitx5 のアドオンは、それを読む fcitx5 と同じ pkgs でビルドしないと ABI がずれる。利用者は overlay を当てた pkgs から使う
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

      # パッケージのビルドで upstream のテスト (fcitx5-meltype は fcitx5 の ctest、meltype は IBus の linux/tests) が走る。
      # meltype-devtools はテストを持たないが、Discord の bot が Cachix の meltype から取るので、nix.yml にビルドさせるためにここに入れる
      checks = forAllSystems (pkgs: {
        inherit (pkgs.meltypePackages) meltype fcitx5-meltype meltype-devtools;
      });

      formatter = forAllSystems (pkgs: pkgs.nixfmt-tree);
    };
}
