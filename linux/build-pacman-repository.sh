#!/usr/bin/env bash
# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) 2026 Meltype Contributors
#
# Build a signed, single-version pacman repository for https://pkg.meltype.moe.
# Signs the packages and the repository databases with the same key as the apt repository.
# Usage: APT_SIGNING_KEY_B64=... APT_SIGNING_KEY_PASSPHRASE=... \
#        bash linux/build-pacman-repository.sh <site-root> <.pkg.tar.zst>...
# Takes meltype for x86_64 only (linux.yml has no aarch64 Arch Linux container to build it in).
# Needs: pacman (repo-add), bsdtar, gpg
set -euo pipefail

if [[ $# -lt 2 ]]; then
  echo "Usage: $0 <output root> <.pkg.tar.zst>..." >&2
  exit 2
fi

site_root="$1"
shift
expected=(meltype.x86_64)
declare -A packages_found=()
arch_root="$site_root/arch"
rm -rf "${arch_root:?}"
mkdir -p "$arch_root"

for pkg in "$@"; do
  if [[ ! -f "$pkg" ]]; then
    echo "Error: package not found: $pkg" >&2
    exit 1
  fi
  pkginfo="$(bsdtar -xOqf "$pkg" .PKGINFO)"
  name="$(sed -n 's/^pkgname = //p' <<< "$pkginfo")"
  architecture="$(sed -n 's/^arch = //p' <<< "$pkginfo")"
  package="$name.$architecture"
  if [[ " ${expected[*]} " != *" $package "* ]]; then
    echo "Error: unexpected package: $package ($pkg)." >&2
    exit 1
  fi
  if [[ -n "${packages_found[$package]:-}" ]]; then
    echo "Error: duplicate package for $package." >&2
    exit 1
  fi
  packages_found["$package"]=1
  mkdir -p "$arch_root/$architecture"
  cp "$pkg" "$arch_root/$architecture/"
done

for package in "${expected[@]}"; do
  if [[ -z "${packages_found[$package]:-}" ]]; then
    echo "Error: missing package for $package." >&2
    exit 1
  fi
done

if [[ -z "${APT_SIGNING_KEY_B64:-}" ]]; then
  echo "Error: set the APT_SIGNING_KEY_B64 environment variable." >&2
  exit 1
fi

gpg_home="$(mktemp -d)"
chmod 700 "$gpg_home"
trap 'rm -rf "$gpg_home"' EXIT
export GNUPGHOME="$gpg_home"
printf '%s' "$APT_SIGNING_KEY_B64" | base64 --decode | gpg --batch --import

fingerprint="$(gpg --batch --with-colons --list-secret-keys | awk -F: '$1 == "sec" { want = 1; next } want && $1 == "fpr" { print $10; exit }')"
if [[ -z "$fingerprint" ]]; then
  echo "Error: no private signing key was found in APT_SIGNING_KEY_B64." >&2
  exit 1
fi
# Users trust the key by the fingerprint written in docs/LINUX.md (pacman-key --lsign-key), so a different key must not be published.
documented="$(sed -n 's/.*pacman-key --lsign-key \([0-9A-F]*\).*/\1/p' "$(dirname "$0")/../docs/LINUX.md")"
if [[ "$documented" != "$fingerprint" ]]; then
  echo "Error: the signing key $fingerprint differs from the fingerprint in docs/LINUX.md ($documented)." >&2
  exit 1
fi
gpg --batch --armor --export "$fingerprint" > "$arch_root/meltype-archive-key.asc"

sign() {
  gpg --batch --yes --pinentry-mode loopback \
    --passphrase "${APT_SIGNING_KEY_PASSPHRASE:-}" --local-user "$fingerprint" \
    --detach-sign --output "$1.sig" "$1"
}

for dir in "$arch_root"/*/; do
  # Sign the packages before repo-add, which embeds each .sig into the database.
  # repo-add --sign is not used because it runs gpg without a way to pass the passphrase.
  for pkg in "$dir"meltype-*.pkg.tar.zst; do
    sign "$pkg"
  done
  repo-add "${dir}meltype.db.tar.gz" "$dir"meltype-*.pkg.tar.zst
  # pacman downloads meltype.db and meltype.files, which repo-add makes as symlinks to the .tar.gz files.
  # Replace them with the files because R2 has no symlinks.
  for db in meltype.db meltype.files; do
    mv -f "$dir$db.tar.gz" "$dir$db"
    sign "$dir$db"
  done
done

echo "Signed pacman repository created at $arch_root"
