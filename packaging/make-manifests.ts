// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// 公開版のリリースから、パッケージマネージャーに出すマニフェストを作る (winget・Homebrew)。
//   node packaging/make-manifests.ts <版> [Mac の zip] [Windows のインストーラー (setup.exe)]
//   例: node packaging/make-manifests.ts 1.2.0 dist/Meltype-1.2.0-mac.zip dist/Meltype-1.2.0-setup.exe
//   Homebrew だけ: node packaging/make-manifests.ts 1.2.0 dist/Meltype-1.2.0-mac.zip (release.yml がタグのときに作る)
// ファイルは名前で見分ける (-mac.zip は Mac、-setup.exe は Windows のインストーラー)。
// zip・setup.exe は GitHub のリリース (v<版>) に同じ名前で上げたもの。SHA-256 をここで計算する。
// できたものは dist/manifests/ に置く。出し方は docs/dev/RELEASE.md。
import crypto from "node:crypto";
import fs from "node:fs";
import path from "node:path";

const [version, ...files] = process.argv.slice(2);
const windowsSetup = files.find((file) => file.endsWith("-setup.exe"));
const macZip = files.find((file) => file.endsWith("-mac.zip"));
if (!version || (!windowsSetup && !macZip)) {
  console.error(
    "使い方: node packaging/make-manifests.ts <版> [Mac の zip] [Windows の setup.exe]",
  );
  process.exit(1);
}
const repo = "https://github.com/yksr-melt/Meltype";
const release = `${repo}/releases/download/v${version}`;
const sha256 = (file: string) =>
  crypto.createHash("sha256").update(fs.readFileSync(file)).digest("hex");
const out = path.join("dist", "manifests");
const description =
  "半角/全角を押さずに、日本語と英語をそのまま打てる日本語入力 (英単語は英字のまま、ローマ字は日本語に)";
const write = (file: string, text: string) => {
  fs.mkdirSync(path.dirname(path.join(out, file)), { recursive: true });
  fs.writeFileSync(path.join(out, file), text);
  console.log("作成しました:", path.join(out, file));
};

if (windowsSetup) {
  // --- winget (microsoft/winget-pkgs に Pull Request で出す) ---
  const id = "Yukishiro.Meltype";
  const wingetDir = `winget/manifests/y/Yukishiro/Meltype/${version}`;
  write(
    `${wingetDir}/${id}.yaml`,
    `PackageIdentifier: ${id}
PackageVersion: ${version}
DefaultLocale: ja-JP
ManifestType: version
ManifestVersion: 1.6.0
`,
  );
  // インストーラー (src/Meltype.Setup。このユーザーだけに入れる・管理者権限なし)。Meltype の自動更新と同じインストーラーを使う (issue #367)。
  // 独自のインストーラー (InstallerType: exe) なので、引数を書く。ProductCode は「設定 → アプリ」の項目の名前 (Installer.UninstallKey)
  write(
    `${wingetDir}/${id}.installer.yaml`,
    `PackageIdentifier: ${id}
PackageVersion: ${version}
InstallerType: exe
Scope: user
InstallModes:
  - interactive
  - silent
  - silentWithProgress
InstallerSwitches:
  Silent: /VERYSILENT
  SilentWithProgress: /SILENT
  Log: /LOG="<LOGPATH>"
UpgradeBehavior: install
ProductCode: Meltype
Installers:
  - Architecture: x64
    InstallerUrl: ${release}/${path.basename(windowsSetup)}
    InstallerSha256: ${sha256(windowsSetup).toUpperCase()}
ManifestType: installer
ManifestVersion: 1.6.0
`,
  );
  write(
    `${wingetDir}/${id}.locale.ja-JP.yaml`,
    `PackageIdentifier: ${id}
PackageVersion: ${version}
PackageLocale: ja-JP
Publisher: Yukishiro
PublisherUrl: https://github.com/yksr-melt
PackageName: Meltype
PackageUrl: ${repo}
License: GPL-3.0-or-later
LicenseUrl: ${repo}/blob/main/LICENSE
ShortDescription: ${description}
Tags:
  - ime
  - japanese
  - input-method
  - 日本語入力
ManifestType: defaultLocale
ManifestVersion: 1.6.0
`,
  );
}

// --- Homebrew Cask (このリポジトリを URL 指定の tap として使う) ---
// installer script で zip の中 (Meltype-mac/) の install.sh を動かし、手動インストールと同じこと
// (~/Library/Input Methods に入れる・隔離属性を外す・入力ソースに登録・LaunchServices に登録・GUI のセッションで起動) をする。
// postflight は Homebrew 7.0.0 で非推奨になり、代わりの postflight_steps はサンドボックスの中で動くため、
// 入力ソースへの登録や GUI のセッションでの起動ができない。installer script はサンドボックスの外で動く (#1397)。
// installer は input_method より先に動くので、input_method は使わない。
// uninstall delete: は常に sudo で消すので、ホームの下のアプリは uninstall script で利用者の権限のまま消す。
// --homebrew で、入力ソースを切り替えず、手動で入れたアプリがあれば止め、配置したあとの登録・起動の失敗は
// 警告にする (Homebrew は失敗した installer script が置いたアプリを戻さないため。くわしくは install.sh)。
// 設定アプリ (Meltype Settings.app) は Launchpad に出すので、app で /Applications に入れる (--homebrew の install.sh は入れない)。
if (macZip) {
  const macName = path.basename(macZip);
  write(
    "homebrew/Casks/meltype.rb",
    `cask "meltype" do
  version "${version}"
  sha256 "${sha256(macZip)}"

  url "${release}/${macName.replace(version, "#{version}")}"
  name "Meltype"
  desc "${description}"
  homepage "${repo}"

  livecheck do
    url :url
    strategy :github_latest
  end

  depends_on arch: :arm64
  depends_on macos: :ventura

  app "Meltype-mac/Meltype Settings.app"

  installer script: {
    executable: "Meltype-mac/install.sh",
    args:       ["--homebrew"],
  }

  uninstall launchctl: "io.github.yksr-melt.Meltype.manual",
            quit:      "io.github.yksr-melt.inputmethod.Meltype",
            script:    {
              executable: "/bin/rm",
              args:       ["-rf", "#{Dir.home}/Library/Input Methods/Meltype.app"],
            }

  zap trash: [
    "~/Library/Application Support/Meltype",
    "~/Library/Logs/Meltype.stderr.log",
    "~/Library/Logs/Meltype.stdout.log",
  ]

  caveats <<~EOS
    初めてのときは、システム設定 → キーボード → 入力ソース →「編集…」→「+」→ 日本語 → Meltype を追加してください
    (出てこないときは、ログアウトしてログインし直してください)。
    設定と学習データも消すときは brew uninstall --zap --cask meltype です。
  EOS
end
`,
  );
}
