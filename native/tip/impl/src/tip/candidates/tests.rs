// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

use std::cell::Cell;

use windows::Win32::Foundation::POINT;
use windows::Win32::Graphics::Gdi::{MONITOR_DEFAULTTOPRIMARY, MonitorFromPoint};
use windows::Win32::System::Com::{CLSCTX_INPROC_SERVER, COINIT_APARTMENTTHREADED, CoCreateInstance, CoInitializeEx};
use windows::Win32::UI::TextServices::CLSID_TF_ThreadMgr;
use windows::Win32::UI::WindowsAndMessaging::SendMessageW;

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

    /// 一覧の窓 (テストは並べて流れ、ほかのテストのスレッドも同じクラスの窓を作っては消すので、クラスでは探さない)
    fn window(&self) -> HWND {
        self.list.0.state.borrow().list.as_ref().map(|w| w.hwnd).expect("一覧の窓がありません")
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
