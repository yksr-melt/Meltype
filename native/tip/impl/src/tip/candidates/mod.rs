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

mod draw;
mod element;
mod layout;
mod shared;
mod window;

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
use draw::*;
use element::*;
use window::*;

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

/// 窓と UI Element が共有する状態
struct Shared {
    on_select: Box<dyn Fn(usize)>,
    thread: ITfThreadMgr,
    /// 取れなければ (古い Windows) 窓だけで出す
    elements: Option<ITfUIElementMgr>,
    state: RefCell<State>,
}

/// 候補の一覧を描くもの
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
enum Drawer {
    /// この impl の窓
    #[default]
    Meltype,
    /// 候補を自分で描くアプリ (UILess。BeginUIElement の show が FALSE・ITfUIElement::Show(FALSE))
    App,
}

impl Drawer {
    fn from_show(show: BOOL) -> Drawer {
        if show.as_bool() { Drawer::Meltype } else { Drawer::App }
    }
}

#[derive(Default)]
struct State {
    element: Option<ITfCandidateListUIElement>,
    /// 出している UI Element (BeginUIElement から EndUIElement まで)
    element_id: Option<u32>,
    drawer: Drawer,
    list: Option<Window>,
    meaning: Option<Window>,
    layout: Option<Layout>,
    /// 意味を出す候補と意味 (変わったら、また止まるのを待つ)
    meaning_key: Option<(usize, Wide)>,
}

/// 一覧の窓と、意味の窓
#[derive(Clone, Copy)]
enum Pane {
    List,
    /// 選んでいる候補の意味 (一覧の右に出す)
    Meaning,
}

struct Window {
    hwnd: HWND,
    target: Option<ID2D1HwndRenderTarget>,
}

pub struct CandidateWindow(Rc<Shared>);

impl CandidateWindow {
    pub fn new(thread: ITfThreadMgr, on_select: Box<dyn Fn(usize)>) -> Self {
        let elements = thread.cast::<ITfUIElementMgr>().ok();
        let shared = Rc::new(Shared { on_select, thread, elements, state: RefCell::new(State::default()) });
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
        self.0.state.borrow_mut().drawer = Drawer::Meltype;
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
                    state.drawer = Drawer::from_show(show);
                    if state.drawer == Drawer::App {
                        log!("候補の一覧はアプリが描きます (UI Element)");
                    }
                }
                if self.0.state.borrow().drawer == Drawer::Meltype {
                    self.0.render(view, anchor);
                }
            }
            (Some(elements), Some(_)) => {
                if self.0.state.borrow().drawer == Drawer::Meltype {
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

#[cfg(test)]
mod tests;
