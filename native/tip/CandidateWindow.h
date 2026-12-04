// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors
//
// 変換の候補の一覧 (Windows 11 の Microsoft IME に近い見た目)。アプリのプロセスの中に出す、フォーカスを奪わないウィンドウ。
// 候補を自分で描くアプリ (UILess。ゲームなど) には、TSF の UI Element (ITfCandidateListUIElement) として候補を渡し、窓は出さない。

#pragma once

#include <functional>
#include <string>
#include <vector>

#include "Globals.h"

namespace meltype {

struct CandidateView {
    std::vector<std::wstring> candidates;
    std::vector<std::wstring> notes;   // 候補ごとの注釈 (英訳など)。無ければ空
    std::vector<std::wstring> colors;  // 候補ごとの色見本 (#rrggbbaa)。無ければ空
    int selected = -1;
    std::wstring suggestion;  // もしかして (無ければ空)
    std::wstring meaning;     // 選んでいる候補の意味 (無ければ空)
    float fontScale = 1.0f;
    std::wstring fontFamily;  // 空ならシステムの既定フォント
    bool numbered = false;    // 番号を出すか (数字キーで選べる一覧)
    std::wstring typed;       // 打ったキー (ローマ字。出さないなら空)
    std::wstring hint;        // 案内 (無ければ空)
    UINT meaningMs = 0;       // 選んでいる候補で止まってから意味を出すまで
};

class CandidateWindow {
public:
    using SelectHandler = std::function<void(int index)>;

    // threadMgr: UI Element を出すスレッドの ITfThreadMgr
    CandidateWindow(ITfThreadMgr* threadMgr, SelectHandler onSelect);
    ~CandidateWindow();
    CandidateWindow(const CandidateWindow&) = delete;
    CandidateWindow& operator=(const CandidateWindow&) = delete;

    // anchor は選んでいる文節の画面上の四角形。その左下に出す (画面からはみ出すなら上)。
    // アプリが候補を自分で描くなら (BeginUIElement の show が FALSE)、窓は出さずに UI Element の更新だけを知らせる
    void Show(const CandidateView& view, const RECT& anchor);
    void Hide();
    bool Visible() const;

    struct Impl;

private:
    Impl* impl_;
};

}  // namespace meltype
