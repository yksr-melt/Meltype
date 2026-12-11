// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! タスクバーの入力モードの表示 (「あ」= 日本語 /「A」= 英数)。クリックで切り替え、右クリックで「Meltype」(設定アプリ) を開く。

use std::cell::RefCell;

use windows::Win32::Foundation::COLORREF;
use windows::Win32::Foundation::{E_INVALIDARG, POINT, RECT};
use windows::Win32::Graphics::Gdi::{
    ANTIALIASED_QUALITY, BI_RGB, BITMAPINFO, BITMAPINFOHEADER, CLIP_DEFAULT_PRECIS, CreateBitmap, CreateCompatibleDC, CreateDIBSection, CreateFontW,
    DEFAULT_CHARSET, DEFAULT_PITCH, DIB_RGB_COLORS, DT_CENTER, DT_NOPREFIX, DT_SINGLELINE, DT_VCENTER, DeleteDC, DeleteObject, DrawTextW, FW_NORMAL,
    GdiFlush, GetDC, OUT_DEFAULT_PRECIS, ReleaseDC, SelectObject, SetBkMode, SetTextColor, TRANSPARENT,
};
use windows::Win32::System::Ole::{CONNECT_E_ADVISELIMIT, CONNECT_E_CANNOTCONNECT, CONNECT_E_NOCONNECTION};
use windows::Win32::System::Registry::{HKEY_CURRENT_USER, RRF_RT_REG_DWORD, RegGetValueW};
use windows::Win32::UI::TextServices::{
    GUID_LBI_INPUTMODE, ITfLangBarItem_Impl, ITfLangBarItemButton, ITfLangBarItemButton_Impl, ITfLangBarItemSink, ITfMenu, ITfSource, ITfSource_Impl,
    TF_LANGBARITEMINFO, TF_LBI_CLK_RIGHT, TF_LBI_ICON, TF_LBI_STYLE_BTN_BUTTON, TF_LBI_STYLE_SHOWNINTRAY, TF_LBI_TEXT, TF_LBI_TOOLTIP, TfLBIClick,
};
use windows::Win32::UI::WindowsAndMessaging::{CreateIconIndirect, GetSystemMetrics, HICON, ICONINFO, SM_CXSMICON};
use windows::core::{BSTR, GUID, IUnknown, Interface, Ref, Result, implement, w};

use crate::protocol::LanguageMode;

use super::affine::Affine;
use super::guard;
use super::guids::CLSID_TEXT_SERVICE;

/// ボタンが TextService に頼むこと。TextService が終わったら (Deactivate)、タスクバーがまだボタンを持っていても何もしない
pub trait Owner {
    /// タスクバーに出す入力モード
    fn mode(&self) -> LanguageMode;
    fn toggle(&self);
    fn open_settings(&self);
}

const SINK_COOKIE: u32 = 0x4D454C54; // 'MELT'

#[implement(ITfLangBarItemButton, ITfSource)]
pub struct Button(Affine<State>);

struct State {
    owner: RefCell<Option<std::rc::Weak<dyn Owner>>>,
    sink: RefCell<Option<ITfLangBarItemSink>>,
}

impl Button {
    pub fn new(owner: std::rc::Weak<dyn Owner>) -> Self {
        Button(Affine::new(State { owner: RefCell::new(Some(owner)), sink: RefCell::new(None) }))
    }

    fn owner(&self) -> Option<std::rc::Rc<dyn Owner>> {
        self.0.get().ok()?.owner.borrow().as_ref().and_then(|o| o.upgrade())
    }

    fn mode(&self) -> LanguageMode {
        self.owner().map_or(LanguageMode::Japanese, |o| o.mode())
    }

    fn label(&self) -> &'static str {
        match self.mode() {
            LanguageMode::Japanese => "あ",
            LanguageMode::Alphanumeric => "A",
        }
    }

    pub fn detach(&self) {
        if let Ok(state) = self.0.get() {
            state.owner.replace(None);
        }
    }

    /// 入力モードが変わった
    pub fn update(&self) {
        let Ok(state) = self.0.get() else { return };
        let sink = state.sink.borrow().clone();
        if let Some(sink) = sink {
            let _ = unsafe { sink.OnUpdate(TF_LBI_ICON | TF_LBI_TEXT | TF_LBI_TOOLTIP) };
        }
    }
}

impl ITfLangBarItem_Impl for Button_Impl {
    fn GetInfo(&self, info: *mut TF_LANGBARITEMINFO) -> Result<()> {
        guard::com(|| {
            let info = unsafe { info.as_mut() }.ok_or(E_INVALIDARG)?;
            info.clsidService = CLSID_TEXT_SERVICE;
            // Windows 8 以降のタスクバーの入力モードの表示は GUID_LBI_INPUTMODE の項目を見る
            info.guidItem = GUID_LBI_INPUTMODE;
            info.dwStyle = TF_LBI_STYLE_BTN_BUTTON | TF_LBI_STYLE_SHOWNINTRAY;
            info.ulSort = 0;
            let description: Vec<u16> = "Meltype の入力モード".encode_utf16().collect();
            info.szDescription = [0; 32];
            info.szDescription[..description.len()].copy_from_slice(&description);
            Ok(())
        })
    }

    fn GetStatus(&self) -> Result<u32> {
        guard::com(|| Ok(0))
    }

    fn Show(&self, _: windows::core::BOOL) -> Result<()> {
        guard::com(|| Err(windows::Win32::Foundation::E_NOTIMPL.into()))
    }

    fn GetTooltipString(&self) -> Result<BSTR> {
        guard::com(|| {
            Ok(BSTR::from(match self.mode() {
                LanguageMode::Japanese => "Meltype: 日本語 (クリックで英数、右クリックで「Meltype」を開く)",
                LanguageMode::Alphanumeric => "Meltype: 英数 (クリックで日本語、右クリックで「Meltype」を開く)",
            }))
        })
    }
}

impl ITfLangBarItemButton_Impl for Button_Impl {
    fn OnClick(&self, click: TfLBIClick, _: &POINT, _: *const RECT) -> Result<()> {
        guard::com(|| {
            if let Some(owner) = self.owner() {
                if click == TF_LBI_CLK_RIGHT { owner.open_settings() } else { owner.toggle() }
            }
            Ok(())
        })
    }

    fn InitMenu(&self, _: Ref<ITfMenu>) -> Result<()> {
        guard::com(|| Ok(()))
    }

    fn OnMenuSelect(&self, _: u32) -> Result<()> {
        guard::com(|| Ok(()))
    }

    fn GetIcon(&self) -> Result<HICON> {
        guard::com(|| text_icon(self.label()))
    }

    fn GetText(&self) -> Result<BSTR> {
        guard::com(|| Ok(BSTR::from(self.label())))
    }
}

impl ITfSource_Impl for Button_Impl {
    fn AdviseSink(&self, riid: *const GUID, sink: Ref<IUnknown>) -> Result<u32> {
        guard::com(|| {
            if unsafe { riid.as_ref() } != Some(&ITfLangBarItemSink::IID) {
                return Err(CONNECT_E_CANNOTCONNECT.into());
            }
            let state = self.0.get()?;
            if state.sink.borrow().is_some() {
                return Err(CONNECT_E_ADVISELIMIT.into());
            }
            let sink = sink.ok()?.cast::<ITfLangBarItemSink>()?;
            state.sink.replace(Some(sink));
            Ok(SINK_COOKIE)
        })
    }

    fn UnadviseSink(&self, cookie: u32) -> Result<()> {
        guard::com(|| {
            let state = self.0.get()?;
            if cookie != SINK_COOKIE || state.sink.borrow().is_none() {
                return Err(CONNECT_E_NOCONNECTION.into());
            }
            state.sink.replace(None);
            Ok(())
        })
    }
}

/// タスクバーが暗い (ダークモード) か
fn taskbar_dark() -> bool {
    let mut value = 0u32;
    let mut size = size_of::<u32>() as u32;
    let status = unsafe {
        RegGetValueW(
            HKEY_CURRENT_USER,
            w!(r"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"),
            w!("SystemUsesLightTheme"),
            RRF_RT_REG_DWORD,
            None,
            Some((&raw mut value).cast()),
            Some(&mut size),
        )
    };
    status.is_err() || value == 0
}

/// 「あ」「A」の文字だけのアイコン (背景は透明、文字はタスクバーの色に合わせて白か黒)
fn text_icon(text: &str) -> Result<HICON> {
    let size = match unsafe { GetSystemMetrics(SM_CXSMICON) } {
        n if n > 0 => n,
        _ => 16,
    };
    let info = BITMAPINFO {
        bmiHeader: BITMAPINFOHEADER {
            biSize: size_of::<BITMAPINFOHEADER>() as u32,
            biWidth: size,
            biHeight: -size,
            biPlanes: 1,
            biBitCount: 32,
            biCompression: BI_RGB.0,
            ..Default::default()
        },
        ..Default::default()
    };
    unsafe {
        let screen = GetDC(None);
        let dc = CreateCompatibleDC(Some(screen));
        ReleaseDC(None, screen);
        let mut bits = std::ptr::null_mut();
        let color = CreateDIBSection(Some(dc), &info, DIB_RGB_COLORS, &mut bits, None, 0);
        let Ok(color) = color else {
            let _ = DeleteDC(dc);
            return Err(windows::Win32::Foundation::E_FAIL.into());
        };
        let old_bitmap = SelectObject(dc, color.into());
        let pixels = std::slice::from_raw_parts_mut(bits as *mut u8, (size * size * 4) as usize);
        pixels.fill(0);
        let font = CreateFontW(
            -(size * 15 / 16),
            0,
            0,
            0,
            FW_NORMAL.0 as i32,
            0,
            0,
            0,
            DEFAULT_CHARSET,
            OUT_DEFAULT_PRECIS,
            CLIP_DEFAULT_PRECIS,
            ANTIALIASED_QUALITY,
            DEFAULT_PITCH.0 as u32,
            w!("Yu Gothic UI"),
        );
        let old_font = SelectObject(dc, font.into());
        SetBkMode(dc, TRANSPARENT);
        // 白で描いて、明るさをそのまま不透明度にする
        SetTextColor(dc, COLORREF(0x00FF_FFFF));
        let mut rect = RECT { left: 0, top: 0, right: size, bottom: size };
        let mut wide: Vec<u16> = text.encode_utf16().collect();
        DrawTextW(dc, &mut wide, &mut rect, DT_CENTER | DT_VCENTER | DT_SINGLELINE | DT_NOPREFIX);
        let _ = GdiFlush();
        let ink: u32 = if taskbar_dark() { 255 } else { 0 };
        for pixel in pixels.as_chunks_mut::<4>().0 {
            // 緑の明るさを不透明度にする。乗算済みアルファ
            let alpha = pixel[1];
            let value = (ink * u32::from(alpha) / 255) as u8;
            pixel.copy_from_slice(&[value, value, value, alpha]);
        }
        SelectObject(dc, old_font);
        let _ = DeleteObject(font.into());
        SelectObject(dc, old_bitmap);
        let _ = DeleteDC(dc);
        let mask = CreateBitmap(size, size, 1, 1, None);
        let icon = CreateIconIndirect(&ICONINFO { fIcon: true.into(), hbmColor: color, hbmMask: mask, ..Default::default() });
        let _ = DeleteObject(color.into());
        let _ = DeleteObject(mask.into());
        icon
    }
}
