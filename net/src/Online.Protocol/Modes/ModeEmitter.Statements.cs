// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
namespace Online.Protocol;

// Statements. An action pushes its arguments in order (the seat first) and then Action; a seat variable is stored
// with the seat pushed before the value (StoreSeatVar pops the value, then the seat). `x op= e` loads x, works it
// with e and stores it back.
internal sealed partial class ModeEmitter
{
    private void Statements(IReadOnlyList<ModeStatement> statements)
    {
        var mark = _locals.Count;
        foreach (var statement in statements)
        {
            Statement(statement);
        }
        Free(mark);
    }

    private void Statement(ModeStatement statement)
    {
        In(statement.Line);
        _line = statement.Line;
        switch (statement)
        {
            case ModeLocal local:
                LocalStatement(local);
                break;
            case ModeAssign assign:
                Assign(assign);
                break;
            case ModeIf branch:
                If(branch);
                break;
            case ModeForEach loop when loop.Keys.Count == 0:
                Seats(loop.Line, loop.Bound, loop.Where, _ => Statements(loop.Body), false, loop.Set);
                break;
            case ModeForEach loop:
                Sorted(loop);
                break;
            case ModeRepeat repeat:
                Repeat(repeat);
                break;
            case ModeActionStatement action:
                Act(action);
                break;
            case ModeWait wait:
                Wait(wait);
                break;
            case ModeCallStatement call:
                if (names.Find(call.Call.Function) is not { Kind: ModeNameKind.Sub })
                {
                    throw new ModeCompileException(call.Line, $"'{call.Call.Function}' is not a sub: call takes a sub");
                }
                Inline(call.Call, true);
                break;
            case ModeReturn back:
                Return(back);
                break;
            default:
                throw new ModeCompileException(statement.Line, "this statement is not of api 1");
        }
        _nesting--;
    }

    private void LocalStatement(ModeLocal local)
    {
        if (local.Value is null)
        {
            Zero(local.Type);
        }
        else
        {
            Value(local.Value, local.Type, $"the {ModeTypeWord(local.Type)} {local.Name}");
        }
        StoreTo(Declare(local.Line, local.Name, local.Type));
    }

    /// <summary>A type's start value: 0, false, none, the empty set, a vec of zeros.</summary>
    private void Zero(ModeType type)
    {
        for (var k = 0; k < Width(type); k++)
        {
            Push(type == ModeType.Seat ? -1 : 0);
        }
    }

    private static string ModeTypeWord(ModeType type) => ModeTypes.Name(type)[(type == ModeType.Int ? 3 : 2)..];

    private void Assign(ModeAssign assign)
    {
        switch (assign.Target)
        {
            case ModeName name when FindLocal(name.Name) is { } local:
                if (local.Fixed)
                {
                    throw new ModeCompileException(assign.Line, $"'{name.Name}' is the seat the rule or loop is on: it cannot be assigned");
                }
                Work(assign, local.Type, $"the {ModeTypeWord(local.Type)} {name.Name}", () => LoadFrom(local));
                StoreTo(local);
                break;
            case ModeName name when names.Find(name.Name) is { Kind: ModeNameKind.Global } global:
                Work(assign, global.Type, $"the {ModeTypeWord(global.Type)} {name.Name}", () => Op(ModeOp.LoadGlobal, global.Index));
                Op(ModeOp.StoreGlobal, global.Index);
                break;
            case ModeName name:
                throw new ModeCompileException(assign.Line, names.Find(name.Name) switch
                {
                    { Kind: ModeNameKind.Const } => $"'{name.Name}' is a constant: it cannot be assigned",
                    { Kind: ModeNameKind.Param } => $"'{name.Name}' is a parameter: the lobby sets it, a rule cannot",
                    { Kind: ModeNameKind.SeatVariable } => $"'{name.Name}' is kept per seat: write seat.{name.Name} or s.{name.Name}",
                    { Kind: ModeNameKind.TeamVariable } => $"'{name.Name}' is kept per team: write seat.team.{name.Name} or s.team.{name.Name}",
                    { Kind: ModeNameKind.Sub } => $"'{name.Name}' is a sub: it cannot be assigned",
                    _ => $"'{name.Name}' is not declared",
                });
            case ModeField field:
                AssignField(assign, field);
                break;
            default:
                throw new ModeCompileException(assign.Line, "only a variable or a seat's field can be assigned");
        }
    }

    /// <summary>The value an assignment stores, on the stack: <c>e</c> for <c>=</c>, else the target loaded, worked
    /// with e (a set's <c>+=</c> and <c>-=</c> add and take away a seat or a set).</summary>
    private void Work(ModeAssign assign, ModeType type, string what, Action load)
    {
        if (assign.Operator == "=")
        {
            Value(assign.Value, type, what);
            return;
        }
        if (type == ModeType.Seats && assign.Operator is "+=" or "-=")
        {
            load();
            Value(assign.Value, ModeType.Seats, what);
            Op(assign.Operator == "+=" ? ModeOp.BitOr : ModeOp.BitAndNot);
            return;
        }
        if (!ModeTypes.IsNumber(type))
        {
            throw new ModeCompileException(assign.Line, $"'{assign.Operator}' works numbers, and {what} is {ModeTypes.Name(type)}");
        }
        load();
        Value(assign.Value, type, what);
        var o = ModeOperators.Binary[assign.Operator[..1]];
        Op(type == ModeType.Real ? o.RealOp!.Value : o.IntOp!.Value);
    }

    private void AssignField(ModeAssign assign, ModeField field)
    {
        if (IsRace(field.Target))
        {
            var live = ModeWords.Actions.FirstOrDefault(a => a.Name == "race." + field.Field);
            if (live.Name is null)
            {
                throw new ModeCompileException(assign.Line, $"race.{field.Field} is the game's to say: it cannot be assigned");
            }
            var liveRead = ModeWords.RaceReads.First(r => r.Name == field.Field);
            Work(assign, live.Args[0], $"race.{field.Field}", () => Op(ModeOp.RaceRead, (long)liveRead.Id));
            Used.TryAdd(live.Id, assign.Line);
            Op(ModeOp.Action, (long)live.Id);
            return;
        }
        if (field.Target is ModeField { Field: "team" } team && names.Variable(field.Field, ModeNameKind.TeamVariable) is { } kept)
        {
            Value(team.Target, ModeType.Seat, $"'.team.{field.Field}'");
            Work(assign, kept.Type, $"the {ModeTypeWord(kept.Type)} {field.Field}", () =>
            {
                Emit(team.Target);
                Op(ModeOp.LoadTeamVar, kept.Index);
            });
            Op(ModeOp.StoreTeamVar, kept.Index);
            return;
        }
        if (field.Target is ModeField { Field: "base", Target: ModeField { Field: "stat" } })
        {
            throw new ModeCompileException(assign.Line, $"seat.stat.base.{field.Field} is the machine's own: write seat.stat.{field.Field}");
        }
        if (field.Target is ModeField { Field: "stat" } stat)
        {
            var word = ModeWords.Actions.FirstOrDefault(a => a.Name == "seat.stat." + field.Field);
            if (word.Name is null)
            {
                throw new ModeCompileException(assign.Line, $"a seat has no stat '{field.Field}': {StatNames()}");
            }
            var current = ModeWords.SeatReads.First(r => r.Name == "stat." + field.Field);
            Value(stat.Target, ModeType.Seat, $"'.stat.{field.Field}'");
            Work(assign, word.Args[1], $"seat.stat.{field.Field}", () =>
            {
                Emit(stat.Target);
                Op(ModeOp.SeatRead, (long)current.Id);
            });
            Used.TryAdd(word.Id, assign.Line);
            Written("stat." + field.Field, assign);
            Op(ModeOp.Action, (long)word.Id);
            return;
        }
        var action = ModeWords.Actions.FirstOrDefault(a => a.Name == "seat." + field.Field);
        var read = ModeWords.SeatReads.FirstOrDefault(r => r.Name == field.Field);
        Value(field.Target, ModeType.Seat, $"'.{field.Field}'");
        if (action.Name is not null && ModeWords.ActionChoices.TryGetValue((action.Id, 1), out var choice))
        {
            if (assign.Operator != "=")
            {
                throw new ModeCompileException(assign.Line, $"seat.{field.Field} takes a name: write seat.{field.Field} = {ModeWords.Choices[choice][0]};");
            }
            Choice(assign.Value, choice, $"seat.{field.Field}");
            Op(ModeOp.Action, (long)action.Id);
            return;
        }
        if (action.Name is not null)
        {
            Written(field.Field, assign);
            Work(assign, action.Args[1], $"seat.{field.Field}", () =>
            {
                Emit(field.Target);
                Op(ModeOp.SeatRead, (long)read.Id);
            });
            Op(ModeOp.Action, (long)action.Id);
            return;
        }
        if (names.Find(field.Field) is { Kind: ModeNameKind.SeatVariable } variable)
        {
            Work(assign, variable.Type, $"the {ModeTypeWord(variable.Type)} {field.Field}", () =>
            {
                Emit(field.Target);
                Op(ModeOp.LoadSeatVar, variable.Index);
            });
            Op(ModeOp.StoreSeatVar, variable.Index);
            return;
        }
        throw new ModeCompileException(assign.Line, read.Name is not null
            ? $"seat.{field.Field} is the game's to say: it cannot be assigned"
            : $"a seat has no '{field.Field}' (neither a word of api {ModeWords.ApiVersion} nor a seat variable)");
    }

    private void If(ModeIf branch)
    {
        Value(branch.Condition, ModeType.Bool, "if");
        var otherwise = JumpAhead(ModeOp.JumpIfZero);
        Statements(branch.Then);
        if (branch.Else is null)
        {
            Land(otherwise);
            return;
        }
        var end = JumpAhead(ModeOp.Jump);
        Land(otherwise);
        Statements(branch.Else);
        Land(end);
    }

    /// <summary><c>for each ... by</c>: the seats that pass, each with its keys, into a sort buffer (the loops'
    /// depth: 0, or 1 inside another sorted loop); SortRun; then the buffer's walk, until SortNext gives -1.</summary>
    private void Sorted(ModeForEach loop)
    {
        if (_sorts >= ModeWords.Sorts)
        {
            throw new ModeCompileException(loop.Line, $"sorted loops (for each ... by) nest at most {ModeWords.Sorts} deep");
        }
        if (loop.Keys.Count > 8)
        {
            throw new ModeCompileException(loop.Line, "a sorted loop takes at most 8 keys");
        }
        var buffer = _sorts;
        int descending = 0, reals = 0;
        _sorts++;   // (a key's own sorted helper takes the next buffer)
        Op(ModeOp.SortBegin, buffer);
        Seats(loop.Line, loop.Bound, loop.Where, seat =>
        {
            for (var k = 0; k < loop.Keys.Count; k++)
            {
                reals |= Key(loop.Keys[k].Key) == ModeType.Real ? 1 << k : 0;
                descending |= loop.Keys[k].Descending ? 1 << k : 0;
            }
            Op(ModeOp.LoadLocal, seat.Slot);
            Op(ModeOp.SortAdd, buffer, loop.Keys.Count);
        }, true, loop.Set);
        Op(ModeOp.SortRun, buffer, loop.Keys.Count, descending, reals);
        var mark = _locals.Count;
        var walked = Bind(loop.Line, loop.Bound);
        _seatLoops++;
        Loop(ModeWords.Seats, () =>
        {
            Op(ModeOp.SortNext, buffer);
            Op(ModeOp.Dup);
            Push(-1);
            Op(ModeOp.IEq);
            return [JumpAhead(ModeOp.JumpIfNotZero)];
        }, () =>
        {
            Op(ModeOp.StoreLocal, walked.Slot);
            Statements(loop.Body);
        });
        Op(ModeOp.Pop);
        _seatLoops--;
        _sorts--;
        Free(mark);
    }

    /// <summary><c>repeat N</c>: a counter from N down to 0. N is a whole-number constant or parameter; the count takes
    /// a parameter's most.</summary>
    private void Repeat(ModeRepeat repeat)
    {
        long times;
        if (names.Fold(repeat.Count) is var (type, value) && type == ModeType.Int)
        {
            Push(value);
            times = Math.Max(0, value);
        }
        else if (repeat.Count is ModeName name && names.Find(name.Name) is { Kind: ModeNameKind.Param, Type: ModeType.Int, Param.Or: null } param)
        {
            Op(ModeOp.Param, param.Index);
            times = Math.Max(0, param.Param!.Most);
        }
        else
        {
            throw new ModeCompileException(repeat.Line, "repeat takes a whole-number constant or parameter");
        }
        var mark = _locals.Count;
        var counter = Temporary(repeat.Line, ModeType.Int);
        Op(ModeOp.StoreLocal, counter.Slot);
        Loop(times, () =>
        {
            Op(ModeOp.LoadLocal, counter.Slot);
            Push(0);
            Op(ModeOp.IGt);
            return [JumpAhead(ModeOp.JumpIfZero)];
        }, () =>
        {
            Statements(repeat.Body);
            Op(ModeOp.LoadLocal, counter.Slot);
            Push(1);
            Op(ModeOp.ISub);
            Op(ModeOp.StoreLocal, counter.Slot);
        });
        Free(mark);
    }

    private void Act(ModeActionStatement statement)
    {
        var action = ModeWords.Actions.First(a => a.Name == statement.Action);
        // show_score's (and show_time's) label and font are optional, as show_text's font is: `show_score s, n;` is `show_score s, n, "",
        // BLOCK` (0: the default label; 0: the first font), `show_text s, "T";` is `show_text s, "T", BLOCK`. A trailing argument left out
        // is a blank literal, which the loop below pushes as 0
        if (action.Id is ModeAction.ShowScore or ModeAction.ShowTime or ModeAction.ShowText)
        {
            while (statement.Arguments.Count >= 2 && statement.Arguments.Count < action.Args.Count)
            {
                statement = statement with { Arguments = [.. statement.Arguments, new ModeLiteral(statement.Line, ModeType.Int, 0, "")] };
            }
        }
        if (statement.Arguments.Count != action.Args.Count)
        {
            throw new ModeCompileException(statement.Line, $"{action.Name} takes {action.Args.Count} argument{(action.Args.Count == 1 ? "" : "s")}, not {statement.Arguments.Count}");
        }
        for (var i = 0; i < statement.Arguments.Count; i++)
        {
            if (statement.Arguments[i] is ModeLiteral { Type: ModeType.Seat, Bits: -1 })
            {
                warnings.Add(ModeCompiler.Message(statement.Line, $"{action.Name} on none does nothing"));
            }
            if (action.Id is ModeAction.ShowScore or ModeAction.ShowTime or ModeAction.ShowText && statement.Arguments[i] is ModeLiteral { Text: "", Type: ModeType.Int } && i >= 2)
            {
                Push(0);  // (the font left out: the first, BLOCK)
                continue;
            }
            if (ModeWords.ActionChoices.TryGetValue((action.Id, i), out var choice))
            {
                if (action.Id is ModeAction.Show or ModeAction.Hide && statement.Arguments[i] is ModeName { Name: var part } && PlacedOnly.TryGetValue(part, out var why))
                {
                    throw new ModeCompileException(statement.Line, $"{action.Name} {part}: {why} (hud_move places it)");
                }
                Choice(statement.Arguments[i], choice, action.Name);
                continue;
            }
            if (action.Id == ModeAction.Tag && i == 1 || action.Id is ModeAction.ShowScore or ModeAction.ShowTime && i == 2 || action.Id == ModeAction.ShowText && i == 1)
            {
                Push(statement.Arguments[i] is ModeLiteral { Text: "" } ? 0 : TagText(statement.Arguments[i], action.Name));
                continue;
            }
            if (action.Id == ModeAction.MapChar && i == 1)
            {
                Push(MapChar(statement.Arguments[i]));
                continue;
            }
            if (action.Id == ModeAction.Say)
            {
                Push(SayText(statement.Arguments[i]));
                continue;
            }
            Value(statement.Arguments[i], action.Args[i], action.Name);
        }
        Op(ModeOp.Action, (long)action.Id);
        Used.TryAdd(action.Id, statement.Line);
    }

    /// <summary>The number <c>tag</c> (or <c>show_score</c>, whose label, and <c>show_text</c>, whose text, are of the same table) names its text by, from 1: its
    /// place among the mode's texts, which a text joins the first time it is used. Always a constant: the package holds every text a
    /// race can draw.</summary>
    private int TagText(ModeExpr expr, string word)
    {
        if (expr is not ModeTagText text)
        {
            throw new ModeCompileException(expr.Line, word switch
            {
                "tag" => "tag takes its text in quotes: tag s, \"BOMB\";",
                "show_text" => "show_text takes its text in quotes: show_text s, \"GO\";",
                "show_time" => "show_time takes its label in quotes: show_time s, n, \"BEST\";",
                _ => "show_score takes its label in quotes: show_score s, n, \"KOS\";",
            });
        }
        if (ModeTagTexts.Refusal(text.Text) is { } refused)
        {
            throw new ModeCompileException(text.Line, word == "tag" ? refused : refused.Replace("tag", word, StringComparison.Ordinal));
        }
        // tag's settings (0.6.5): a text with other settings is another text; show_score and show_text, which draw no tag,
        // take the text whatever its settings
        var look = word == "tag" ? TagLook(text) : ModeTagLooks.Default;
        var known = word == "tag" ? TagTexts.Zip(TagLooks).ToList().FindIndex(p => p.First == text.Text && p.Second == look) : TagTexts.IndexOf(text.Text);
        if (known >= 0)
        {
            return known + 1;
        }
        if (TagTexts.Count == ModeWords.TagTexts)
        {
            throw new ModeCompileException(text.Line, $"{word}: a mode uses at most {ModeWords.TagTexts} different texts (tag's, show_score's and show_text's together{(TagLooks.Any(l => l != ModeTagLooks.Default) ? ", a text with other settings another" : "")}): \"{text.Text}\" is one more");
        }
        TagTexts.Add(text.Text);
        TagLooks.Add(look);
        return TagTexts.Count;
    }

    /// <summary>A <c>tag</c> word's settings with the defaults filled in, within the drawing's bounds; written at all, they
    /// need api 0.6.5 (the package's <c>tag_looks</c>).</summary>
    private ModeTagLookValues TagLook(ModeTagText text)
    {
        var written = text.Look ?? ModeTagLook.None;
        if (written != ModeTagLook.None && Api < ModeWords.SetupsSince[ModeSetup.TagLooks])
        {
            throw new ModeCompileException(text.Line, $"tag's size and range need api {ModeLevels.Version(ModeWords.SetupsSince[ModeSetup.TagLooks])}: this file says api {ModeLevels.Version(Api)}");
        }
        var look = new ModeTagLookValues(written.Range ?? ModeTagLooks.DefaultRange, written.SizeMin ?? ModeTagLooks.DefaultSizeMin, written.SizeMax ?? ModeTagLooks.DefaultSizeMax);
        if (ModeTagLooks.Refusal(look) is { } refused)
        {
            throw new ModeCompileException(text.Line, refused);
        }
        return look;
    }

    /// <summary>The shapes <c>map_char</c> draws by name, with no font: their codes from <see cref="MapShapes"/>, past
    /// Unicode's last code point. A new one takes the next code; a code never changes.</summary>
    internal static readonly string[] MapSymbols = ["CROWN"];

    internal const int MapShapes = 0x110000;

    /// <summary>What <c>map_char</c> draws: one Unicode character in quotes (one code point, not a control or a space),
    /// its code point; or a shape's name (MapSymbols), MapShapes + its place. Always a constant.</summary>
    private int MapChar(ModeExpr expr)
    {
        if (expr is ModeName name && FindLocal(name.Name) is null && Array.IndexOf(MapSymbols, name.Name) is var shape and >= 0)
        {
            return MapShapes + shape;
        }
        var runes = expr is ModeTagText text ? text.Text.EnumerateRunes().ToList() : [];
        if (runes is not [var c] || System.Text.Rune.IsControl(c) || System.Text.Rune.IsWhiteSpace(c))
        {
            throw new ModeCompileException(expr.Line, $"map_char takes one character in quotes, as map_char s, \"K\"; or map_char s, \"\u265B\";, or a shape: {string.Join(", ", MapSymbols)}");
        }
        return c.Value;
    }

    /// <summary>The number <c>say</c> names its text by, from 1: its place among the mode's texts, as <c>tag</c>'s. Always
    /// a constant: the package holds every text a race can show.</summary>
    private int SayText(ModeExpr expr)
    {
        if (expr is not ModeTagText text)
        {
            throw new ModeCompileException(expr.Line, "say takes its text in quotes: say \"Hold A to accelerate.\";");
        }
        if (ModeSayTexts.Refusal(text.Text) is { } refused)
        {
            throw new ModeCompileException(text.Line, refused);
        }
        var known = SayTexts.IndexOf(text.Text);
        if (known >= 0)
        {
            return known + 1;
        }
        if (SayTexts.Count == ModeWords.SayTexts)
        {
            throw new ModeCompileException(text.Line, $"say: a mode uses at most {ModeWords.SayTexts} different texts: \"{text.Text}\" is one more");
        }
        SayTexts.Add(text.Text);
        return SayTexts.Count;
    }

    /// <summary>An argument of a choice (protocol/modes.toml's <c>[[choice]]</c>): one of its names, pushed as its
    /// place; a number or anything else is refused, so a mode names what it shows.</summary>
    private void Choice(ModeExpr expr, string choice, string what)
    {
        var values = ModeWords.Choices[choice];
        var index = expr is ModeName name && FindLocal(name.Name) is null ? IndexOf(values, name.Name) : -1;
        if (index < 0)
        {
            throw new ModeCompileException(expr.Line, $"{what} takes one of {string.Join(", ", values)}");
        }
        if (ModeWords.ChoiceValuesSince.TryGetValue((choice, index), out var since) && since > Api)
        {
            throw new ModeCompileException(expr.Line, $"{what} {values[index]} needs api {ModeLevels.Version(since)}: this file says api {ModeLevels.Version(Api)}");
        }
        Push(index);
    }

    private static int IndexOf(IReadOnlyList<string> values, string name)
    {
        for (var i = 0; i < values.Count; i++)
        {
            if (values[i] == name)
            {
                return i;
            }
        }
        return -1;
    }
}

// Waits and subs.
internal sealed partial class ModeEmitter
{
    /// <summary><c>wait t [abort|restart when c];</c>: the condition's code (jumped over: the interpreter runs it from
    /// the wait record, with the saved locals), then t, then Wait, which keeps the slots in use.</summary>
    private void Wait(ModeWait wait)
    {
        if (_gameStart)
        {
            throw new ModeCompileException(wait.Line, "a wait counts steps, and game_start comes before the first one: use countdown or race_start");
        }
        if (_noWait > 0)
        {
            throw new ModeCompileException(wait.Line, "a wait stands in a rule's body (or a sub called with call), not in a sub called inside an expression or a condition");
        }
        if (_sorts > 0)
        {
            throw new ModeCompileException(wait.Line, "a rule cannot wait inside a sorted loop (for each ... by): the order is the step's");
        }
        if (Slots > ModeWords.WaitLocals)
        {
            throw new ModeCompileException(wait.Line, $"a waiting rule keeps at most {ModeWords.WaitLocals} locals (its event's seat, the loops' and a vec's three included): here it would keep {Slots}");
        }
        var condition = ModeRule.None;
        if (wait.Condition is not null)
        {
            var over = JumpAhead(ModeOp.Jump);
            condition = Here;
            _noWait++;
            Value(wait.Condition, ModeType.Bool, $"{wait.Kind} when");
            _noWait--;
            Op(ModeOp.Ret);
            Land(over);
        }
        Value(wait.Steps, ModeType.Int, "wait");
        Op(ModeOp.Wait, Slots, wait.Kind switch { "abort" => 1, "restart" => 2, _ => 0 }, condition);
        _waits = true;
    }

    /// <summary>A sub, written here: the arguments (the caller's sight) into its parameters (a new scope: the caller's
    /// locals and loop seats out of its sight), its body, its returns landed at its end; in an expression, its value
    /// pushed. A sub inside an expression may not wait.</summary>
    private ModeType? Inline(ModeCall call, bool statement)
    {
        var sub = names.Find(call.Function)!.Sub!;
        if (_subs.Any(s => s.Name == sub.Name))
        {
            throw new ModeCompileException(call.Line, $"the sub {sub.Name} calls itself: a sub may not, directly or through another");
        }
        if (call.Arguments.Count != sub.Params.Count)
        {
            throw new ModeCompileException(call.Line, $"{sub.Name} takes {sub.Params.Count} argument{(sub.Params.Count == 1 ? "" : "s")}, not {call.Arguments.Count}");
        }
        if (!statement && sub.Returns is null)
        {
            throw new ModeCompileException(call.Line, $"the sub {sub.Name} gives no value: call it as a statement, call {sub.Name}(...);");
        }
        var mark = _locals.Count;
        for (var i = 0; i < sub.Params.Count; i++)
        {
            Value(call.Arguments[i], sub.Params[i].Type, $"{sub.Name}'s {sub.Params[i].Name}");
        }
        var (scope, seen) = (_scope, _implicit.ToList());
        _scope = _locals.Count;
        _implicit.Clear();
        var parameters = sub.Params.Select(p => Declare(call.Line, p.Name, p.Type)).ToList();
        for (var i = parameters.Count - 1; i >= 0; i--)
        {
            StoreTo(parameters[i]);
        }
        Local? value = null;
        if (sub.Returns is { } type)
        {
            Zero(type);
            value = Spill(call.Line, type);
        }
        var jumps = new List<int>();
        _subs.Add((sub.Name, sub.Returns, value, jumps));
        _noWait += statement ? 0 : 1;
        Statements(sub.Body);
        _noWait -= statement ? 0 : 1;
        _subs.RemoveAt(_subs.Count - 1);
        foreach (var jump in jumps)
        {
            Land(jump);
        }
        _scope = scope;
        _implicit.AddRange(seen);
        if (!statement && value is not null)
        {
            LoadFrom(value);
        }
        Free(mark);
        return sub.Returns;
    }

    private void Return(ModeReturn back)
    {
        if (_subs.Count == 0)
        {
            throw new ModeCompileException(back.Line, "return is a sub's: a rule's body ends at its end");
        }
        var (name, type, value, jumps) = _subs[^1];
        if (back.Value is not null)
        {
            if (type is not { } wanted)
            {
                throw new ModeCompileException(back.Line, $"the sub {name} gives no value: return;");
            }
            Value(back.Value, wanted, $"{name}'s return");
            StoreTo(value!);
        }
        else if (type is not null)
        {
            throw new ModeCompileException(back.Line, $"the sub {name} gives {ModeTypes.Name(type.Value)}: return it");
        }
        jumps.Add(JumpAhead(ModeOp.Jump));
    }
}
