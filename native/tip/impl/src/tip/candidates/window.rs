// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! ウィンドウクラスとウィンドウ関数。

use super::super::guard;
use super::*;

pub(super) fn register_classes() -> bool {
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

pub(super) fn owner(hwnd: HWND, message: u32, lparam: LPARAM) -> Option<Rc<Shared>> {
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
    guard::window(hwnd, message, wparam, lparam, || {
        let Some(owner) = owner(hwnd, message, lparam) else { return unsafe { DefWindowProcW(hwnd, message, wparam, lparam) } };
        match message {
            // クリックしても入力欄からフォーカスを奪わない
            WM_MOUSEACTIVATE => LRESULT(MA_NOACTIVATE as isize),
            WM_ERASEBKGND => LRESULT(1),
            WM_DPICHANGED => LRESULT(0),
            WM_PAINT if !busy(&owner) => {
                let mut paint = PAINTSTRUCT::default();
                unsafe { BeginPaint(hwnd, &mut paint) };
                owner.paint(hwnd, Pane::List);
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
    })
}

unsafe extern "system" fn meaning_proc(hwnd: HWND, message: u32, wparam: WPARAM, lparam: LPARAM) -> LRESULT {
    guard::window(hwnd, message, wparam, lparam, || {
        let Some(owner) = owner(hwnd, message, lparam) else { return unsafe { DefWindowProcW(hwnd, message, wparam, lparam) } };
        match message {
            WM_MOUSEACTIVATE => LRESULT(MA_NOACTIVATE as isize),
            WM_ERASEBKGND => LRESULT(1),
            WM_PAINT if !busy(&owner) => {
                let mut paint = PAINTSTRUCT::default();
                unsafe { BeginPaint(hwnd, &mut paint) };
                owner.paint(hwnd, Pane::Meaning);
                let _ = unsafe { EndPaint(hwnd, &paint) };
                LRESULT(0)
            }
            _ => unsafe { DefWindowProcW(hwnd, message, wparam, lparam) },
        }
    })
}
