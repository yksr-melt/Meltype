// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 Meltype Contributors

using Meltype.Composition;

namespace Meltype.Ime.Features;

/// <summary>
/// 確定し直し (DeleteBefore) を、フロントが渡したキャレットの前の文字と照合する。消す文字 (Expect) がキャレットの前に無い・
/// キャレットの前が分からない・消せない入力欄・変換中の文字の外を書き換える (今の語が無い) ときは、前の文字を消さずに今の語 (Current。無ければ Text) だけを入れる。
/// 定型文の置き換えも照合するので、定型文より前に置く。
/// </summary>
internal sealed class RecommitCheck : StatelessMiddleware<SessionCore>
{
    public override TurnOutput Handle(Turn<SessionCore> turn, Next<SessionCore> next)
    {
        var output = next(turn);
        var result = output.Result;
        if (!result.Commits.Any(edit => edit.DeleteBefore > 0)) return output;
        var field = turn.Event.Field;
        var before = field?.Before;
        var edits = new List<TextEdit>(result.Commits.Count);
        foreach (var edit in result.Commits)
        {
            var verified = edit.DeleteBefore == 0 ||
                before is not null && edit.Expect is { } expect && expect.Length == edit.DeleteBefore && before.EndsWith(expect, StringComparison.Ordinal) &&
                turn.Core.CanDeleteSurrounding && !(field?.Composing == true && edit.Current is null);
            var applied = verified ? edit : edit with { DeleteBefore = 0, Text = edit.Current ?? edit.Text, Expect = null, Current = null };
            if (!verified) Diagnostics.Log.Decision("確定し直す文字がキャレットの前に無いので、前の文字を消しません");
            before = before is null ? null : before[..^applied.DeleteBefore] + applied.Text;
            edits.Add(applied);
        }
        return output with { Result = result with { Commits = edits } };
    }
}
