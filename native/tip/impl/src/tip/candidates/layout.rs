// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 一覧の大きさ・行の位置・描画。

use super::*;

impl Layout {
    pub(super) fn row_height(&self) -> f32 {
        ROW_HEIGHT * self.view.font_scale
    }

    fn typed_height(&self) -> f32 {
        TYPED_HEIGHT * self.view.font_scale
    }

    fn footer_height(&self) -> f32 {
        FOOTER_HEIGHT * self.view.font_scale
    }

    fn suggestion_height(&self) -> f32 {
        if self.view.suggestion.is_empty() { 0.0 } else { self.row_height() + if self.view.candidates.is_empty() { 0.0 } else { 5.0 } }
    }

    /// 候補の行より上 (打ったキー・もしかして) の高さ
    pub(super) fn header_height(&self) -> f32 {
        (if self.view.typed.is_empty() { 0.0 } else { self.typed_height() }) + self.suggestion_height()
    }

    pub(super) fn rows(&self) -> usize {
        (self.view.candidates.len().saturating_sub(self.first)).min(self.visible_rows).min(PAGE - self.first % PAGE)
    }

    fn paged(&self) -> bool {
        self.view.candidates.len() > self.visible_rows
    }

    /// index の候補を出すときの、一番上の候補
    pub(super) fn first_for(&self, index: usize) -> usize {
        index - index % PAGE % self.visible_rows.max(1)
    }

    pub(super) fn measure_rows(&self) -> usize {
        let area = work_area(&win_rect(self.anchor));
        let others = PADDING * 2.0 + self.header_height() + self.footer_height() + if self.view.hint.is_empty() { 0.0 } else { self.typed_height() };
        ((((area.bottom - area.top) as f32 / self.scale - others) / self.row_height()) as usize).clamp(1, PAGE)
    }

    pub(super) fn height(&self) -> f32 {
        // 続きを出しても大きさが変わらないように、全部は出せないときは最大の行数分
        let rows = if self.paged() { self.visible_rows } else { self.view.candidates.len() };
        PADDING * 2.0
            + self.header_height()
            + rows as f32 * self.row_height()
            + if self.paged() { self.footer_height() } else { 0.0 }
            + if self.view.hint.is_empty() { 0.0 } else { self.typed_height() }
    }

    pub(super) fn measure_width(&self) -> f32 {
        let candidate = format(CANDIDATE_FONT_SIZE * self.view.font_scale, self.view.font_family.as_ref());
        let note = format(SMALL_FONT_SIZE * self.view.font_scale, self.view.font_family.as_ref());
        let widest = self
            .view
            .candidates
            .iter()
            .enumerate()
            .map(|(i, c)| {
                let swatch = if self.view.colors.get(i).is_some_and(Option::is_some) { SWATCH_GAP + SWATCH_SIZE } else { 0.0 };
                let note = match self.view.notes.get(i) {
                    Some(Some(n)) if !n.is_empty() => NOTE_GAP + text_width(note.as_ref(), n.as_slice()),
                    _ => 0.0,
                };
                text_width(candidate.as_ref(), c.as_slice()) + swatch + note
            })
            .fold(0.0f32, f32::max);
        let mut width = PADDING * 2.0 + TEXT_INSET + NUMBER_WIDTH + widest + 16.0;
        for (format, text) in [(&candidate, &self.view.suggestion), (&note, &self.view.typed), (&note, &self.view.hint)] {
            if !text.is_empty() {
                width = width.max(PADDING * 2.0 + 12.0 + text_width(format.as_ref(), text.as_slice()) + 16.0);
            }
        }
        // 最大幅が文字と一緒に広がらないと、長い候補が途中で切れる。画面より広いと、右端の注釈が画面の外に出る
        let area = work_area(&win_rect(self.anchor));
        let available = (area.right - area.left) as f32 / self.scale;
        width.max(MIN_WIDTH).min(MAX_WIDTH * self.view.font_scale.max(1.0)).min(available)
    }

    /// DIP の y にある候補
    pub(super) fn hit(&self, y: f32) -> Option<usize> {
        let top = PADDING + self.header_height();
        if y < top {
            return None;
        }
        let row = ((y - top) / self.row_height()) as usize;
        (row < self.rows()).then_some(self.first + row)
    }

    pub(super) fn selected_visible(&self) -> Option<usize> {
        self.view.selected.filter(|&s| s >= self.first && s - self.first < self.rows())
    }

    pub(super) fn paint(&self, target: &ID2D1RenderTarget) {
        let p = Palette::current();
        let candidate = format(CANDIDATE_FONT_SIZE * self.view.font_scale, self.view.font_family.as_ref());
        let note = format(SMALL_FONT_SIZE * self.view.font_scale, self.view.font_family.as_ref());
        let width = self.width;
        unsafe { target.Clear(Some(&p.background)) };
        let mut y = PADDING;
        if !self.view.typed.is_empty() {
            // 打ったキー (設定「打ったキーを表示」): 打ち間違いに気づけるように、小さく出す
            draw_text(
                target,
                note.as_ref(),
                self.view.typed.as_slice(),
                rect_f(PADDING + 12.0, y, width - PADDING - 8.0, y + self.typed_height()),
                p.secondary,
                false,
            );
            y += self.typed_height();
        }
        if !self.view.suggestion.is_empty() {
            // もしかして: アクセントの色で薄く塗った行
            let row = rect_f(PADDING, y, width - PADDING, y + self.row_height());
            fill_rounded(target, row, 4.0, p.suggestion_fill);
            draw_text(
                target,
                candidate.as_ref(),
                self.view.suggestion.as_slice(),
                rect_f(row.left + 12.0, row.top, row.right - 8.0, row.bottom),
                p.accent,
                false,
            );
            y += self.row_height();
            if !self.view.candidates.is_empty() {
                if let Ok(line) = unsafe { target.CreateSolidColorBrush(&p.separator, None) } {
                    unsafe {
                        target.DrawLine(Vector2 { x: PADDING + 4.0, y: y + 2.5 }, Vector2 { x: width - PADDING - 4.0, y: y + 2.5 }, &line, 1.0, None)
                    };
                }
                y += 5.0;
            }
        }
        for index in self.first..self.first + self.rows() {
            let row = rect_f(PADDING, y, width - PADDING, y + self.row_height());
            if self.view.selected == Some(index) {
                fill_rounded(target, row, 4.0, p.selected_fill);
                // 左端のアクセントの縦線 (Windows 11 のリストの選択と同じ形)
                let bar = 16.0;
                let middle = row.top + self.row_height() / 2.0;
                fill_rounded(target, rect_f(row.left, middle - bar / 2.0, row.left + 3.0, middle + bar / 2.0), 1.5, p.accent);
            } else if self.hover == Some(index) {
                fill_rounded(target, row, 4.0, p.hover_fill);
            }
            if self.view.numbered {
                // 数字キーは、本体が 9 件ずつのページの何番目かで選ぶ
                let number: Vec<u16> = (index % PAGE + 1).to_string().encode_utf16().collect();
                draw_text(
                    target,
                    note.as_ref(),
                    &number,
                    rect_f(row.left + TEXT_INSET, row.top, row.left + TEXT_INSET + NUMBER_WIDTH, row.bottom),
                    p.secondary,
                    false,
                );
            }
            let mut note_width = 0.0;
            if let Some(Some(text)) = self.view.notes.get(index).filter(|n| n.as_ref().is_some_and(|n| !n.is_empty())) {
                note_width = text_width(note.as_ref(), text.as_slice());
                draw_text(
                    target,
                    note.as_ref(),
                    text.as_slice(),
                    rect_f(row.right - 10.0 - note_width, row.top, row.right - 6.0, row.bottom),
                    p.secondary,
                    false,
                );
                note_width += NOTE_GAP;
            }
            let left = row.left + TEXT_INSET + NUMBER_WIDTH;
            let mut right = row.right - 8.0 - note_width;
            let text = &self.view.candidates[index];
            if let Some(Some(color)) = self.view.colors.get(index) {
                let x = (left + text_width(candidate.as_ref(), text.as_slice()) + SWATCH_GAP).min(right - SWATCH_SIZE);
                let top = row.top + (self.row_height() - SWATCH_SIZE) / 2.0;
                draw_swatch(target, rect_f(x, top, x + SWATCH_SIZE, top + SWATCH_SIZE), *color, p.secondary);
                right = x - SWATCH_GAP;
            }
            draw_text(target, candidate.as_ref(), text.as_slice(), rect_f(left, row.top, right, row.bottom), p.text, false);
            y += self.row_height();
        }
        if self.paged() {
            y = PADDING + self.header_height() + self.visible_rows as f32 * self.row_height();
            let page: Vec<u16> = format!("{} / {}", self.view.selected.unwrap_or(0) + 1, self.view.candidates.len()).encode_utf16().collect();
            let page_width = text_width(note.as_ref(), &page);
            draw_text(
                target,
                note.as_ref(),
                &page,
                rect_f(width - PADDING - 12.0 - page_width, y, width - PADDING - 8.0, y + self.footer_height()),
                p.secondary,
                false,
            );
            y += self.footer_height();
        }
        if !self.view.hint.is_empty() {
            draw_text(
                target,
                note.as_ref(),
                self.view.hint.as_slice(),
                rect_f(PADDING + 12.0, y, width - PADDING - 8.0, y + self.typed_height()),
                p.secondary,
                false,
            );
        }
    }

    pub(super) fn meaning_format(&self) -> Option<IDWriteTextFormat> {
        let format = format((SMALL_FONT_SIZE + 1.0) * self.view.font_scale, self.view.font_family.as_ref())?;
        unsafe { format.SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_NEAR) }.ok()?;
        Some(format)
    }

    /// 意味の窓の大きさ (DIP)
    pub(super) fn meaning_size(&self) -> (f32, f32) {
        let metrics = self.meaning_format().zip(factories()).and_then(|(format, f)| unsafe {
            format.SetWordWrapping(DWRITE_WORD_WRAPPING_WRAP).ok()?;
            let layout = f.dwrite.CreateTextLayout(self.view.meaning.as_slice(), &format, MEANING_MAX_WIDTH, 2000.0).ok()?;
            let mut metrics = windows::Win32::Graphics::DirectWrite::DWRITE_TEXT_METRICS::default();
            layout.GetMetrics(&mut metrics).ok()?;
            Some(metrics)
        });
        metrics.map_or((24.0, 20.0), |m| (m.widthIncludingTrailingWhitespace + 24.0, m.height + 20.0))
    }
}
