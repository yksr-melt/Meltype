// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! Meltype.exe (TipServer) とのパイプの 1 メッセージ = 1 JSON。
//! 要求は TipServer.cs の TipRequest、応答は src/Meltype.Core/Ime/ImeProtocol.cs の ImeOutput と SessionResult.ToJson が定義する。
//! 別ビルドの impl とは通信しない (Meltype.exe が `{"stale":true}` を返す) ので、後方互換性は要らない。

mod request;
mod response;
#[cfg(test)]
mod tests;

pub use request::*;
pub use response::*;

/// 画面上の四角形 (物理ピクセル)。
#[derive(Clone, Copy, Debug, Default, PartialEq, Eq)]
pub struct Rect {
    pub left: i32,
    pub top: i32,
    pub right: i32,
    pub bottom: i32,
}

impl Rect {
    pub fn is_empty(&self) -> bool {
        self.bottom <= self.top
    }

    /// 入力位置として使える高さか。200 以上は、入力欄全体など、キャレットでない四角形を返すアプリがあるため使わない
    pub fn is_caret(&self) -> bool {
        !self.is_empty() && self.bottom.saturating_sub(self.top) < 200
    }
}
