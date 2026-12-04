// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

namespace Meltype.DevTools;

internal static class AssertExtensions
{
    // xUnit の Assert.Equal はメッセージを受け取らない。テストは 1 つのメソッドで多くの例を確かめるので、外れた例をメッセージで示す
    extension(Assert)
    {
        public static void Equal<T>(T expected, T actual, string message)
        {
            if (!EqualityComparer<T>.Default.Equals(expected, actual)) Assert.Fail($"{message} 期待値: {expected} / 実際: {actual}");
        }
    }
}
