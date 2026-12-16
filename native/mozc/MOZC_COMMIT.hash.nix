# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Nix のパッケージ (nix/mozc-server/package.nix) が MOZC_COMMIT の Mozc をビルドするときの、固定出力のハッシュ。
# src は Mozc のソース (submodule を含む)、vendor は Bazel の依存を bazel vendor で取ったもの (CPU によらず同じ)。
# MOZC_COMMIT を上げたら、両方を更新する: 両方を "" にして nix build .#mozc-server を 2 回実行し、
# そのたびに hash mismatch の got: の値を、src・vendor の順に入れる。
{
  src = "sha256-YXjr4lZbs4uw8RZJ233FeyAtdzT7cfjil6+HNZ/ASv0=";
  vendor = "sha256-oc9aVYSQD4MHQ1yIg2N7WyQCEq1IcH0LOooRXVc369M=";
}
