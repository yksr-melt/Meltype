// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Config;
using Meltype.Ime;

namespace Meltype.Tests;

public static class FieldKindTests
{
    [Fact]
    public static void GameTerminal_IsOnlyAGame()
    {
        var field = new ImeField { Traits = [ImeTrait.Game, ImeTrait.Terminal] };
        Assert.Equal(new FieldKind.Game(Chat: false), FieldKind.Of(new Settings(), field, FieldKind.Text.Instance));
    }

    [Fact]
    public static void EventWithoutField_KeepsThePreviousKind()
    {
        var previous = new FieldKind.Code(Terminal: true, JapaneseLine: true);
        Assert.Same(previous, FieldKind.Of(new Settings(), null, previous));
    }
}
