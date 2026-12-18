# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# lockedPkgs は flake.lock の nixpkgs (overlay を当てていないもの)。
# mozc-server・llama-server は Core が別のプロセスで起動するので、利用者の pkgs と ABI を揃えなくていい。
# lockedPkgs でビルドすると、利用者の derivation が CI (.github/workflows/nix.yml) と同じになり、Cachix の meltype から取れる
{ lockedPkgs }:
final: prev:
let
  inherit (final) lib;
in
{
  meltypePackages = lib.makeScope final.newScope (self: {
    meltypeVersion =
      let
        m = builtins.match ".*<Version>([^<]+)</Version>.*" (
          builtins.readFile ../src/Directory.Build.props
        );
      in
      if m == null then throw "src/Directory.Build.props に <Version> がありません" else builtins.head m;

    # native/zenzai/zenzai.env の KEY=VALUE。ハッシュは 16 進なので、使うところで SRI にする
    zenzaiEnv = lib.pipe ../native/zenzai/zenzai.env [
      builtins.readFile
      (lib.splitString "\n")
      (map (builtins.match "([A-Z0-9_]+)=(.*)"))
      (lib.filter (m: m != null))
      (map (m: lib.nameValuePair (builtins.elemAt m 0) (builtins.elemAt m 1)))
      builtins.listToAttrs
    ];

    meltype-core = self.callPackage ./meltype-core/package.nix { };
    meltype-settings = self.callPackage ./meltype-settings/package.nix { };
    mozc-server = lockedPkgs.callPackage ./mozc-server/package.nix { };
    llama-server = lockedPkgs.callPackage ./llama-server/package.nix { inherit (self) zenzaiEnv; };
    zenz-model = self.callPackage ./zenz-model/package.nix { };
    meltype-devtools = self.callPackage ./meltype-devtools/package.nix { };
    meltype = self.callPackage ./meltype/package.nix { };
    fcitx5-meltype = self.callPackage ./fcitx5-meltype/package.nix { };
  });

  inherit (final.meltypePackages) fcitx5-meltype;
  ibus-engines = prev.ibus-engines // {
    meltype = final.meltypePackages.meltype;
  };
}
