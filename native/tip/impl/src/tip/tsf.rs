// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! TSF から事実を読む・入力欄に書く小さな関数。状態は持たない。

use std::mem::ManuallyDrop;

use windows::Win32::Foundation::{HWND, POINT, RECT};
use windows::Win32::Graphics::Gdi::ClientToScreen;
use windows::Win32::System::Com::CoTaskMemFree;
use windows::Win32::System::Threading::GetCurrentThreadId;
use windows::Win32::System::Variant::{VARIANT, VT_EMPTY, VT_I4, VT_NULL, VT_UNKNOWN};
use windows::Win32::UI::TextServices::{
    GUID_COMPARTMENT_EMPTYCONTEXT, GUID_COMPARTMENT_KEYBOARD_DISABLED, GUID_PROP_ATTRIBUTE, IS_ALPHANUMERIC_PIN, IS_ALPHANUMERIC_PIN_SET, IS_DIGITS,
    IS_EMAIL_SMTPEMAILADDRESS, IS_EMAIL_USERNAME, IS_NUMBER, IS_NUMBER_FULLWIDTH, IS_NUMERIC_PASSWORD, IS_NUMERIC_PIN, IS_PASSWORD, IS_PRIVATE,
    IS_TELEPHONE_AREACODE, IS_TELEPHONE_COUNTRYCODE, IS_TELEPHONE_FULLTELEPHONENUMBER, IS_TELEPHONE_LOCALNUMBER, ITfCompartmentMgr, ITfContext,
    ITfInputScope, ITfRange, ITfReadOnlyProperty, ITfThreadMgr, InputScope, TF_AE_NONE, TF_AE_START, TF_ANCHOR_END, TF_ANCHOR_START,
    TF_DEFAULT_SELECTION, TF_SELECTION, TF_SELECTIONSTYLE, TfActiveSelEnd,
};
use windows::Win32::UI::WindowsAndMessaging::{GUITHREADINFO, GetGUIThreadInfo};
use windows::core::{GUID, IUnknown, Interface};

use crate::protocol::{Rect, Traits};
use crate::text::Wide;

use super::module::{log, process_name};

/// 同じ COM のオブジェクトか (インターフェースのポインターは、取り出し方で違うことがあるので IUnknown で比べる)
pub fn same<A: Interface, B: Interface>(a: &A, b: &B) -> bool {
    match (a.cast::<IUnknown>(), b.cast::<IUnknown>()) {
        (Ok(a), Ok(b)) => a.as_raw() == b.as_raw(),
        _ => false,
    }
}

pub fn same_option<A: Interface, B: Interface>(a: Option<&A>, b: Option<&B>) -> bool {
    match (a, b) {
        (Some(a), Some(b)) => same(a, b),
        (None, None) => true,
        _ => false,
    }
}

/// スレッドのフォーカスのある入力欄 (文書の一番上のコンテキスト)
pub fn focused(thread: &ITfThreadMgr) -> Option<ITfContext> {
    unsafe { thread.GetFocus().ok()?.GetTop().ok() }
}

/// context にスレッドのフォーカスがある
pub fn has_focus(thread: &ITfThreadMgr, context: &ITfContext) -> bool {
    unsafe { thread.IsThreadFocus() }.is_ok_and(|f| f.as_bool()) && focused(thread).is_some_and(|f| same(&f, context))
}

pub struct Selection {
    pub range: ITfRange,
    pub active_end: TfActiveSelEnd,
}

/// 既定の選択範囲 (キャレット)
pub fn selection(cookie: u32, context: &ITfContext) -> Option<Selection> {
    let mut selections = [TF_SELECTION::default()];
    let mut fetched = 0u32;
    unsafe { context.GetSelection(cookie, TF_DEFAULT_SELECTION, &mut selections, &mut fetched) }.ok()?;
    let [selection] = selections;
    let range = ManuallyDrop::into_inner(selection.range);
    if fetched == 0 {
        return None;
    }
    Some(Selection { range: range?, active_end: selection.style.ase })
}

/// 選択位置を範囲にする。active_end が TF_AE_NONE ならキャレット
pub fn select(cookie: u32, context: &ITfContext, range: &ITfRange, active_end: TfActiveSelEnd) -> bool {
    let selection =
        TF_SELECTION { range: ManuallyDrop::new(Some(range.clone())), style: TF_SELECTIONSTYLE { ase: active_end, fInterimChar: false.into() } };
    let selections = [selection];
    let result = unsafe { context.SetSelection(cookie, &selections) };
    let [selection] = selections;
    drop(ManuallyDrop::into_inner(selection.range));
    result.is_ok()
}

pub fn select_caret(cookie: u32, context: &ITfContext, range: &ITfRange) -> bool {
    select(cookie, context, range, TF_AE_NONE)
}

/// 範囲の文字 (最大 max 文字)
pub fn text(cookie: u32, range: &ITfRange, max: usize) -> Option<Wide> {
    let mut buffer = vec![0u16; max];
    let mut length = 0u32;
    unsafe { range.GetText(cookie, 0, &mut buffer, &mut length) }.ok()?;
    buffer.truncate(length as usize);
    Some(Wide(buffer))
}

/// 範囲の文字がちょうど expected か (アプリが書き換えていないか)
pub fn text_is(cookie: u32, range: &ITfRange, expected: &Wide) -> bool {
    text(cookie, range, expected.len() + 1).is_some_and(|actual| actual == *expected)
}

pub fn set_text(cookie: u32, range: &ITfRange, text: &[u16]) -> bool {
    unsafe { range.SetText(cookie, 0, text) }.is_ok()
}

pub fn clone(range: &ITfRange) -> Option<ITfRange> {
    unsafe { range.Clone() }.ok()
}

/// 範囲の端だけの空の範囲
pub fn collapsed(cookie: u32, range: &ITfRange, end: bool) -> Option<ITfRange> {
    let point = clone(range)?;
    unsafe { point.Collapse(cookie, if end { TF_ANCHOR_END } else { TF_ANCHOR_START }) }.ok()?;
    Some(point)
}

/// 範囲の先頭から offset 文字目から length 文字の範囲
pub fn sub_range(cookie: u32, range: &ITfRange, offset: usize, length: usize) -> Option<ITfRange> {
    let part = collapsed(cookie, range, false)?;
    let mut moved = 0;
    unsafe {
        part.ShiftEnd(cookie, i32::try_from(offset + length).ok()?, &mut moved, std::ptr::null()).ok()?;
        part.ShiftStart(cookie, i32::try_from(offset).ok()?, &mut moved, std::ptr::null()).ok()?;
    }
    Some(part)
}

/// 範囲の始まりを count 文字前に動かす。動けた文字数
pub fn extend_back(cookie: u32, range: &ITfRange, count: usize) -> usize {
    let mut moved = 0;
    let requested = -i32::try_from(count).unwrap_or(i32::MAX);
    let _ = unsafe { range.ShiftStart(cookie, requested, &mut moved, std::ptr::null()) };
    moved.unsigned_abs() as usize
}

/// a の位置が b の範囲の中か (始まりも終わりも含む)
pub fn inside(cookie: u32, a: &ITfRange, b: &ITfRange) -> Option<bool> {
    unsafe {
        let start = a.CompareStart(cookie, b, TF_ANCHOR_START).ok()?;
        let end = a.CompareEnd(cookie, b, TF_ANCHOR_END).ok()?;
        Some(start >= 0 && end <= 0)
    }
}

/// a がキャレット (空の範囲) で、b の終わりにある
pub fn caret_at_end(cookie: u32, a: &ITfRange, b: &ITfRange) -> bool {
    unsafe { a.IsEmpty(cookie) }.is_ok_and(|e| e.as_bool()) && unsafe { a.IsEqualEnd(cookie, b, TF_ANCHOR_END) }.is_ok_and(|e| e.as_bool())
}

pub fn window_of(context: &ITfContext) -> Option<HWND> {
    unsafe { context.GetActiveView().ok()?.GetWnd().ok() }.filter(|w| !w.is_invalid())
}

/// 範囲の画面上の位置。分からないときは None。
/// clipped: 範囲が入力欄の表示範囲からはみ出していても (clipped)、アプリが返した四角形を使う
pub fn text_ext(cookie: u32, context: &ITfContext, range: &ITfRange, clipped: bool) -> Option<Rect> {
    text_ext_details(cookie, context, range).ok()?.position(clipped)
}

#[derive(Debug)]
pub struct TextExt {
    rect: Rect,
    clipped: bool,
}

impl TextExt {
    // 上側のモニターでは座標が負になる。不可視を表すゼロ矩形で下端を画面原点まで伸ばさない (#2249)。
    fn include_end(mut self, end: Option<Rect>) -> Self {
        if !self.rect.is_empty()
            && let Some(last) = end.filter(|r| !r.is_empty())
        {
            self.rect.bottom = self.rect.bottom.max(last.bottom);
        }
        self
    }

    pub fn position(&self, use_clipped: bool) -> Option<Rect> {
        ((use_clipped || !self.clipped) && self.rect != Rect::default()).then_some(self.rect)
    }
}

/// 折り返した文節の先頭行しか返さないアプリでも、候補が続きの行を覆わないようにする。
pub fn candidate_ext(cookie: u32, context: &ITfContext, range: &ITfRange) -> windows::core::Result<TextExt> {
    let extent = text_ext_details(cookie, context, range)?;
    let end = collapsed(cookie, range, true).and_then(|point| text_ext(cookie, context, &point, false));
    Ok(extent.include_end(end))
}

pub fn text_ext_details(cookie: u32, context: &ITfContext, range: &ITfRange) -> windows::core::Result<TextExt> {
    let view = unsafe { context.GetActiveView()? };
    let mut rect = RECT::default();
    let mut was_clipped = false.into();
    unsafe { view.GetTextExt(cookie, range, &mut rect, &mut was_clipped)? };
    Ok(TextExt { rect: to_rect(rect), clipped: was_clipped.as_bool() })
}

pub fn to_rect(rect: RECT) -> Rect {
    Rect { left: rect.left, top: rect.top, right: rect.right, bottom: rect.bottom }
}

/// このスレッドの Win32 のキャレットの画面上の位置
pub fn system_caret() -> Option<Rect> {
    system_caret_details().ok()?.position
}

pub struct SystemCaret {
    pub window: HWND,
    pub client_rect: Rect,
    pub position: Option<Rect>,
}

pub fn system_caret_details() -> windows::core::Result<SystemCaret> {
    let mut info = GUITHREADINFO { cbSize: size_of::<GUITHREADINFO>() as u32, ..Default::default() };
    unsafe { GetGUIThreadInfo(GetCurrentThreadId(), &mut info)? };
    Ok(SystemCaret { window: info.hwndCaret, client_rect: to_rect(info.rcCaret), position: caret_screen_rect(&info) })
}

fn caret_screen_rect(info: &GUITHREADINFO) -> Option<Rect> {
    if info.hwndCaret.is_invalid() || info.rcCaret.bottom <= info.rcCaret.top {
        return None;
    }
    let mut point = POINT { x: info.rcCaret.left, y: info.rcCaret.top };
    if !unsafe { ClientToScreen(info.hwndCaret, &mut point) }.as_bool() || (point.x == 0 && point.y == 0) {
        return None;
    }
    let width = info.rcCaret.right.saturating_sub(info.rcCaret.left).max(1);
    let height = info.rcCaret.bottom.saturating_sub(info.rcCaret.top);
    Some(Rect { left: point.x, top: point.y, right: point.x.saturating_add(width), bottom: point.y.saturating_add(height) })
}

/// 選択範囲の動く側の端の画面上の位置 (入力モードの表示)。
/// Terminal の UI Automation の選択範囲は実際のカーソル位置とは限らないので、TSF の入力コンテキストから取り、取れなければ Win32 のキャレット
pub fn caret_rect(cookie: u32, context: &ITfContext) -> Option<Rect> {
    let selection = selection(cookie, context)?;
    let caret = collapsed(cookie, &selection.range, selection.active_end != TF_AE_START)?;
    text_ext(cookie, context, &caret, false).or_else(system_caret)
}

/// IME を使わない文書 (パスワード欄の種類は read_scope で見る)
pub fn disabled(context: &ITfContext) -> bool {
    let Ok(compartments) = context.cast::<ITfCompartmentMgr>() else { return false };
    [GUID_COMPARTMENT_KEYBOARD_DISABLED, GUID_COMPARTMENT_EMPTYCONTEXT]
        .iter()
        .any(|guid| unsafe { compartments.GetCompartment(guid) }.is_ok_and(|c| unsafe { c.GetValue() }.is_ok_and(|v| i4(&v).is_some_and(|n| n != 0))))
}

pub fn i4(value: &VARIANT) -> Option<i32> {
    unsafe { (value.Anonymous.Anonymous.vt == VT_I4).then(|| value.Anonymous.Anonymous.Anonymous.lVal) }
}

pub fn variant_i4(value: i32) -> VARIANT {
    VARIANT::from(value)
}

pub fn clear_attribute(cookie: u32, context: &ITfContext, range: &ITfRange) {
    if let Ok(property) = unsafe { context.GetProperty(&GUID_PROP_ATTRIBUTE) } {
        let _ = unsafe { property.Clear(cookie, range) };
    }
}

pub fn set_attribute(cookie: u32, context: &ITfContext, range: &ITfRange, atom: Option<u32>) {
    if let Some(atom) = atom
        && let Ok(property) = unsafe { context.GetProperty(&GUID_PROP_ATTRIBUTE) }
    {
        let value = variant_i4(atom as i32);
        let _ = unsafe { property.SetValue(cookie, range, &value) };
    }
}

/// 入力欄の種類
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub enum Scope {
    Regular(Traits),
    Password,
    /// 種類の値はあるのに中身を読めない (パスワード欄かもしれないので、打った文字と周辺の文字を送らない)
    Unreadable,
}

/// 種類を決めていない入力欄
impl Default for Scope {
    fn default() -> Self {
        Scope::Regular(Traits::default())
    }
}

/// 入力欄の種類の一覧から、Core に知らせるもの
fn traits(list: &[InputScope]) -> Traits {
    Traits {
        private: list.contains(&IS_PRIVATE),
        numeric: list.iter().any(|&s| {
            matches!(
                s,
                IS_DIGITS
                    | IS_NUMBER
                    | IS_NUMBER_FULLWIDTH
                    | IS_TELEPHONE_FULLTELEPHONENUMBER
                    | IS_TELEPHONE_COUNTRYCODE
                    | IS_TELEPHONE_AREACODE
                    | IS_TELEPHONE_LOCALNUMBER
            )
        }),
        email: list.iter().any(|&s| matches!(s, IS_EMAIL_SMTPEMAILADDRESS | IS_EMAIL_USERNAME)),
    }
}

/// 入力欄の種類 (InputScope) のプロパティ。{1713DD5A-68E7-4A5B-9AF6-592A595C778D}
const PROP_INPUTSCOPE: GUID = GUID::from_u128(0x1713dd5a_68e7_4a5b_9af6_592a595c778d);

pub fn input_scope_property() -> &'static GUID {
    &PROP_INPUTSCOPE
}

/// パスワード・暗証番号の入力欄か (入力欄の種類で知らせてくるアプリ向け。ストアアプリの PasswordBox など)
fn secret(scope: InputScope) -> bool {
    [IS_PASSWORD, IS_NUMERIC_PASSWORD, IS_NUMERIC_PIN, IS_ALPHANUMERIC_PIN, IS_ALPHANUMERIC_PIN_SET].contains(&scope)
}

/// Chromium 系のブラウザーか。本物のパスワード欄では、Chromium は IME を無効にした入力欄 (空の文書) に切り替える (disabled で分かる)。
/// 一方で、ふつうの入力欄 (Twitch のコメント欄・U-NEXT の検索欄など) を、アプリが知らせる入力欄の種類でパスワードと言ってくることがある (#878)
fn chromium() -> bool {
    static CHROMIUM: std::sync::OnceLock<bool> = std::sync::OnceLock::new();
    *CHROMIUM.get_or_init(|| {
        let name = process_name();
        ["chrome", "msedge", "brave", "vivaldi", "opera", "chromium"].iter().any(|b| name.eq_ignore_ascii_case(b))
    })
}

/// 1 つのプロパティが言う種類
#[derive(Default)]
struct Scopes {
    secret: bool,
    traits: Traits,
    unreadable: bool,
}

fn read_property(cookie: u32, property: &ITfReadOnlyProperty, range: &ITfRange) -> Scopes {
    // 問い合わせられない: 種類を決めていないのと同じ
    let Ok(value) = (unsafe { property.GetValue(cookie, range) }) else { return Scopes::default() };
    let vt = unsafe { value.Anonymous.Anonymous.vt };
    // 種類を決めていない入力欄は VT_EMPTY・VT_NULL か空の VT_UNKNOWN。それ以外の形は知らないので読めなかったとする
    if vt == VT_EMPTY || vt == VT_NULL {
        return Scopes::default();
    }
    if vt != VT_UNKNOWN {
        return Scopes { unreadable: true, ..Scopes::default() };
    }
    let Some(unknown) = (unsafe { &*value.Anonymous.Anonymous.Anonymous.punkVal }).as_ref() else { return Scopes::default() };
    let Ok(scope) = unknown.cast::<ITfInputScope>() else { return Scopes { unreadable: true, ..Scopes::default() } };
    let mut scopes: *mut InputScope = std::ptr::null_mut();
    let mut count = 0u32;
    if unsafe { scope.GetInputScopes(&mut scopes, &mut count) }.is_err() || (scopes.is_null() && count != 0) {
        return Scopes { unreadable: true, ..Scopes::default() };
    }
    let list = if scopes.is_null() { &[][..] } else { unsafe { std::slice::from_raw_parts(scopes, count as usize) } };
    let result = Scopes { secret: list.iter().any(|s| secret(*s)), traits: traits(list), unreadable: false };
    if !scopes.is_null() {
        unsafe { CoTaskMemFree(Some(scopes.cast())) };
    }
    result
}

/// 入力欄の種類を読む (同じ入力欄のまま、アプリが種類をパスワードに変えることがあるので、出来事ごとに読み直す)。
/// 入力欄が開いたときに非同期の編集セッションで読むと、それが終わるまでキーが届かなくなるアプリがあるので、キーの編集セッションの中で読む。
/// 種類は 2 か所にある: Windows が持つもの (SetInputScope などで決めたもの) と、アプリが自分で知らせるもの (自前で TSF に対応したアプリ。ブラウザーなど)。
/// 問い合わせ自体ができないとき (対応していないアプリ・選択が無い) は、種類を決めていない入力欄と同じにする
/// (止めると、そのアプリでは Meltype IME がまったく使えなくなるため)
pub fn read_scope(cookie: u32, context: &ITfContext) -> Scope {
    let windows_property = unsafe { context.GetProperty(&PROP_INPUTSCOPE) }.ok().and_then(|p| p.cast::<ITfReadOnlyProperty>().ok());
    let app_property = unsafe { context.GetAppProperty(&PROP_INPUTSCOPE) }.ok();
    if windows_property.is_none() && app_property.is_none() {
        return Scope::default();
    }
    let Some(selection) = selection(cookie, context) else { return Scope::default() };
    let windows = windows_property.map(|p| read_property(cookie, &p, &selection.range)).unwrap_or_default();
    let app = app_property.map(|p| read_property(cookie, &p, &selection.range)).unwrap_or_default();
    // Chromium 系のブラウザーで、アプリだけがパスワードと言い、IME も無効にしていない入力欄は、パスワード欄とみなさない (#878)。
    // Chromium はパスワード欄も IS_PRIVATE で知らせるので、IME の無効化と両方が揃ったときだけパスワード欄とする
    let browser_field = chromium() && !windows.secret;
    let secret =
        windows.secret || (app.secret && (!browser_field || disabled(context))) || (app.traits.private && browser_field && disabled(context));
    if app.secret && !secret {
        log!("アプリがパスワード欄と知らせてきましたが、IME を無効にしていないので入力欄として扱います");
    }
    if secret {
        Scope::Password
    } else if windows.unreadable || app.unreadable {
        log!("入力欄の種類を読めないので、キーや周辺の文字を送りません");
        Scope::Unreadable
    } else {
        Scope::Regular(windows.traits | app.traits)
    }
}

/// 確定した文字のうち、anchor (変換中の文字かキャレット) より前の 4000 文字と後ろの 20 文字。
/// 前を 4000 文字読むのは、コードエディターで複数行のコメント・文字列の中かを見分けるため (コードでなければ Meltype.exe が 20 文字にする)
pub fn surrounding(cookie: u32, anchor: &ITfRange) -> Option<(Wide, Wide)> {
    const BEFORE: usize = 4000;
    const AFTER: usize = 20;
    let before_range = collapsed(cookie, anchor, false)?;
    extend_back(cookie, &before_range, BEFORE);
    let before = text(cookie, &before_range, BEFORE)?;
    let after = collapsed(cookie, anchor, true)
        .and_then(|after_range| {
            let mut moved = 0;
            unsafe { after_range.ShiftEnd(cookie, AFTER as i32, &mut moved, std::ptr::null()) }.ok()?;
            text(cookie, &after_range, AFTER)
        })
        .unwrap_or_default();
    Some((before, after))
}

/// 一時的なコンテキスト (TF_SS_TRANSITORY。Chromium などが IME のためだけに作る、確定すると中身が消える文書)
pub fn transitory(context: &ITfContext) -> bool {
    const TF_SS_TRANSITORY: u32 = 4;
    unsafe { context.GetStatus() }.is_ok_and(|s| s.dwStaticFlags & TF_SS_TRANSITORY != 0)
}

#[cfg(test)]
mod tests {
    use super::*;

    #[test]
    fn candidate_anchor_includes_wrapped_end_only_when_visible() {
        let rect = Rect { left: 20, top: -100, right: 120, bottom: -80 };
        let anchor = |end| TextExt { rect, clipped: false }.include_end(end).position(true);
        let caret = Rect { left: 30, right: 30, top: -80, bottom: -60 };
        assert_eq!(anchor(Some(caret)), Some(Rect { bottom: -60, ..rect }));
        assert_eq!(anchor(Some(Rect::default())), Some(rect));
        assert_eq!(anchor(None), Some(rect));
        assert_eq!(anchor(Some(Rect { top: -120, bottom: -100, ..caret })), Some(rect));
        assert_eq!(TextExt { rect: Rect::default(), clipped: true }.include_end(Some(caret)).position(true), None);
    }
}
