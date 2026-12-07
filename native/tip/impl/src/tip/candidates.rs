// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 候補の一覧。Windows 11 の Microsoft IME に寄せた見た目:
//!   角丸 (DWM)、ライト / ダークは Windows の設定に合わせる、縦 1 列で番号 + 候補、
//!   選んでいる行は背景を薄く塗って左端にアクセントの縦線、9 個ずつのページ。
//! 打ったキーと「もしかして」は一覧の上に、候補の意味は少し止まったら一覧の右に出す。
//! Meltype キーボードの変換ボックス (src/Meltype.Windows の CompositionWindow) は別の実装なので、見た目を変えたら両方を直す。
//!
//! 候補の一覧は、TSF の UI Element (ITfCandidateListUIElement) として ITfUIElementMgr にも知らせる。
//! 候補を自分で描くアプリ (UILess。ゲームなど) は、GUID_TFCAT_TIPCAP_UIELEMENTENABLED の IME だけを有効にし (stub の Dll.cpp)、
//! BeginUIElement で窓を出さないように答えて、候補をこの UI Element から読む。そのときは窓を出さない。
//!
//! ウィンドウ関数は SetWindowPos などの中から同期で呼ばれるので、状態 (RefCell) を借りたまま Win32 のウィンドウの関数を呼ばない。

use std::cell::RefCell;
use std::rc::{Rc, Weak};
use std::sync::OnceLock;

use windows::Win32::Foundation::{COLORREF, E_FAIL, E_INVALIDARG, E_NOTIMPL, HWND, LPARAM, LRESULT, RECT, S_FALSE, WPARAM};

/// TrackMouseEvent の TME_LEAVE が送る
const WM_MOUSELEAVE: u32 = 0x02A3;
use windows::Win32::Graphics::Direct2D::Common::{D2D_RECT_F, D2D_SIZE_U, D2D1_COLOR_F};
use windows::Win32::Graphics::Direct2D::{
    D2D1_DRAW_TEXT_OPTIONS_CLIP, D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT, D2D1_FACTORY_TYPE_MULTI_THREADED, D2D1_HWND_RENDER_TARGET_PROPERTIES,
    D2D1_RENDER_TARGET_PROPERTIES, D2D1_ROUNDED_RECT, D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE, D2D1CreateFactory, ID2D1Factory, ID2D1HwndRenderTarget,
    ID2D1RenderTarget,
};
use windows::Win32::Graphics::DirectWrite::{
    DWRITE_FACTORY_TYPE_SHARED, DWRITE_FONT_STRETCH_NORMAL, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_WEIGHT_NORMAL, DWRITE_PARAGRAPH_ALIGNMENT_CENTER,
    DWRITE_PARAGRAPH_ALIGNMENT_NEAR, DWRITE_WORD_WRAPPING_NO_WRAP, DWRITE_WORD_WRAPPING_WRAP, DWriteCreateFactory, IDWriteFactory, IDWriteTextFormat,
};
use windows::Win32::Graphics::Dwm::{DWMWA_BORDER_COLOR, DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND, DwmSetWindowAttribute};
use windows::Win32::Graphics::Gdi::{
    BeginPaint, EndPaint, GetMonitorInfoW, InvalidateRect, MONITOR_DEFAULTTONEAREST, MONITORINFO, MonitorFromRect, PAINTSTRUCT,
};
use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_DWORD, RegGetValueW};
use windows::Win32::UI::HiDpi::GetDpiForWindow;
use windows::Win32::UI::Input::KeyboardAndMouse::{TME_LEAVE, TRACKMOUSEEVENT, TrackMouseEvent};
use windows::Win32::UI::TextServices::{
    ITfCandidateListUIElement, ITfCandidateListUIElement_Impl, ITfDocumentMgr, ITfThreadMgr, ITfUIElement_Impl, ITfUIElementMgr, TF_CLUIE_COUNT,
    TF_CLUIE_CURRENTPAGE, TF_CLUIE_DOCUMENTMGR, TF_CLUIE_PAGEINDEX, TF_CLUIE_SELECTION, TF_CLUIE_STRING,
};
use windows::Win32::UI::WindowsAndMessaging::{
    CREATESTRUCTW, CS_HREDRAW, CS_VREDRAW, CreateWindowExW, DefWindowProcW, DestroyWindow, GWLP_USERDATA, GetClientRect, GetWindowLongPtrW,
    GetWindowRect, HWND_TOPMOST, IDC_ARROW, IsWindowVisible, KillTimer, LoadCursorW, MA_NOACTIVATE, RegisterClassExW, SW_HIDE, SW_SHOWNOACTIVATE,
    SWP_NOACTIVATE, SWP_SHOWWINDOW, SetTimer, SetWindowLongPtrW, SetWindowPos, ShowWindow, WHEEL_DELTA, WM_DPICHANGED, WM_ERASEBKGND, WM_LBUTTONUP,
    WM_MOUSEACTIVATE, WM_MOUSEMOVE, WM_MOUSEWHEEL, WM_NCCREATE, WM_NCDESTROY, WM_PAINT, WM_TIMER, WNDCLASSEXW, WS_EX_NOACTIVATE, WS_EX_TOOLWINDOW,
    WS_EX_TOPMOST, WS_POPUP,
};
use windows::core::{BOOL, BSTR, GUID, Interface, PCWSTR, Result, implement, w};
use windows_numerics::Vector2;

use crate::protocol::Rect;
use crate::text::Wide;

use super::affine::Affine;
use super::module::{instance, log};

const CLASS: PCWSTR = w!("MeltypeCandidateWindow");
const MEANING_CLASS: PCWSTR = w!("MeltypeMeaningWindow");
const PAGE: usize = 9;
const MEANING_TIMER: usize = 1;

// 大きさ (DIP。96 dpi のときのピクセル)
const PADDING: f32 = 4.0; // 窓の縁から行まで
const ROW_HEIGHT: f32 = 32.0; // 候補の 1 行
const NUMBER_WIDTH: f32 = 26.0; // 番号の列
const TEXT_INSET: f32 = 10.0; // 行の左端から番号まで
const NOTE_GAP: f32 = 16.0; // 候補と注釈の間
const SWATCH_SIZE: f32 = 14.0; // 色見本の大きさ
const SWATCH_GAP: f32 = 8.0; // 候補と色見本の間
const FOOTER_HEIGHT: f32 = 24.0; // 「3 / 27」の行
const TYPED_HEIGHT: f32 = 22.0; // 打ったキーの行
const CANDIDATE_FONT_SIZE: f32 = 15.0;
const SMALL_FONT_SIZE: f32 = 12.0;
const MIN_WIDTH: f32 = 168.0;
const MAX_WIDTH: f32 = 520.0;
const MEANING_MAX_WIDTH: f32 = 320.0;

/// 出すもの。どれを出すかは Meltype.exe が決める
#[derive(Clone, Debug, PartialEq)]
pub struct CandidateView {
    pub candidates: Vec<Wide>,
    /// 候補ごとの注釈 (英訳など)
    pub notes: Vec<Option<Wide>>,
    /// 候補ごとの色見本 (Core が決めた #rrggbbaa)
    pub colors: Vec<Option<[u8; 4]>>,
    pub selected: Option<usize>,
    /// もしかして
    pub suggestion: Wide,
    /// 選んでいる候補の意味。meaning_delay だけ止まったら出す
    pub meaning: Wide,
    pub meaning_delay_ms: u32,
    pub font_scale: f32,
    /// None ならシステムの既定のフォント
    pub font_family: Option<Wide>,
    /// 番号を出すか (数字キーで選べる一覧)
    pub numbered: bool,
    /// 打ったキー (ローマ字)
    pub typed: Wide,
    /// 案内
    pub hint: Wide,
}

impl CandidateView {
    pub fn is_empty(&self) -> bool {
        self.candidates.is_empty() && self.suggestion.is_empty() && self.typed.is_empty() && self.hint.is_empty()
    }
}

/// #rrggbbaa
pub fn parse_color(hex: &str) -> Option<[u8; 4]> {
    let digits = hex.strip_prefix('#').filter(|d| d.len() == 8 && d.is_ascii())?;
    let byte = |i: usize| u8::from_str_radix(&digits[i * 2..i * 2 + 2], 16).ok();
    Some([byte(0)?, byte(1)?, byte(2)?, byte(3)?])
}

// 1 つのアプリの中で、いくつもの UI スレッドが候補の一覧を出すことがある (エクスプローラーなど)。
// ファクトリーはマルチスレッド用を 1 つだけ作る (impl はアンロードしないので、解放しない)
struct Factories {
    d2d: ID2D1Factory,
    dwrite: IDWriteFactory,
}

// D2D のマルチスレッド用ファクトリーと DirectWrite の共有ファクトリーは、どのスレッドからも使える
unsafe impl Send for Factories {}
unsafe impl Sync for Factories {}

fn factories() -> Option<&'static Factories> {
    static FACTORIES: OnceLock<Option<Factories>> = OnceLock::new();
    FACTORIES
        .get_or_init(|| unsafe {
            Some(Factories {
                d2d: D2D1CreateFactory(D2D1_FACTORY_TYPE_MULTI_THREADED, None).ok()?,
                dwrite: DWriteCreateFactory(DWRITE_FACTORY_TYPE_SHARED).ok()?,
            })
        })
        .as_ref()
}

fn register_classes() -> bool {
    static REGISTERED: OnceLock<bool> = OnceLock::new();
    *REGISTERED.get_or_init(|| unsafe {
        let mut class = WNDCLASSEXW {
            cbSize: size_of::<WNDCLASSEXW>() as u32,
            style: CS_HREDRAW | CS_VREDRAW,
            lpfnWndProc: Some(list_proc),
            hInstance: instance(),
            hCursor: LoadCursorW(None, IDC_ARROW).unwrap_or_default(),
            lpszClassName: CLASS,
            ..Default::default()
        };
        let list = RegisterClassExW(&class) != 0;
        class.lpfnWndProc = Some(meaning_proc);
        class.lpszClassName = MEANING_CLASS;
        list && RegisterClassExW(&class) != 0
    })
}

#[derive(Clone, Copy)]
struct Palette {
    background: D2D1_COLOR_F,
    text: D2D1_COLOR_F,
    secondary: D2D1_COLOR_F,
    selected_fill: D2D1_COLOR_F,
    hover_fill: D2D1_COLOR_F,
    accent: D2D1_COLOR_F,
    separator: D2D1_COLOR_F,
    suggestion_fill: D2D1_COLOR_F,
    border: COLORREF,
}

fn rgba(r: u8, g: u8, b: u8, a: f32) -> D2D1_COLOR_F {
    D2D1_COLOR_F { r: f32::from(r) / 255.0, g: f32::from(g) / 255.0, b: f32::from(b) / 255.0, a }
}

fn registry_dword(key: PCWSTR, name: PCWSTR) -> Option<u32> {
    let mut value = 0u32;
    let mut size = size_of::<u32>() as u32;
    unsafe { RegGetValueW(HKEY_CURRENT_USER, key, name, RRF_RT_REG_DWORD, None, Some((&raw mut value).cast()), Some(&mut size)) }
        .is_ok()
        .then_some(value)
}

impl Palette {
    fn current() -> Palette {
        let dark = registry_dword(w!(r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"), w!("AppsUseLightTheme")) == Some(0);
        // Windows のアクセントの色 (AABBGGRR)。無ければ Windows の既定の青
        let (r, g, b) = registry_dword(w!(r"Software\Microsoft\Windows\DWM"), w!("AccentColor"))
            .map_or((0, 120, 212), |v| (v as u8, (v >> 8) as u8, (v >> 16) as u8));
        if dark {
            // ダークでは、アクセントの色を少し明るくして読みやすくする
            let lighten = |c: u8| (u16::from(c) + (255 - u16::from(c)) * 2 / 5) as u8;
            let (r, g, b) = (lighten(r), lighten(g), lighten(b));
            Palette {
                background: rgba(44, 44, 44, 1.0),
                text: rgba(255, 255, 255, 1.0),
                secondary: rgba(255, 255, 255, 0.62),
                selected_fill: rgba(255, 255, 255, 0.08),
                hover_fill: rgba(255, 255, 255, 0.05),
                accent: rgba(r, g, b, 1.0),
                separator: rgba(255, 255, 255, 0.08),
                suggestion_fill: rgba(r, g, b, 0.12),
                border: COLORREF(0x46_46_46),
            }
        } else {
            Palette {
                background: rgba(249, 249, 249, 1.0),
                text: rgba(26, 26, 26, 1.0),
                secondary: rgba(0, 0, 0, 0.6),
                selected_fill: rgba(0, 0, 0, 0.06),
                hover_fill: rgba(0, 0, 0, 0.035),
                accent: rgba(r, g, b, 1.0),
                separator: rgba(0, 0, 0, 0.08),
                suggestion_fill: rgba(r, g, b, 0.08),
                border: COLORREF(0xDE_DE_DE),
            }
        }
    }
}

fn format(size: f32, family: Option<&Wide>) -> Option<IDWriteTextFormat> {
    let dwrite = &factories()?.dwrite;
    let create = |name: PCWSTR| unsafe {
        dwrite.CreateTextFormat(name, None, DWRITE_FONT_WEIGHT_NORMAL, DWRITE_FONT_STYLE_NORMAL, DWRITE_FONT_STRETCH_NORMAL, size, w!("ja-jp"))
    };
    let named = family.map(Wide::to_terminated);
    let format = named.and_then(|n| create(PCWSTR(n.as_ptr())).ok()).or_else(|| create(w!("Yu Gothic UI")).ok())?;
    unsafe {
        let _ = format.SetWordWrapping(DWRITE_WORD_WRAPPING_NO_WRAP);
        let _ = format.SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_CENTER);
    }
    Some(format)
}

fn text_width(format: Option<&IDWriteTextFormat>, text: &[u16]) -> f32 {
    let (Some(format), Some(f)) = (format, factories()) else { return 0.0 };
    if text.is_empty() {
        return 0.0;
    }
    unsafe { f.dwrite.CreateTextLayout(text, format, 4096.0, 100.0) }.map_or(0.0, |layout| {
        let mut metrics = Default::default();
        let _ = unsafe { layout.GetMetrics(&mut metrics) };
        let metrics: windows::Win32::Graphics::DirectWrite::DWRITE_TEXT_METRICS = metrics;
        metrics.widthIncludingTrailingWhitespace
    })
}

fn rect_f(left: f32, top: f32, right: f32, bottom: f32) -> D2D_RECT_F {
    D2D_RECT_F { left, top, right, bottom }
}

fn draw_text(target: &ID2D1RenderTarget, format: Option<&IDWriteTextFormat>, text: &[u16], rect: D2D_RECT_F, color: D2D1_COLOR_F, wrap: bool) {
    let (Some(format), Some(f)) = (format, factories()) else { return };
    if text.is_empty() {
        return;
    }
    unsafe {
        let Ok(layout) = f.dwrite.CreateTextLayout(text, format, rect.right - rect.left, rect.bottom - rect.top) else { return };
        if wrap {
            let _ = layout.SetWordWrapping(DWRITE_WORD_WRAPPING_WRAP);
        }
        let Ok(brush) = target.CreateSolidColorBrush(&color, None) else { return };
        // 絵文字をカラーで描く
        target.DrawTextLayout(
            Vector2 { x: rect.left, y: rect.top },
            &layout,
            &brush,
            D2D1_DRAW_TEXT_OPTIONS_ENABLE_COLOR_FONT | D2D1_DRAW_TEXT_OPTIONS_CLIP,
        );
    }
}

fn fill_rounded(target: &ID2D1RenderTarget, rect: D2D_RECT_F, radius: f32, color: D2D1_COLOR_F) {
    if let Ok(brush) = unsafe { target.CreateSolidColorBrush(&color, None) } {
        unsafe { target.FillRoundedRectangle(&D2D1_ROUNDED_RECT { rect, radiusX: radius, radiusY: radius }, &brush) };
    }
}

fn fill(target: &ID2D1RenderTarget, rect: D2D_RECT_F, color: D2D1_COLOR_F) {
    if let Ok(brush) = unsafe { target.CreateSolidColorBrush(&color, None) } {
        unsafe { target.FillRectangle(&rect, &brush) };
    }
}

/// 色見本。半透明なら市松模様の上に塗る
fn draw_swatch(target: &ID2D1RenderTarget, rect: D2D_RECT_F, [r, g, b, a]: [u8; 4], border: D2D1_COLOR_F) {
    if a < 255 {
        let (mid_x, mid_y) = ((rect.left + rect.right) / 2.0, (rect.top + rect.bottom) / 2.0);
        let (light, dark) = (rgba(255, 255, 255, 1.0), rgba(204, 204, 204, 1.0));
        fill(target, rect_f(rect.left, rect.top, mid_x, mid_y), light);
        fill(target, rect_f(mid_x, rect.top, rect.right, mid_y), dark);
        fill(target, rect_f(rect.left, mid_y, mid_x, rect.bottom), dark);
        fill(target, rect_f(mid_x, mid_y, rect.right, rect.bottom), light);
    }
    fill(target, rect, rgba(r, g, b, f32::from(a) / 255.0));
    if let Ok(brush) = unsafe { target.CreateSolidColorBrush(&border, None) } {
        unsafe { target.DrawRectangle(&rect, &brush, 1.0, None) };
    }
}

/// Windows 11: 角丸と縁の色 (Windows 10 では何もしない)
fn prepare_window(window: HWND, border: COLORREF) {
    unsafe {
        let corner = DWMWCP_ROUND;
        let _ = DwmSetWindowAttribute(window, DWMWA_WINDOW_CORNER_PREFERENCE, (&raw const corner).cast(), size_of_val(&corner) as u32);
        let _ = DwmSetWindowAttribute(window, DWMWA_BORDER_COLOR, (&raw const border).cast(), size_of_val(&border) as u32);
    }
}

fn work_area(anchor: &RECT) -> RECT {
    let mut info = MONITORINFO { cbSize: size_of::<MONITORINFO>() as u32, ..Default::default() };
    let _ = unsafe { GetMonitorInfoW(MonitorFromRect(anchor, MONITOR_DEFAULTTONEAREST), &mut info) };
    info.rcWork
}

fn win_rect(rect: Rect) -> RECT {
    RECT { left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom }
}

/// 出している一覧の配置。view から決まる
struct Layout {
    view: CandidateView,
    anchor: Rect,
    /// 一番上に出している候補
    first: usize,
    /// 画面の高さに収まる行数。文字を大きくすると、9 行が画面より高くなることがある
    visible_rows: usize,
    /// まだ動かしていないホイールの量
    wheel: i32,
    hover: Option<usize>,
    scale: f32,
    width: f32,
}

impl Layout {
    fn row_height(&self) -> f32 {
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
    fn header_height(&self) -> f32 {
        (if self.view.typed.is_empty() { 0.0 } else { self.typed_height() }) + self.suggestion_height()
    }

    fn rows(&self) -> usize {
        (self.view.candidates.len().saturating_sub(self.first)).min(self.visible_rows).min(PAGE - self.first % PAGE)
    }

    fn paged(&self) -> bool {
        self.view.candidates.len() > self.visible_rows
    }

    /// index の候補を出すときの、一番上の候補
    fn first_for(&self, index: usize) -> usize {
        index - index % PAGE % self.visible_rows.max(1)
    }

    fn measure_rows(&self) -> usize {
        let area = work_area(&win_rect(self.anchor));
        let others = PADDING * 2.0 + self.header_height() + self.footer_height() + if self.view.hint.is_empty() { 0.0 } else { self.typed_height() };
        ((((area.bottom - area.top) as f32 / self.scale - others) / self.row_height()) as usize).clamp(1, PAGE)
    }

    fn height(&self) -> f32 {
        // 続きを出しても大きさが変わらないように、全部は出せないときは最大の行数分
        let rows = if self.paged() { self.visible_rows } else { self.view.candidates.len() };
        PADDING * 2.0
            + self.header_height()
            + rows as f32 * self.row_height()
            + if self.paged() { self.footer_height() } else { 0.0 }
            + if self.view.hint.is_empty() { 0.0 } else { self.typed_height() }
    }

    fn measure_width(&self) -> f32 {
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
    fn hit(&self, y: f32) -> Option<usize> {
        let top = PADDING + self.header_height();
        if y < top {
            return None;
        }
        let row = ((y - top) / self.row_height()) as usize;
        (row < self.rows()).then_some(self.first + row)
    }

    fn selected_visible(&self) -> Option<usize> {
        self.view.selected.filter(|&s| s >= self.first && s - self.first < self.rows())
    }

    fn paint(&self, target: &ID2D1RenderTarget) {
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

    fn meaning_format(&self) -> Option<IDWriteTextFormat> {
        let format = format((SMALL_FONT_SIZE + 1.0) * self.view.font_scale, self.view.font_family.as_ref())?;
        unsafe { format.SetParagraphAlignment(DWRITE_PARAGRAPH_ALIGNMENT_NEAR) }.ok()?;
        Some(format)
    }

    /// 意味の窓の大きさ (DIP)
    fn meaning_size(&self) -> (f32, f32) {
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

/// 窓と UI Element が共有する状態
struct Shared {
    on_select: Box<dyn Fn(usize)>,
    thread: ITfThreadMgr,
    /// 取れなければ (古い Windows) 窓だけで出す
    elements: Option<ITfUIElementMgr>,
    state: RefCell<State>,
}

#[derive(Default)]
struct State {
    element: Option<ITfCandidateListUIElement>,
    /// 出している UI Element (BeginUIElement から EndUIElement まで)
    element_id: Option<u32>,
    /// 窓を出すか (アプリが自分で描くなら false)
    shown: bool,
    list: Option<Window>,
    meaning: Option<Window>,
    layout: Option<Layout>,
    /// 意味を出す候補と意味 (変わったら、また止まるのを待つ)
    meaning_key: Option<(usize, Wide)>,
}

struct Window {
    hwnd: HWND,
    target: Option<ID2D1HwndRenderTarget>,
}

pub struct CandidateWindow(Rc<Shared>);

impl CandidateWindow {
    pub fn new(thread: ITfThreadMgr, on_select: Box<dyn Fn(usize)>) -> Self {
        let elements = thread.cast::<ITfUIElementMgr>().ok();
        let shared = Rc::new(Shared { on_select, thread, elements, state: RefCell::new(State { shown: true, ..State::default() }) });
        if shared.elements.is_some() {
            let element: ITfCandidateListUIElement = Element(Affine::new(Rc::downgrade(&shared))).into();
            shared.state.borrow_mut().element = Some(element);
        }
        CandidateWindow(shared)
    }

    pub fn hide(&self) {
        let id = self.0.state.borrow_mut().element_id.take();
        if let (Some(id), Some(elements)) = (id, &self.0.elements) {
            let _ = unsafe { elements.EndUIElement(id) };
        }
        self.0.state.borrow_mut().shown = true;
        self.0.hide_windows();
    }

    /// anchor は選んでいる文節の画面上の四角形。その左下に出す (画面からはみ出すなら上)。
    /// アプリが候補を自分で描くなら (BeginUIElement の show が FALSE)、窓は出さずに UI Element の更新だけを知らせる
    pub fn show(&self, view: CandidateView, anchor: Rect) {
        let (element, began) = {
            let state = self.0.state.borrow();
            (state.element.clone(), state.element_id.is_some())
        };
        match (&self.0.elements, element) {
            (Some(elements), Some(element)) if !began => {
                // BeginUIElement の中でアプリが候補を読むので、先に入れておく (窓は置き直す)
                self.0.hide_windows();
                self.0.set_view(view.clone(), anchor);
                let mut show = BOOL(1);
                let mut id = 0u32;
                if unsafe { elements.BeginUIElement(&element, &mut show, &mut id) }.is_ok() {
                    let mut state = self.0.state.borrow_mut();
                    state.element_id = Some(id);
                    state.shown = show.as_bool();
                    if !state.shown {
                        log!("候補の一覧はアプリが描きます (UI Element)");
                    }
                }
                if self.0.state.borrow().shown {
                    self.0.render(view, anchor);
                }
            }
            (Some(elements), Some(_)) => {
                if self.0.state.borrow().shown {
                    self.0.render(view, anchor);
                } else {
                    self.0.set_view(view, anchor);
                }
                let id = self.0.state.borrow().element_id;
                if let Some(id) = id {
                    let _ = unsafe { elements.UpdateUIElement(id) };
                }
            }
            _ => self.0.render(view, anchor),
        }
    }
}

impl Drop for CandidateWindow {
    fn drop(&mut self) {
        self.hide();
        let (list, meaning) = {
            let mut state = self.0.state.borrow_mut();
            state.element = None;
            (state.list.take(), state.meaning.take())
        };
        for window in [list, meaning].into_iter().flatten() {
            let _ = unsafe { DestroyWindow(window.hwnd) };
        }
    }
}

impl Shared {
    fn set_view(&self, view: CandidateView, anchor: Rect) {
        let mut state = self.state.borrow_mut();
        match &mut state.layout {
            Some(layout) => {
                layout.view = view;
                layout.anchor = anchor;
            }
            None => {
                state.layout = Some(Layout { view, anchor, first: 0, visible_rows: PAGE, wheel: 0, hover: None, scale: 1.0, width: MIN_WIDTH });
            }
        }
    }

    fn hide_windows(&self) {
        let (list, meaning) = {
            let mut state = self.state.borrow_mut();
            state.meaning_key = None;
            if let Some(layout) = &mut state.layout {
                layout.hover = None;
            }
            (state.list.as_ref().map(|w| w.hwnd), state.meaning.as_ref().map(|w| w.hwnd))
        };
        unsafe {
            if let Some(list) = list {
                let _ = KillTimer(Some(list), MEANING_TIMER);
                let _ = ShowWindow(list, SW_HIDE);
            }
            if let Some(meaning) = meaning {
                let _ = ShowWindow(meaning, SW_HIDE);
            }
        }
    }

    fn create_window(self: &Rc<Self>, class: PCWSTR) -> Option<HWND> {
        if factories().is_none() || !register_classes() {
            return None;
        }
        let owner = Box::into_raw(Box::new(Rc::downgrade(self)));
        let hwnd = unsafe {
            CreateWindowExW(
                WS_EX_TOPMOST | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW,
                class,
                w!(""),
                WS_POPUP,
                0,
                0,
                1,
                1,
                None,
                None,
                Some(instance()),
                Some(owner.cast()),
            )
        };
        match hwnd {
            Ok(hwnd) => {
                prepare_window(hwnd, Palette::current().border);
                Some(hwnd)
            }
            Err(_) => {
                // WM_NCCREATE が来なかった・失敗した: 渡したものはウィンドウに渡っていない
                drop(unsafe { Box::from_raw(owner) });
                None
            }
        }
    }

    /// 窓に出す (大きさと位置を決め直す)
    fn render(self: &Rc<Self>, view: CandidateView, anchor: Rect) {
        let existing = self.state.borrow().list.as_ref().map(|w| w.hwnd);
        let hwnd = match existing {
            Some(hwnd) => hwnd,
            None => {
                let Some(hwnd) = self.create_window(CLASS) else { return };
                self.state.borrow_mut().list = Some(Window { hwnd, target: None });
                hwnd
            }
        };
        let scale = match unsafe { GetDpiForWindow(hwnd) } {
            0 => 1.0,
            dpi => dpi as f32 / 96.0,
        };
        let visible = unsafe { IsWindowVisible(hwnd) }.as_bool();
        let same_place = {
            let state = self.state.borrow();
            state.layout.as_ref().is_some_and(|l| {
                // DPI が変わったときも、描画 (render target) と当たり判定の scale がずれないように置き直す
                visible
                    && l.anchor == anchor
                    && l.scale == scale
                    && l.view.candidates == view.candidates
                    && l.view.suggestion == view.suggestion
                    && l.view.numbered == view.numbered
                    && l.view.typed == view.typed
                    && l.view.hint == view.hint
                    && l.view.font_scale == view.font_scale
                    && l.view.font_family == view.font_family
            })
        };
        // 同じ一覧が送り直されただけなら、ホイールで出した所のままにする (押す直前に別の候補に入れ替わらないように)
        let keep_scroll = same_place && self.state.borrow().layout.as_ref().is_some_and(|l| l.view.selected == view.selected);
        let selected = view.selected.unwrap_or(0);
        let empty_list = view.candidates.is_empty();
        self.set_view(view, anchor);
        if !same_place {
            {
                let mut state = self.state.borrow_mut();
                if let Some(list) = &mut state.list {
                    list.target = None;
                }
                if let Some(layout) = &mut state.layout {
                    layout.scale = scale;
                }
            }
            // DPI の違うモニターへ移すと、ウィンドウの DPI も変わる。変わったら、その DPI で大きさを決め直す
            for _ in 0..2 {
                let placement = {
                    let mut state = self.state.borrow_mut();
                    let Some(layout) = &mut state.layout else { return };
                    layout.width = layout.measure_width();
                    layout.visible_rows = layout.measure_rows();
                    let width = (layout.width * layout.scale + 0.5) as i32;
                    let height = (layout.height() * layout.scale + 0.5) as i32;
                    // 候補の文字の左端を、選んでいる文節の左端にそろえる。「もしかして」・打ったキーだけのときは、その文字の左端をそろえる
                    let inset = if empty_list { PADDING + 12.0 } else { PADDING + TEXT_INSET + NUMBER_WIDTH };
                    let mut x = anchor.left.saturating_sub((inset * layout.scale) as i32);
                    let mut y = anchor.bottom.saturating_add((4.0 * layout.scale) as i32);
                    // 画面からはみ出さない位置にする。下に入らなければ上
                    let area = work_area(&win_rect(anchor));
                    if y.saturating_add(height) > area.bottom {
                        y = anchor.top.saturating_sub(height).saturating_sub(4);
                    }
                    y = y.max(area.top);
                    if x.saturating_add(width) > area.right {
                        x = area.right - width;
                    }
                    x = x.max(area.left);
                    (x, y, width, height, layout.scale)
                };
                let (x, y, width, height, current) = placement;
                let _ = unsafe { SetWindowPos(hwnd, Some(HWND_TOPMOST), x, y, width, height, SWP_NOACTIVATE | SWP_SHOWWINDOW) };
                let moved = unsafe { GetDpiForWindow(hwnd) } as f32 / 96.0;
                if moved <= 0.0 || moved == current {
                    break;
                }
                if let Some(layout) = &mut self.state.borrow_mut().layout {
                    layout.scale = moved;
                }
            }
        }
        if !keep_scroll && let Some(layout) = &mut self.state.borrow_mut().layout {
            layout.first = layout.first_for(selected);
        }
        let _ = unsafe { InvalidateRect(Some(hwnd), None, false) };
        self.schedule_meaning();
    }

    /// 選んでいる候補で止まったら、意味を出す
    fn schedule_meaning(self: &Rc<Self>) {
        let (key, list, meaning_visible) = {
            let state = self.state.borrow();
            let Some(layout) = &state.layout else { return };
            let key = layout.selected_visible().filter(|_| !layout.view.meaning.is_empty()).map(|s| (s, layout.view.meaning.clone()));
            let meaning = state.meaning.as_ref().map(|w| w.hwnd);
            (key, state.list.as_ref().map(|w| w.hwnd), meaning.is_some_and(|m| unsafe { IsWindowVisible(m) }.as_bool()))
        };
        let Some(list) = list else { return };
        if key == self.state.borrow().meaning_key {
            if meaning_visible {
                self.place_meaning();
            }
            return;
        }
        let delay = self.state.borrow().layout.as_ref().map_or(0, |l| l.view.meaning_delay_ms);
        let meaning = self.state.borrow().meaning.as_ref().map(|w| w.hwnd);
        self.state.borrow_mut().meaning_key = key.clone();
        unsafe {
            let _ = KillTimer(Some(list), MEANING_TIMER);
            if let Some(meaning) = meaning {
                let _ = ShowWindow(meaning, SW_HIDE);
            }
            if key.is_some() {
                SetTimer(Some(list), MEANING_TIMER, delay, None);
            }
        }
    }

    fn show_meaning(self: &Rc<Self>) {
        let (list, ready) = {
            let state = self.state.borrow();
            let ready = state.layout.as_ref().is_some_and(|l| !l.view.meaning.is_empty() && l.selected_visible().is_some());
            (state.list.as_ref().map(|w| w.hwnd), ready)
        };
        let Some(list) = list else { return };
        let _ = unsafe { KillTimer(Some(list), MEANING_TIMER) };
        if !ready || !unsafe { IsWindowVisible(list) }.as_bool() {
            return;
        }
        let existing = self.state.borrow().meaning.as_ref().map(|w| w.hwnd);
        let meaning = match existing {
            Some(hwnd) => hwnd,
            None => {
                let Some(hwnd) = self.create_window(MEANING_CLASS) else { return };
                self.state.borrow_mut().meaning = Some(Window { hwnd, target: None });
                hwnd
            }
        };
        self.place_meaning();
        unsafe {
            let _ = ShowWindow(meaning, SW_SHOWNOACTIVATE);
            let _ = InvalidateRect(Some(meaning), None, false);
        }
    }

    /// 意味の窓を、選んでいる候補の行の右に置く (画面に入らなければ左)
    fn place_meaning(&self) {
        let placement = {
            let mut state = self.state.borrow_mut();
            let (Some(list), Some(layout)) = (state.list.as_ref().map(|w| w.hwnd), state.layout.as_ref()) else { return };
            let (w, h) = layout.meaning_size();
            // 切り捨てると幅が足りずに折り返し、最後の行が切れるので切り上げる
            let (pw, ph) = (((w + 2.0) * layout.scale).ceil() as i32, ((h + 2.0) * layout.scale).ceil() as i32);
            let mut own = RECT::default();
            let _ = unsafe { GetWindowRect(list, &mut own) };
            let row = layout.view.selected.unwrap_or(0).saturating_sub(layout.first);
            let mut x = own.right + (4.0 * layout.scale) as i32;
            let y = own.top + ((PADDING + layout.header_height() + row as f32 * layout.row_height()) * layout.scale) as i32;
            let area = work_area(&own);
            if x + pw > area.right {
                x = own.left - pw - (4.0 * layout.scale) as i32;
            }
            let y = y.clamp(area.top, area.top.max(area.bottom - ph));
            let Some(meaning) = &mut state.meaning else { return };
            meaning.target = None;
            (meaning.hwnd, x, y, pw, ph)
        };
        let (hwnd, x, y, w, h) = placement;
        let _ = unsafe { SetWindowPos(hwnd, Some(HWND_TOPMOST), x, y, w, h, SWP_NOACTIVATE) };
    }

    /// 選んでいる候補は変えずに、一覧の続き (前) を出す。キーボードで選び直さなくても、隠れた候補をクリックできるように
    fn scroll(self: &Rc<Self>, delta: i32) {
        let moved = {
            let mut state = self.state.borrow_mut();
            let Some(layout) = &mut state.layout else { return };
            // タッチパッドは 1 段より細かく送ってくるので、1 段分たまってから動かす (少し触れただけで、押す前に一覧が入れ替わらないように)
            layout.wheel += delta;
            let steps = layout.wheel / WHEEL_DELTA as i32;
            layout.wheel %= WHEEL_DELTA as i32;
            let next = if steps > 0 { layout.first.checked_sub(1) } else { Some(layout.first + layout.rows()) };
            match next.filter(|&n| steps != 0 && n < layout.view.candidates.len()) {
                Some(next) => {
                    layout.first = layout.first_for(next);
                    layout.hover = None;
                    true
                }
                None => false,
            }
        };
        if moved {
            self.schedule_meaning();
            let list = self.state.borrow().list.as_ref().map(|w| w.hwnd);
            if let Some(list) = list {
                let _ = unsafe { InvalidateRect(Some(list), None, false) };
            }
        }
    }

    /// アプリが UI Element の表示を切り替えた (ITfUIElement::Show)
    fn set_shown(self: &Rc<Self>, show: bool) {
        self.state.borrow_mut().shown = show;
        if !show {
            self.hide_windows();
            return;
        }
        let current = {
            let state = self.state.borrow();
            state.element_id.and(state.layout.as_ref().map(|l| (l.view.clone(), l.anchor)))
        };
        if let Some((view, anchor)) = current {
            self.render(view, anchor);
        }
    }

    fn paint(&self, hwnd: HWND, meaning: bool) {
        let mut state = self.state.borrow_mut();
        let State { list, meaning: meaning_window, layout, .. } = &mut *state;
        let (Some(layout), Some(window)) = (layout.as_ref(), if meaning { meaning_window.as_mut() } else { list.as_mut() }) else { return };
        if window.hwnd != hwnd {
            return;
        }
        if window.target.is_none() {
            let mut client = RECT::default();
            let _ = unsafe { GetClientRect(hwnd, &mut client) };
            let properties = D2D1_RENDER_TARGET_PROPERTIES { dpiX: 96.0 * layout.scale, dpiY: 96.0 * layout.scale, ..Default::default() };
            let hwnd_properties = D2D1_HWND_RENDER_TARGET_PROPERTIES {
                hwnd,
                pixelSize: D2D_SIZE_U { width: client.right as u32, height: client.bottom as u32 },
                ..Default::default()
            };
            let Some(target) = factories().and_then(|f| unsafe { f.d2d.CreateHwndRenderTarget(&properties, &hwnd_properties) }.ok()) else {
                return;
            };
            unsafe { target.SetTextAntialiasMode(D2D1_TEXT_ANTIALIAS_MODE_GRAYSCALE) };
            window.target = Some(target);
        }
        let Some(target) = &window.target else { return };
        let Ok(render) = target.cast::<ID2D1RenderTarget>() else { return };
        unsafe { render.BeginDraw() };
        if meaning {
            let p = Palette::current();
            let mut client = RECT::default();
            let _ = unsafe { GetClientRect(hwnd, &mut client) };
            unsafe { render.Clear(Some(&p.background)) };
            let format = layout.meaning_format();
            let area = rect_f(12.0, 10.0, client.right as f32 / layout.scale - 12.0, client.bottom as f32 / layout.scale - 10.0);
            draw_text(&render, format.as_ref(), layout.view.meaning.as_slice(), area, p.text, true);
        } else {
            layout.paint(&render);
        }
        // D2DERR_RECREATE_TARGET (表示のデバイスが変わった): 次に描くときに作り直す
        if unsafe { render.EndDraw(None, None) }.is_err() {
            window.target = None;
        }
    }

    fn hover(&self, hwnd: HWND, y: f32) {
        let changed = {
            let mut state = self.state.borrow_mut();
            let Some(layout) = &mut state.layout else { return };
            let hit = layout.hit(y / layout.scale);
            let changed = hit != layout.hover;
            layout.hover = hit;
            changed
        };
        if changed {
            let _ = unsafe { InvalidateRect(Some(hwnd), None, false) };
            let mut track = TRACKMOUSEEVENT { cbSize: size_of::<TRACKMOUSEEVENT>() as u32, dwFlags: TME_LEAVE, hwndTrack: hwnd, dwHoverTime: 0 };
            let _ = unsafe { TrackMouseEvent(&mut track) };
        }
    }

    fn hit(&self, y: f32) -> Option<usize> {
        let state = self.state.borrow();
        let layout = state.layout.as_ref()?;
        layout.hit(y / layout.scale)
    }
}

fn owner(hwnd: HWND, message: u32, lparam: LPARAM) -> Option<Rc<Shared>> {
    unsafe {
        if message == WM_NCCREATE {
            let create = &*(lparam.0 as *const CREATESTRUCTW);
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, create.lpCreateParams as _);
        }
        let owner = GetWindowLongPtrW(hwnd, GWLP_USERDATA) as isize as *mut Weak<Shared>;
        if message == WM_NCDESTROY && !owner.is_null() {
            SetWindowLongPtrW(hwnd, GWLP_USERDATA, 0);
            drop(Box::from_raw(owner));
            return None;
        }
        owner.as_ref()?.upgrade()
    }
}

fn y_of(lparam: LPARAM) -> f32 {
    f32::from((lparam.0 as u32 >> 16) as u16 as i16)
}

/// 状態を借りているあいだ (SetWindowPos などの中) に届いたメッセージは、何もせずに既定の処理に任せる
fn busy(owner: &Shared) -> bool {
    owner.state.try_borrow_mut().is_err()
}

unsafe extern "system" fn list_proc(hwnd: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    let Some(owner) = owner(hwnd, message, lparam) else { return unsafe { DefWindowProcW(hwnd, message, wparam, lparam) } };
    match message {
        // クリックしても入力欄からフォーカスを奪わない
        WM_MOUSEACTIVATE => LRESULT(MA_NOACTIVATE as isize),
        WM_ERASEBKGND => LRESULT(1),
        WM_DPICHANGED => LRESULT(0),
        WM_PAINT if !busy(&owner) => {
            let mut paint = PAINTSTRUCT::default();
            unsafe { BeginPaint(hwnd, &mut paint) };
            owner.paint(hwnd, false);
            let _ = unsafe { EndPaint(hwnd, &paint) };
            LRESULT(0)
        }
        WM_MOUSEMOVE if !busy(&owner) => {
            owner.hover(hwnd, y_of(lparam));
            LRESULT(0)
        }
        WM_MOUSELEAVE if !busy(&owner) => {
            if let Some(layout) = &mut owner.state.borrow_mut().layout {
                layout.hover = None;
            }
            let _ = unsafe { InvalidateRect(Some(hwnd), None, false) };
            LRESULT(0)
        }
        WM_MOUSEWHEEL if !busy(&owner) => {
            owner.scroll(i32::from((wparam.0 >> 16) as u16 as i16));
            LRESULT(0)
        }
        WM_LBUTTONUP if !busy(&owner) => {
            if let Some(index) = owner.hit(y_of(lparam)) {
                (owner.on_select)(index);
            }
            LRESULT(0)
        }
        WM_TIMER if wparam.0 == MEANING_TIMER && !busy(&owner) => {
            owner.show_meaning();
            LRESULT(0)
        }
        _ => unsafe { DefWindowProcW(hwnd, message, wparam, lparam) },
    }
}

unsafe extern "system" fn meaning_proc(hwnd: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    let Some(owner) = owner(hwnd, message, lparam) else { return unsafe { DefWindowProcW(hwnd, message, wparam, lparam) } };
    match message {
        WM_MOUSEACTIVATE => LRESULT(MA_NOACTIVATE as isize),
        WM_ERASEBKGND => LRESULT(1),
        WM_PAINT if !busy(&owner) => {
            let mut paint = PAINTSTRUCT::default();
            unsafe { BeginPaint(hwnd, &mut paint) };
            owner.paint(hwnd, true);
            let _ = unsafe { EndPaint(hwnd, &paint) };
            LRESULT(0)
        }
        _ => unsafe { DefWindowProcW(hwnd, message, wparam, lparam) },
    }
}

/// 候補の一覧の UI Element。中身は窓と同じ今の候補をそのまま読む (写しを持たない)。CandidateWindow が先に消えたら空
#[implement(ITfCandidateListUIElement)]
struct Element(Affine<Weak<Shared>>);

impl Element_Impl {
    fn with<R>(&self, read: impl FnOnce(&Shared, &State) -> R) -> Option<R> {
        let shared = self.0.get().ok()?.upgrade()?;
        let state = shared.state.try_borrow().ok()?;
        Some(read(&shared, &state))
    }

    fn count(&self) -> usize {
        self.with(|_, s| s.layout.as_ref().map_or(0, |l| l.view.candidates.len())).unwrap_or(0)
    }

    fn selected(&self) -> usize {
        self.with(|_, s| s.layout.as_ref().and_then(|l| l.view.selected)).flatten().unwrap_or(0)
    }
}

impl ITfUIElement_Impl for Element_Impl {
    fn GetDescription(&self) -> Result<BSTR> {
        Ok(BSTR::from("Meltype の候補"))
    }

    fn GetGUID(&self) -> Result<GUID> {
        Ok(GUID::from_u128(0x0ebef5fc_6c4d_49e1_ac64_9f16d8014a47))
    }

    fn Show(&self, show: BOOL) -> Result<()> {
        if let Some(shared) = self.0.get().ok().and_then(Weak::upgrade) {
            shared.set_shown(show.as_bool());
        }
        Ok(())
    }

    fn IsShown(&self) -> Result<BOOL> {
        Ok(self.with(|_, s| s.shown).unwrap_or(false).into())
    }
}

impl ITfCandidateListUIElement_Impl for Element_Impl {
    fn GetUpdatedFlags(&self) -> Result<u32> {
        // 変わったところを覚えずに、毎回すべて読み直してもらう
        Ok(TF_CLUIE_DOCUMENTMGR | TF_CLUIE_COUNT | TF_CLUIE_SELECTION | TF_CLUIE_STRING | TF_CLUIE_PAGEINDEX | TF_CLUIE_CURRENTPAGE)
    }

    fn GetDocumentMgr(&self) -> Result<ITfDocumentMgr> {
        let thread = self.with(|shared, _| shared.thread.clone()).ok_or(E_FAIL)?;
        unsafe { thread.GetFocus() }
    }

    fn GetCount(&self) -> Result<u32> {
        Ok(self.count() as u32)
    }

    fn GetSelection(&self) -> Result<u32> {
        Ok(self.selected() as u32)
    }

    fn GetString(&self, index: u32) -> Result<BSTR> {
        self.with(|_, s| s.layout.as_ref().and_then(|l| l.view.candidates.get(index as usize)).map(|c| BSTR::from_wide(c.as_slice())))
            .flatten()
            .ok_or_else(|| E_INVALIDARG.into())
    }

    /// ページは窓と同じく 9 個ずつ
    fn GetPageIndex(&self, index: *mut u32, size: u32, pages: *mut u32) -> Result<()> {
        let pages = unsafe { pages.as_mut() }.ok_or(E_INVALIDARG)?;
        let count = self.count().div_ceil(PAGE) as u32;
        *pages = count;
        if index.is_null() {
            return Ok(());
        }
        for i in 0..count.min(size) {
            unsafe { index.add(i as usize).write(i * PAGE as u32) };
        }
        if size < count { Err(S_FALSE.into()) } else { Ok(()) }
    }

    /// ページの区切りは Meltype が決める
    fn SetPageIndex(&self, _: *const u32, _: u32) -> Result<()> {
        Err(E_NOTIMPL.into())
    }

    fn GetCurrentPage(&self) -> Result<u32> {
        Ok((self.selected() / PAGE) as u32)
    }
}

#[cfg(test)]
mod tests {
    use std::cell::Cell;

    use windows::Win32::Foundation::POINT;
    use windows::Win32::Graphics::Gdi::{MONITOR_DEFAULTTOPRIMARY, MonitorFromPoint};
    use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, COINIT_APARTMENTTHREADED, CoCreateInstance, CoInitializeEx};
    use windows::Win32::System::Threading::GetCurrentThreadId;
    use windows::Win32::UI::TextServices::CLSID_TF_ThreadMgr;
    use windows::Win32::UI::WindowsAndMessaging::{FindWindowExW, GetWindowThreadProcessId, SendMessageW, WM_MOUSEWHEEL};

    use super::*;

    struct Fixture {
        list: CandidateWindow,
        clicked: Rc<Cell<Option<usize>>>,
        area: RECT,
    }

    fn fixture() -> Fixture {
        unsafe { CoInitializeEx(None, COINIT_APARTMENTTHREADED) }.ok().unwrap();
        let thread: ITfThreadMgr = unsafe { CoCreateInstance(&CLSID_TF_ThreadMgr, None, CLSCTX_INPROC_SERVER) }.unwrap();
        unsafe { thread.Activate() }.unwrap();
        let clicked = Rc::new(Cell::new(None));
        let record = clicked.clone();
        let list = CandidateWindow::new(thread, Box::new(move |index| record.set(Some(index))));
        let mut info = MONITORINFO { cbSize: size_of::<MONITORINFO>() as u32, ..Default::default() };
        let _ = unsafe { GetMonitorInfoW(MonitorFromPoint(POINT::default(), MONITOR_DEFAULTTOPRIMARY), &mut info) };
        let area = info.rcWork;
        Fixture { list, clicked, area }
    }

    impl Fixture {
        /// 作業領域の右下の角に出す (下にも右にも入らない)
        fn anchor(&self) -> Rect {
            Rect { left: self.area.right - 20, top: self.area.bottom - 40, right: self.area.right - 10, bottom: self.area.bottom - 20 }
        }

        /// このスレッドの一覧の窓 (ほかのアプリの Meltype IME も同じクラスのウィンドウを持つ)
        fn window(&self) -> HWND {
            let mut found = None;
            while let Ok(window) = unsafe { FindWindowExW(None, found, CLASS, None) } {
                if unsafe { GetWindowThreadProcessId(window, None) } == unsafe { GetCurrentThreadId() } {
                    return window;
                }
                found = Some(window);
            }
            panic!("一覧の窓がありません");
        }

        fn click(&self, y: i32) -> Option<usize> {
            self.clicked.set(None);
            unsafe { SendMessageW(self.window(), WM_LBUTTONUP, None, Some(LPARAM(((y as isize) << 16) | 60))) };
            self.clicked.get()
        }

        /// 一覧の上から下までクリックして、押せた候補
        fn clickable(&self) -> Vec<usize> {
            let mut rect = RECT::default();
            let _ = unsafe { GetWindowRect(self.window(), &mut rect) };
            (0..rect.bottom - rect.top).step_by(8).filter_map(|y| self.click(y)).collect()
        }

        fn wheel(&self, delta: i32) {
            unsafe { SendMessageW(self.window(), WM_MOUSEWHEEL, Some(WPARAM((delta as i16 as u16 as usize) << 16)), None) };
        }

        fn first_row(&self) -> Option<usize> {
            (0..400).step_by(8).find_map(|y| self.click(y))
        }
    }

    fn view(selected: usize) -> CandidateView {
        CandidateView {
            candidates: vec![Wide::from("候補"); 11],
            notes: Vec::new(),
            colors: Vec::new(),
            selected: Some(selected),
            suggestion: Wide::default(),
            meaning: Wide::default(),
            meaning_delay_ms: 0,
            // 9 行が画面に収まらない大きさの文字
            font_scale: 8.0,
            font_family: None,
            numbered: false,
            typed: Wide::default(),
            hint: Wide::default(),
        }
    }

    /// 9 行が画面に収まらない大きさの文字でも、一覧は画面に収まり、選んでいる候補が見えて押せる (#2151)
    #[test]
    fn huge_text_stays_inside_the_work_area() {
        let f = fixture();
        for selected in 0..11 {
            f.list.show(view(selected), f.anchor());
            let mut rect = RECT::default();
            let _ = unsafe { GetWindowRect(f.window(), &mut rect) };
            assert!(
                rect.top >= f.area.top && rect.bottom <= f.area.bottom && rect.right <= f.area.right,
                "{selected} 番目を選んだ一覧が画面からはみ出す"
            );
            assert!(f.clickable().contains(&selected), "{selected} 番目を選んだ一覧で、選んでいる候補を押せない");
        }
    }

    /// 選んでいる候補を変えずに、ホイールだけで全部の候補を押せる
    #[test]
    fn wheel_reaches_every_candidate() {
        let f = fixture();
        f.list.show(view(0), f.anchor());
        let mut reached = vec![false; 11];
        for _ in 0..11 {
            for index in f.clickable() {
                reached[index] = true;
            }
            f.wheel(-(WHEEL_DELTA as i32));
        }
        assert!(reached.iter().all(|r| *r), "ホイールで押せない候補がある: {reached:?}");
        let scrolled = f.first_row();
        f.list.show(view(0), f.anchor());
        assert!(scrolled > Some(0) && f.first_row() == scrolled, "同じ一覧を出し直すと、ホイールで出した所に戻らない");
        for _ in 0..11 {
            f.wheel(WHEEL_DELTA as i32);
        }
        // 少し触れただけでは動かない
        f.wheel(-(WHEEL_DELTA as i32) / 4);
        assert_eq!(f.first_row(), Some(0));
    }
}
