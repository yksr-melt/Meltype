// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! 窓に出す・隠す・意味の窓・ホイール・UI Element の表示の切り替え。

use super::*;

impl Shared {
    pub(super) fn set_view(&self, view: CandidateView, anchor: Rect) {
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

    pub(super) fn hide_windows(&self) {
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
    pub(super) fn render(self: &Rc<Self>, view: CandidateView, anchor: Rect) {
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

    pub(super) fn show_meaning(self: &Rc<Self>) {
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
    pub(super) fn scroll(self: &Rc<Self>, delta: i32) {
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
    pub(super) fn set_drawer(self: &Rc<Self>, drawer: Drawer) {
        self.state.borrow_mut().drawer = drawer;
        if drawer == Drawer::App {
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

    pub(super) fn paint(&self, hwnd: HWND, pane: Pane) {
        let mut state = self.state.borrow_mut();
        let State { list, meaning: meaning_window, layout, .. } = &mut *state;
        let (Some(layout), Some(window)) = (
            layout.as_ref(),
            match pane {
                Pane::List => list.as_mut(),
                Pane::Meaning => meaning_window.as_mut(),
            },
        ) else {
            return;
        };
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
        match pane {
            Pane::List => layout.paint(&render),
            Pane::Meaning => {
                let p = Palette::current();
                let mut client = RECT::default();
                let _ = unsafe { GetClientRect(hwnd, &mut client) };
                unsafe { render.Clear(Some(&p.background)) };
                let format = layout.meaning_format();
                let area = rect_f(12.0, 10.0, client.right as f32 / layout.scale - 12.0, client.bottom as f32 / layout.scale - 10.0);
                draw_text(&render, format.as_ref(), layout.view.meaning.as_slice(), area, p.text, true);
            }
        }
        // D2DERR_RECREATE_TARGET (表示のデバイスが変わった): 次に描くときに作り直す
        if unsafe { render.EndDraw(None, None) }.is_err() {
            window.target = None;
        }
    }

    pub(super) fn hover(&self, hwnd: HWND, y: f32) {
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

    pub(super) fn hit(&self, y: f32) -> Option<usize> {
        let state = self.state.borrow();
        let layout = state.layout.as_ref()?;
        layout.hit(y / layout.scale)
    }
}
