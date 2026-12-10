// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

//! TSF の文字列 (UTF-16)。本体の文字数 (removeBefore の長さ・caretBack) も UTF-16 の単位なので、応答の文字列は読んだ時点で UTF-16 にする。

use serde::{Deserialize, Deserializer};

#[derive(Clone, Debug, Default, PartialEq, Eq)]
pub struct Wide(pub Vec<u16>);

impl Wide {
    pub fn len(&self) -> usize {
        self.0.len()
    }

    pub fn is_empty(&self) -> bool {
        self.0.is_empty()
    }

    pub fn as_slice(&self) -> &[u16] {
        &self.0
    }

    /// JSON に載せる文字列。対になっていないサロゲートは U+FFFD にする (本体の照合に失敗して、確定し直さないだけ)
    pub fn to_string_lossy(&self) -> String {
        String::from_utf16_lossy(&self.0)
    }

    /// 終端の 0 を付けたもの (Win32 の文字列を受け取る関数に渡す)
    pub fn to_terminated(&self) -> Vec<u16> {
        self.0.iter().copied().chain(std::iter::once(0)).collect()
    }

    pub fn concat(parts: &[&Wide]) -> Wide {
        Wide(parts.iter().flat_map(|w| w.0.iter().copied()).collect())
    }
}

impl From<&str> for Wide {
    fn from(text: &str) -> Self {
        Wide(text.encode_utf16().collect())
    }
}

impl From<&[u16]> for Wide {
    fn from(text: &[u16]) -> Self {
        Wide(text.to_vec())
    }
}

impl<'de> Deserialize<'de> for Wide {
    fn deserialize<D: Deserializer<'de>>(deserializer: D) -> Result<Self, D::Error> {
        String::deserialize(deserializer).map(|s| Wide::from(s.as_str()))
    }
}
