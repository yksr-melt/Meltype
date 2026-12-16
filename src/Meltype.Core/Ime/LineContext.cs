// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using System.Collections.Immutable;
using System.Collections.Frozen;

namespace Meltype.Ime;

/// <summary>「コード」のアプリで、フォーカスのある入力欄の種類。</summary>
internal enum CodeFocus
{
    /// <summary>コードを書く場所ではない (チャット・AI への質問、設定の画面など)。一般のアプリと同じに扱う。</summary>
    None,
    /// <summary>コードエディター。</summary>
    Editor,
    /// <summary>ターミナル (プロンプトは出力なので、改行のたびに読み直す)。</summary>
    Terminal,
}

/// <summary>
/// コードエディター・ターミナル (アプリの種類が「コード」) の入力欄の種類と、ターミナルのパスワードのプロンプトの判定。
/// キャレットの位置の種類 (コメント・文字列の中か) は <see cref="Libraries.CodeText.CodeText"/> が決める。
/// </summary>
internal static class LineContext
{
    /// <summary>
    /// キャレットより前の文字列の最後の行が、パスワードを尋ねるプロンプトか。コロン (日本語・中国語の訳は全角) で終わり、次のどちらかに当たる。
    /// sudo の訳 ([sudo] %p のパスワード: など 38 言語) は password の訳語がさまざまなので、先頭の「[sudo] 」(セルビア語は「[судо] 」) で見分ける。sudo-rs は「[sudo: authenticate] 」で始まる。
    /// ssh・git (Password for 'https://…':)・PAM・鍵のパスフレーズは password・passphrase (日本語訳はパスワード・パスフレーズ) を含む。
    /// </summary>
    public static bool IsPasswordPrompt(string text)
    {
        var line = text[(text.LastIndexOfAny(['\r', '\n']) + 1)..].TrimEnd();
        if (line.Length == 0 || line[^1] is not (':' or '：')) return false;
        return line.StartsWith("[sudo] ", StringComparison.Ordinal) || line.StartsWith("[sudo: ", StringComparison.Ordinal) || line.StartsWith("[судо] ", StringComparison.Ordinal) ||
            ContainsAny(line, PasswordWords);
    }

    private static readonly ImmutableArray<string> PasswordWords = ["password", "passphrase", "パスワード", "パスフレーズ"];

    private static readonly ImmutableArray<string> ChatWords =
        ["chat", "チャット", "copilot", "claude", "codex", "gemini", "prompt", "プロンプト", "message", "メッセージ", "ask ", "質問", "composer", "agent", "エージェント", "cascade", "assistant", "アシスタント"];

    private static readonly ImmutableArray<string> EditorWords = ["editor", "エディター", "エディタ"];

    private static readonly ImmutableArray<string> TerminalWords = ["terminal", "ターミナル", "端末", "console", "コンソール"];

    // VS Code の検索・コマンドパレット・ファイル名の入力など (英数で打つもの)
    private static readonly ImmutableArray<string> SearchWords = ["search", "検索", "command", "コマンド", "quick", "file name", "ファイル名", "filter", "フィルター", "go to", "移動", "find", "replace", "置換"];

    /// <summary>ターミナルのアプリ (アプリ全体がターミナル)。</summary>
    public static readonly FrozenSet<string> TerminalProcesses =
    [
        with(StringComparer.OrdinalIgnoreCase),
        "WindowsTerminal.exe", "OpenConsole.exe", "conhost.exe", "cmd.exe", "powershell.exe", "pwsh.exe",
        "wezterm-gui.exe", "alacritty.exe", "mintty.exe", "rio.exe",
        "com.apple.Terminal", "com.googlecode.iterm2", "com.github.wez.wezterm", "org.alacritty", "com.mitchellh.ghostty", "net.kovidgoyal.kitty", "dev.warp.Warp-Stable",
        "gnome-terminal-server", "konsole", "kitty", "alacritty", "wezterm-gui", "foot", "ghostty", "xterm", "tilix", "terminator", "xfce4-terminal",
    ];

    /// <summary>エディター以外の入力欄 (チャット・拡張機能の画面) も多い、Electron 製のエディター。</summary>
    private static readonly FrozenSet<string> ElectronEditors = [with(StringComparer.OrdinalIgnoreCase), "Code.exe", "Code - Insiders.exe", "Cursor.exe", "Windsurf.exe", "zed.exe"];

    /// <summary>
    /// 「コード」のアプリで、フォーカスのある入力欄がコードを書く場所か (UI Automation の名前・クラス名から)。
    /// チャット・AI への入力欄 (VS Code の Copilot Chat、Claude Code の画面など) は一般のアプリと同じに扱う。
    /// VS Code などの Electron 製のエディターは入力欄の種類が多いので、エディター・ターミナル・検索と分かるものだけをコードとする。
    /// element は UI Automation で調べた要素 (Windows)。分からなければ、アプリ全体をコードを書く場所とする。
    /// </summary>
    public static CodeFocus ClassifyFocus(string process, Ime.ImeElement? element)
    {
        var name = element?.Name ?? "";
        var className = element?.ClassName ?? "";
        if (ContainsAny(name, ChatWords)) return CodeFocus.None;
        if (TerminalProcesses.Contains(process) || ContainsAny(name, TerminalWords) || className.Contains("TermControl", StringComparison.Ordinal)) return CodeFocus.Terminal;
        if (element is null) return CodeFocus.Editor;
        if (ElectronEditors.Contains(process)) return ContainsAny(name, EditorWords) || ContainsAny(name, SearchWords) ? CodeFocus.Editor : CodeFocus.None;
        return CodeFocus.Editor;
    }

    private static bool ContainsAny(string text, ImmutableArray<string> words)
    {
        foreach (var word in words)
        {
            if (text.Contains(word, StringComparison.OrdinalIgnoreCase)) return true;
        }
        return false;
    }


    /// <summary>ウィンドウのタイトルが文章のファイル (README.md など) を開いているか。コードエディターでも文章なら「一般」として扱う。</summary>
    public static bool IsDocumentTitle(string title)
    {
        foreach (var extension in (ReadOnlySpan<string>)[".md", ".markdown", ".txt", ".rst", ".adoc", ".org", ".tex"])
        {
            var index = title.IndexOf(extension, StringComparison.OrdinalIgnoreCase);
            if (index > 0 && (index + extension.Length == title.Length || !char.IsLetterOrDigit(title[index + extension.Length]))) return true;
        }
        return false;
    }
}
