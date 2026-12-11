// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Direct2D・DirectWrite で描く部品と、Windows の色・作業領域。

use super::*;

// 1 つのアプリの中で、いくつもの UI スレッドが候補の一覧を出すことがある (エクスプローラーなど)。
// ファクトリーはマルチスレッド用を 1 つだけ作る (impl はアンロードしないので、解放しない)
pub(super) struct Factories {
    pub(super) d2d: ID2D1Factory,
    pub(super) dwrite: IDWriteFactory,
}

// D2D のマルチスレッド用ファクトリーと DirectWrite の共有ファクトリーは、どのスレッドからも使える
unsafe impl Send for Factories {}
unsafe impl Sync for Factories {}

pub(super) fn factories() -> Option<&'static Factories> {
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
    pub(super) fn current() -> Palette {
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

pub(super) fn format(size: f32, family: Option<&Wide>) -> Option<IDWriteTextFormat> {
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

pub(super) fn text_width(format: Option<&IDWriteTextFormat>, text: &[u16]) -> f32 {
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

pub(super) fn rect_f(left: f32, top: f32, right: f32, bottom: f32) -> D2D_RECT_F {
    D2D_RECT_F { left, top, right, bottom }
}

pub(super) fn draw_text(
    target: &ID2D1RenderTarget,
    format: Option<&IDWriteTextFormat>,
    text: &[u16],
    rect: D2D_RECT_F,
    color: D2D1_COLOR_F,
    wrap: bool,
) {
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

pub(super) fn fill_rounded(target: &ID2D1RenderTarget, rect: D2D_RECT_F, radius: f32, color: D2D1_COLOR_F) {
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
pub(super) fn draw_swatch(target: &ID2D1RenderTarget, rect: D2D_RECT_F, [r, g, b, a]: [u8; 4], border: D2D1_COLOR_F) {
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
pub(super) fn prepare_window(window: HWND, border: COLORREF) {
    unsafe {
        let corner = DWMWCP_ROUND;
        let _ = DwmSetWindowAttribute(window, DWMWA_WINDOW_CORNER_PREFERENCE, (&raw const corner).cast(), size_of_val(&corner) as u32);
        let _ = DwmSetWindowAttribute(window, DWMWA_BORDER_COLOR, (&raw const border).cast(), size_of_val(&border) as u32);
    }
}

pub(super) fn work_area(anchor: &RECT) -> RECT {
    let mut info = MONITORINFO { cbSize: size_of::<MONITORINFO>() as u32, ..Default::default() };
    let _ = unsafe { GetMonitorInfoW(MonitorFromRect(anchor, MONITOR_DEFAULTTONEAREST), &mut info) };
    info.rcWork
}

pub(super) fn win_rect(rect: Rect) -> RECT {
    RECT { left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom }
}
