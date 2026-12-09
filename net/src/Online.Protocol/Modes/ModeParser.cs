// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Text;
namespace Online.Protocol;

/// <summary>Reads a mode file's tokens into its tree (the language's grammar, section 13). It knows the
/// syntax only; names and types are the compiler's. A use of a standard library macro (<see cref="ModeLibrary"/>:
/// <c>every(10s) { }</c>, <c>lives 3;</c>) is expanded here into the items it stands for, its arguments' tokens put
/// in for its parameters' names (the language's section 9).</summary>
internal sealed class ModeParser
{
    /// <summary>The language's keywords (section 12) and <c>race</c>: none may name a parameter or a variable.</summary>
    public static readonly HashSet<string> Keywords =
    [
        "mode", "api", "badge", "about", "param", "number", "delay", "switch", "choice", "default", "step", "const",
        "global", "seat", "team", "int", "real", "bool", "seats", "sub", "rule", "event", "every", "each", "when",
        "while", "do", "board", "if", "else", "for", "in", "where", "by", "desc", "repeat", "wait", "abort", "restart",
        "call", "return", "and", "or", "not", "true", "false", "none", "on", "off", "laps", "course", "macro", "race",
        "vec", "series", "carry",
    ];

    /// <summary>A macro's uses inside macros' bodies go at most this deep (the library's are two).</summary>
    private const int MostDepth = 4;

    private static readonly Dictionary<string, ModeType> Types = new()
    {
        ["int"] = ModeType.Int,
        ["real"] = ModeType.Real,
        ["bool"] = ModeType.Bool,
        ["seat"] = ModeType.Seat,
        ["seats"] = ModeType.Seats,
        ["vec"] = ModeType.Vec,
    };

    /// <summary>The helper's name of a set written as a value, <c>(seats where c)</c>; no file can name it.</summary>
    internal const string SetValue = "(where)";

    private static readonly HashSet<string> SetHelpers = ["count", "min", "max", "sum", "any", "all", "first", "last", "nth"];

    /// <summary>The helpers whose first argument is a set of seats (the others' is a value for each seat).</summary>
    private static readonly HashSet<string> OverSets = ["count", "first", "last", "nth"];

    /// <summary>The setup words, each with its parts, the longest first: "laps by course" is tried before "laps".</summary>
    private static readonly (string Name, string[] Parts)[] SetupWords =
        [.. ModeWords.Setups.Select(s => s.Name).OrderByDescending(n => n.Length).Select(n => (n, n.Split(' ')))];

    private static readonly string[] Comparisons = ["==", "!=", "<", "<=", ">", ">="];

    private static readonly string[] Assignments = ["=", "+=", "-=", "*=", "/="];

    private readonly List<ModeToken> _tokens;
    private readonly IReadOnlyDictionary<string, ModeMacro> _macros;
    private readonly int _depth;
    // A macro's expansion: the label its rules take when they have none ("every 10s").
    private readonly string _label;
    // The tokens macros' expansions have put in so far, shared with the expansions' own parsers.
    private readonly ExpandedTokens _expanded;
    private int _at;
    // The brackets, blocks and prefix words open around this token (ModeLimits).
    private int _nesting;

    private sealed class ExpandedTokens
    {
        public int Count;
    }

    private ModeParser(List<ModeToken> tokens, IReadOnlyDictionary<string, ModeMacro> macros, int depth = 0, string label = "",
        ExpandedTokens? expanded = null)
    {
        _tokens = tokens;
        _macros = macros;
        _depth = depth;
        _label = label;
        _expanded = expanded ?? new ExpandedTokens();
    }

    /// <summary>One level further in; the parser recurses only through here, so the limit holds before the stack is
    /// spent. A refusal ends the parse, so only the way out of a level that was read goes through <see cref="Out"/>.</summary>
    private void In()
    {
        if (++_nesting > ModeLimits.MostNesting)
        {
            throw ModeLimits.TooDeep(Current.Line);
        }
    }

    private void Out() => _nesting--;

    /// <summary>The file's items in its order, the header first; the uses of <paramref name="macros"/> expanded.</summary>
    public static List<ModeItem> Parse(List<ModeToken> tokens, IReadOnlyDictionary<string, ModeMacro> macros) =>
        new ModeParser(tokens, macros).File();

    /// <summary>A library's text: its macros (each with its body's tokens, kept to be put in at a use) and its subs.</summary>
    public static (Dictionary<string, ModeMacro> Macros, List<ModeSubItem> Subs) Library(List<ModeToken> tokens)
    {
        var parser = new ModeParser(tokens, new Dictionary<string, ModeMacro>());
        var macros = new Dictionary<string, ModeMacro>();
        var subs = new List<ModeSubItem>();
        while (parser.Current.Kind != ModeTokenKind.End)
        {
            if (parser.Current.Is("macro"))
            {
                var macro = parser.Macro();
                macros.Add(macro.Name, macro);
            }
            else if (parser.Current.Is("sub"))
            {
                subs.Add(parser.Sub());
            }
            else
            {
                throw parser.Error($"a library holds macros and subs, not {Describe(parser.Current)}");
            }
        }
        return (macros, subs);
    }

    private ModeToken Current => _tokens[_at];

    private ModeToken PeekToken(int ahead) => _tokens[Math.Min(_at + ahead, _tokens.Count - 1)];

    private ModeToken Take()
    {
        var token = Current;
        if (token.Kind != ModeTokenKind.End)
        {
            _at++;
        }
        return token;
    }

    private bool Accept(string text)
    {
        if (!Current.Is(text))
        {
            return false;
        }
        _at++;
        return true;
    }

    private ModeToken Expect(string text)
    {
        if (!Current.Is(text))
        {
            throw Error($"'{text}' is expected here, not {Describe(Current)}");
        }
        return Take();
    }

    private ModeCompileException Error(string message) => new(Current.Line, message);

    private static string Describe(ModeToken token) =>
        token.Kind == ModeTokenKind.End ? token.Text
        : token.Kind == ModeTokenKind.Text ? $"the string \"{token.Text}\""
        : $"'{token.Text}'";

    private string Text()
    {
        if (Current.Kind != ModeTokenKind.Text)
        {
            throw Error($"a string in quotes is expected here, not {Describe(Current)}");
        }
        return Take().Text;
    }

    /// <summary>A name that is not a keyword: a parameter's, a variable's, a bound seat's.</summary>
    private string NewName(string what)
    {
        if (Current.Kind != ModeTokenKind.Name)
        {
            throw Error($"{what}'s name is expected here, not {Describe(Current)}");
        }
        if (Keywords.Contains(Current.Text))
        {
            throw Error($"'{Current.Text}' is a word of the language and cannot name {what}");
        }
        return Take().Text;
    }

    private ModeType Type()
    {
        if (Current.Kind != ModeTokenKind.Name || !Types.TryGetValue(Current.Text, out var type))
        {
            throw Error($"a type (int, real, bool, seat, seats or vec) is expected here, not {Describe(Current)}");
        }
        _at++;
        return type;
    }

    private List<ModeItem> File()
    {
        var items = new List<ModeItem> { Header() };
        Items(items);
        return items;
    }

    private void Items(List<ModeItem> items)
    {
        while (Current.Kind != ModeTokenKind.End)
        {
            if (Current.Kind == ModeTokenKind.Name && _macros.TryGetValue(Current.Text, out var macro))
            {
                items.AddRange(Expand(macro));
            }
            else
            {
                items.Add(Item());
            }
        }
    }

    private ModeHeaderItem Header()
    {
        var line = Current.Line;
        if (!Current.Is("mode"))
        {
            throw Error($"a mode file starts with its header: mode \"Name\" {{ api {ModeWords.ApiVersion}; }}");
        }
        _at++;
        var name = Text();
        Expect("{");
        string? api = null;
        var apiLine = line;
        string badge = "", about = "";
        while (!Accept("}"))
        {
            if (Accept("api"))
            {
                apiLine = Current.Line;
                // the game version the file was written for (0.6.5), or 0.6.0's bare 1: ModeLevels reads it
                if (Current.Kind is not (ModeTokenKind.Version or ModeTokenKind.Whole))
                {
                    throw Error($"the api is the game version the file was written for (api {ModeWords.ApiVersion};), not {Describe(Current)}");
                }
                api = Take().Text;
            }
            else if (Accept("badge"))
            {
                badge = Text();
            }
            else if (Accept("about"))
            {
                about = Text();
            }
            else
            {
                throw Error($"the header holds api, badge and about, not {Describe(Current)}");
            }
            Expect(";");
        }
        return new ModeHeaderItem(line, name, api, apiLine, badge, about);
    }

    private long WholeLiteral(string what)
    {
        if (Current.Kind != ModeTokenKind.Whole)
        {
            throw Error($"{what} is a whole number, not {Describe(Current)}");
        }
        return Take().Whole;
    }

    private ModeItem Item()
    {
        var token = Current;
        if (token.Kind != ModeTokenKind.Name)
        {
            throw Error($"a parameter, a setup word, a variable, a sub, a rule or a board line is expected here, not {Describe(token)}");
        }
        return token.Text switch
        {
            "param" => Param(),
            "preset" => throw Error("presets are gone: a mode file is one choice, and a variant is a mode file of its own"),
            "const" => Const(),
            "global" or "seat" or "team" => Variable(),
            "sub" => Sub(),
            "rule" => Rule(),
            "board" => Board(),
            "macro" => throw Error("macros are the standard library's (api 1): a mode file reuses its code with a sub"),
            _ => Setup(),
        };
    }

    /// <summary><c>board seat lives_left "Lives";</c>, or with its words: <c>board seat state "State" ["Racing", "Out"];</c>.</summary>
    private ModeBoardItem Board()
    {
        var line = Take().Line;
        var scopeToken = Take();
        var scope = scopeToken.Text switch
        {
            "global" => ModeScope.Global,
            "seat" => ModeScope.Seat,
            "team" => ModeScope.Team,
            _ => throw new ModeCompileException(scopeToken.Line, $"board names a global, seat or team variable, not {Describe(scopeToken)}"),
        };
        var nameToken = Take();
        if (nameToken.Kind != ModeTokenKind.Name)
        {
            throw new ModeCompileException(nameToken.Line, $"board names a variable, not {Describe(nameToken)}");
        }
        var label = Text();
        var words = new List<string>();
        if (Accept("["))
        {
            words.Add(Text());
            while (Accept(","))
            {
                words.Add(Text());
            }
            Expect("]");
        }
        Expect(";");
        return new ModeBoardItem(line, scope, nameToken.Text, label, words);
    }

    private ModeParamItem Param()
    {
        var line = Take().Line;
        var name = NewName("a parameter");
        var label = Text();
        var kindToken = Take();
        var item = kindToken.Text switch
        {
            "number" => RangeParam(line, name, label, ModeParamKind.Number),
            "delay" => RangeParam(line, name, label, ModeParamKind.Delay),
            "switch" => SwitchParam(line, name, label),
            "choice" => ChoiceParam(line, name, label),
            _ => throw new ModeCompileException(kindToken.Line,
                $"a parameter is a number, a delay, a switch or a choice, not {Describe(kindToken)}"),
        };
        Expect(";");
        return item;
    }

    /// <summary><c>or "Name"</c> after a parameter's range or choices: its named value that states nothing.</summary>
    private string? OrName() => Accept("or") ? Text() : null;

    /// <summary>A default: the optional parameter's named value in quotes, or a literal.</summary>
    private (ModeLiteral? Value, string? Named) Default(string? or)
    {
        if (!Accept("default"))
        {
            return (null, null);
        }
        return or is not null && Current.Kind == ModeTokenKind.Text ? (null, Text()) : (Literal(), null);
    }

    private ModeParamItem RangeParam(int line, string name, string label, ModeParamKind kind)
    {
        var least = Literal();
        Expect("..");
        var most = Literal();
        var step = Accept("step") ? Literal() : null;
        var or = OrName();
        var (value, named) = Default(or);
        return new ModeParamItem(line, name, label, kind, least, most, step, value, [], named, or);
    }

    private ModeParamItem SwitchParam(int line, string name, string label)
    {
        var or = OrName();
        if (!Current.Is("default"))
        {
            Expect("default");
        }
        var (value, named) = Default(or);
        return new ModeParamItem(line, name, label, ModeParamKind.Switch, null, null, null, value, [], named, or);
    }

    private ModeParamItem ChoiceParam(int line, string name, string label)
    {
        Expect("[");
        var choices = new List<string> { Text() };
        while (Accept(","))
        {
            choices.Add(Text());
        }
        Expect("]");
        var or = OrName();
        var value = Accept("default") ? Text() : null;
        return new ModeParamItem(line, name, label, ModeParamKind.Choice, null, null, null, null, choices, value, or);
    }

    /// <summary>A literal, a minus in front allowed: a parameter's range, a setup word's value.</summary>
    private ModeLiteral Literal()
    {
        var line = Current.Line;
        var negative = Accept("-");
        if (Atom() is not ModeLiteral literal)
        {
            throw new ModeCompileException(line, "a number is expected here");
        }
        return negative ? Negate(literal) ?? throw new ModeCompileException(line, $"'-{literal.Text}' is not a number") : literal;
    }

    private static ModeLiteral? Negate(ModeLiteral literal) => literal.Type switch
    {
        ModeType.Int => literal with { Bits = unchecked(-literal.Bits), Text = "-" + literal.Text },
        ModeType.Real => literal with { Bits = ModeOperators.Cell(-ModeOperators.Real(literal.Bits)), Text = "-" + literal.Text },
        _ => null,
    };

    private ModeConstItem Const()
    {
        var line = Take().Line;
        var type = Type();
        var name = NewName("a constant");
        Expect("=");
        var value = Expression();
        Expect(";");
        return new ModeConstItem(line, type, name, value);
    }

    private ModeVariableItem Variable()
    {
        var token = Take();
        var type = Type();
        var name = NewName("a variable");
        var value = Accept("=") ? Expression() : null;
        Expect(";");
        var scope = token.Text switch
        {
            "seat" => ModeScope.Seat,
            "team" => ModeScope.Team,
            _ => ModeScope.Global,
        };
        return new ModeVariableItem(token.Line, scope, type, name, value);
    }

    /// <summary><c>sub [TYPE] NAME(TYPE NAME, ...) { }</c>.</summary>
    private ModeSubItem Sub()
    {
        var line = Take().Line;
        ModeType? returns = Current.Kind == ModeTokenKind.Name && Types.ContainsKey(Current.Text) ? Type() : null;
        var name = NewName("a sub");
        Expect("(");
        var parameters = new List<ModeSubParam>();
        if (!Accept(")"))
        {
            do
            {
                var type = Type();
                parameters.Add(new ModeSubParam(type, NewName("a sub's parameter")));
            }
            while (Accept(","));
            Expect(")");
        }
        return new ModeSubItem(line, returns, name, parameters, Block());
    }

    /// <summary>A library's <c>macro NAME(KIND NAME, ...) { items }</c>: its body kept as tokens.</summary>
    private ModeMacro Macro()
    {
        var line = Take().Line;
        var name = Take().Text;
        Expect("(");
        var parameters = new List<(string Kind, string Name)>();
        if (!Accept(")"))
        {
            do
            {
                var kind = Take().Text;
                if (kind is not ("time" or "int" or "real" or "bool" or "block"))
                {
                    throw Error($"a macro's parameter is a time, an int, a real, a bool or a block, not '{kind}'");
                }
                parameters.Add((kind, Take().Text));
            }
            while (Accept(","));
            Expect(")");
        }
        if (parameters.Take(parameters.Count - 1).Any(p => p.Kind == "block"))
        {
            throw new ModeCompileException(line, $"the macro {name}'s block is its last parameter");
        }
        var start = _at + 1;
        SkipBraces();
        return new ModeMacro(name, parameters, _tokens.Skip(start).Take(_at - start - 1).ToList());
    }

    /// <summary>Past a <c>{ }</c> and everything in it, braces nested.</summary>
    private void SkipBraces()
    {
        Expect("{");
        for (var depth = 1; depth > 0; _at++)
        {
            if (Current.Kind == ModeTokenKind.End)
            {
                throw Error("a block opened with { is never closed with }");
            }
            depth += Current.Is("{") ? 1 : Current.Is("}") ? -1 : 0;
        }
    }

    /// <summary>A macro's use, <c>NAME(args) { block }</c> or <c>NAME args;</c>: its body's items, with the tokens of
    /// each argument put in for its parameter's name (an expression in parentheses) and the use's line on every
    /// token of the body. Its rules without a label are labelled by the use (<c>every 10s</c>).</summary>
    private List<ModeItem> Expand(ModeMacro macro)
    {
        var use = Take();
        if (_depth >= MostDepth)
        {
            throw new ModeCompileException(use.Line, $"the macro {macro.Name} is used inside macros {MostDepth} deep");
        }
        var values = macro.Params.Where(p => p.Kind != "block").ToList();
        var arguments = new List<(List<ModeToken> Tokens, ModeExpr? Value)>();
        var parenthesised = Accept("(");
        if (parenthesised ? !Current.Is(")") : !Current.Is(";"))
        {
            do
            {
                var start = _at;
                var value = Expression();
                arguments.Add((_tokens.Skip(start).Take(_at - start).ToList(), value));
            }
            while (Accept(","));
        }
        Expect(parenthesised ? ")" : ";");
        if (arguments.Count != values.Count)
        {
            throw new ModeCompileException(use.Line, $"{macro.Name} takes {values.Count} value{(values.Count == 1 ? "" : "s")} ({string.Join(", ", values.Select(v => v.Name))}), not {arguments.Count}");
        }
        if (macro.Params.Count > 0 && macro.Params[^1].Kind == "block")
        {
            if (!parenthesised || !Current.Is("{"))
            {
                throw new ModeCompileException(use.Line, $"{macro.Name} takes a block: {macro.Name}({string.Join(", ", values.Select(v => v.Name))}) {{ ... }}");
            }
            var start = _at;
            SkipBraces();
            arguments.Add((_tokens.Skip(start).Take(_at - start).ToList(), null));
            Accept(";");
        }
        var items = new List<ModeItem>();
        var given = new Dictionary<string, List<ModeToken>>();
        for (var i = 0; i < macro.Params.Count; i++)
        {
            var (kind, name) = macro.Params[i];
            var tokens = arguments[i].Tokens;
            if (kind == "time")
            {
                items.Add(new ModeTimeArgument(use.Line, macro.Name, arguments[i].Value!));
            }
            given[name] = kind == "block" ? tokens
                : [new ModeToken(ModeTokenKind.Symbol, "(", tokens[0].Line), .. tokens, new ModeToken(ModeTokenKind.Symbol, ")", tokens[^1].Line)];
        }
        var body = new List<ModeToken>();
        foreach (var token in macro.Body)
        {
            if (token.Kind == ModeTokenKind.Name && given.TryGetValue(token.Text, out var argument))
            {
                body.AddRange(argument);
            }
            else
            {
                body.Add(token with { Line = use.Line });
            }
        }
        body.Add(new ModeToken(ModeTokenKind.End, $"the end of {macro.Name}", use.Line));
        _expanded.Count += body.Count;
        if (_expanded.Count > ModeLimits.MostExpandedTokens)
        {
            throw new ModeCompileException(use.Line, $"the macros' uses so far come to more than {ModeLimits.MostExpandedTokens} words and symbols: this file uses them too many times");
        }
        var label = string.Join(", ", arguments.Where(a => a.Value is not null).Select(a => string.Join(' ', a.Tokens.Select(t => t.Text))));
        var expansion = new ModeParser(body, _macros, _depth + 1, label.Length > 0 ? $"{macro.Name} {label}" : macro.Name, _expanded);
        expansion.Items(items);
        return items;
    }

    /// <summary>A setup word (its words matched against the api's, the longest first) and its arguments.</summary>
    private ModeSetupItem Setup()
    {
        var line = Current.Line;
        var (word, parts) = SetupWords.FirstOrDefault(w => StartsHere(w.Parts));
        if (word is null)
        {
            throw Error($"'{Current.Text}' is not a word of api {ModeWords.ApiVersion}");
        }
        _at += parts.Length;
        if (ModeWords.Setups.Single(s => s.Name == word).Id == ModeSetup.LapsByCourse)
        {
            return SetupTable(line, word);
        }
        if (ModeWords.Setups.Single(s => s.Name == word).Id == ModeSetup.PointsTable)
        {
            return SetupPoints(line, word);
        }
        switch (ModeWords.Setups.Single(s => s.Name == word).Form)
        {
            case "range":
                return SetupRange(line, word);
            case "text":
                return SetupText(line, word);
            case "list":
                return SetupList(line, word);
        }
        var arguments = new List<ModeSetupArgument>();
        while (!Accept(";"))
        {
            var argumentLine = Current.Line;
            var name = "";
            if (ModeWords.Setups.Single(s => s.Name == word).Args.Any(a => a.Name.Length > 0 && Current.Is(a.Name)))
            {
                name = Take().Text;
            }
            arguments.Add(new ModeSetupArgument(argumentLine, name, SetupValue()));
        }
        return new ModeSetupItem(line, word, arguments);
    }

    /// <summary><c>points_table game;</c> or <c>points_table [100, 80, ...];</c>: no arguments for the game's.</summary>
    private ModeSetupItem SetupPoints(int line, string word)
    {
        var arguments = new List<ModeSetupArgument>();
        if (Current.Is("game"))
        {
            _at++;
        }
        else
        {
            Expect("[");
            do
            {
                arguments.Add(new ModeSetupArgument(Current.Line, "", Expression()));
            }
            while (Accept(","));
            Expect("]");
            if (arguments.Count == 0)
            {
                throw Error("points_table lists a place's points, or says game");
            }
        }
        Expect(";");
        return new ModeSetupItem(line, word, arguments);
    }

    /// <summary>A range, <c>racers 2..8</c>; one value alone is both ends.</summary>
    private ModeSetupItem SetupRange(int line, string word)
    {
        var least = SetupValue();
        var most = Accept("..") ? SetupValue() : least;
        Expect(";");
        return new ModeSetupItem(line, word, [new ModeSetupArgument(line, "least", least), new ModeSetupArgument(line, "most", most)]);
    }

    /// <summary>A name in quotes, <c>stats "GX+"</c>.</summary>
    private ModeSetupItem SetupText(int line, string word)
    {
        if (word == "stats" && Current.Kind == ModeTokenKind.Name)
        {
            var parameter = new ModeSetupArgument(line, "", new ModeName(line, Take().Text));
            Expect(";");
            return new ModeSetupItem(line, word, [parameter]);
        }
        if (Current.Kind != ModeTokenKind.Text)
        {
            throw Error($"{word} takes a name in quotes, not {Describe(Current)}");
        }
        var row = new ModeSetupRow(line, Take().Text, null);
        Expect(";");
        return new ModeSetupItem(line, word, [], [row]);
    }

    /// <summary>Names in quotes in brackets, <c>machines ["Blue Falcon", "Golden Fox"]</c>.</summary>
    private ModeSetupItem SetupList(int line, string word)
    {
        Expect("[");
        var rows = new List<ModeSetupRow>();
        // (the machine by seat, team or place lists take own and random too, as bare names the compiler reads)
        var entries = word.StartsWith("machine by ", StringComparison.Ordinal);
        do
        {
            if (entries && Current.Kind == ModeTokenKind.Name)
            {
                var name = Take();
                rows.Add(new ModeSetupRow(name.Line, name.Text, new ModeName(name.Line, name.Text)));
                continue;
            }
            if (Current.Kind != ModeTokenKind.Text)
            {
                throw Error(entries ? $"{word} takes machines' names in quotes, own or random, not {Describe(Current)}"
                    : $"{word} takes names in quotes, not {Describe(Current)}");
            }
            rows.Add(new ModeSetupRow(Current.Line, Take().Text, null));
        }
        while (Accept(","));
        Expect("]");
        Expect(";");
        return new ModeSetupItem(line, word, [], rows);
    }

    /// <summary>A setup word's table: <c>{ "Venue: Track": n; ...; else: n; }</c>, its <c>else</c> the word's
    /// argument.</summary>
    private ModeSetupItem SetupTable(int line, string word)
    {
        Expect("{");
        var arguments = new List<ModeSetupArgument>();
        var rows = new List<ModeSetupRow>();
        while (!Accept("}"))
        {
            var rowLine = Current.Line;
            if (Accept("else"))
            {
                Expect(":");
                arguments.Add(new ModeSetupArgument(rowLine, "else", SetupValue()));
            }
            else
            {
                if (Current.Kind != ModeTokenKind.Text)
                {
                    throw Error($"a course's name in quotes or else is expected here, not {Describe(Current)}");
                }
                var key = Take().Text;
                Expect(":");
                rows.Add(new ModeSetupRow(rowLine, key, SetupValue()));
            }
            Expect(";");
        }
        Accept(";");
        return new ModeSetupItem(line, word, arguments, rows);
    }

    private bool StartsHere(string[] parts)
    {
        for (var i = 0; i < parts.Length; i++)
        {
            if (!PeekToken(i).Is(parts[i]))
            {
                return false;
            }
        }
        return true;
    }

    private ModeExpr SetupValue()
    {
        if (Current.Is("unlimited"))
        {
            return new ModeLiteral(Take().Line, ModeType.Int, 0, "unlimited");
        }
        if (Current.Kind == ModeTokenKind.Name && !Keywords.Contains(Current.Text))
        {
            var token = Take();
            return new ModeName(token.Line, token.Text);
        }
        return Literal();
    }

    private ModeRuleItem Rule()
    {
        var line = Take().Line;
        var label = Current.Kind == ModeTokenKind.Text ? Take().Text : _label;
        Expect("{");
        var (eventName, bound, second) = Event();
        var whens = new List<ModeExpr>();
        var whiles = new List<ModeExpr>();
        while (Current.Is("when") || Current.Is("while"))
        {
            (Take().Text == "when" ? whens : whiles).Add(Expression());
            Expect(";");
        }
        Expect("do");
        var body = Block();
        Expect("}");
        return new ModeRuleItem(line, label, eventName, bound, whens, whiles, body, second);
    }

    /// <summary><c>event NAME [(names)];</c>: the event's words as one name, and the names it binds (one or two).</summary>
    private (string Event, string? Bound, string? Second) Event()
    {
        Expect("event");
        var words = new List<string>();
        while (Current.Kind == ModeTokenKind.Name)
        {
            words.Add(Take().Text);
        }
        if (words.Count == 0)
        {
            throw Error($"an event is expected here, not {Describe(Current)}");
        }
        string? bound = null, second = null;
        if (Accept("("))
        {
            bound = EventName("the event's seat");
            if (Accept(","))
            {
                second = EventName("the event's second name");
                if (Current.Is(","))
                {
                    throw Error("an event of api 1 binds at most two names");
                }
            }
            Expect(")");
        }
        Expect(";");
        return (string.Join(' ', words), bound, second);
    }

    /// <summary>A name an event binds. <c>by</c> may be one, as the vocabulary's <c>event ko(v, by)</c> spells it: the
    /// word is a keyword only after a set's condition, where a bound <c>by</c> can still be a sort key.</summary>
    private string EventName(string what) => Current.Is("by") && Current.Kind == ModeTokenKind.Name ? Take().Text : NewName(what);

    private List<ModeStatement> Block()
    {
        Expect("{");
        In();
        var statements = new List<ModeStatement>();
        while (!Accept("}"))
        {
            if (Current.Kind == ModeTokenKind.End)
            {
                throw Error("a block opened with { is never closed with }");
            }
            statements.Add(Statement());
        }
        Out();
        return statements;
    }

    private ModeStatement Statement()
    {
        var token = Current;
        if (token.Kind == ModeTokenKind.Name && Types.ContainsKey(token.Text) && PeekToken(1).Kind == ModeTokenKind.Name)
        {
            return LocalStatement();
        }
        return token.Text switch
        {
            "if" when token.Kind == ModeTokenKind.Name => If(),
            "for" when token.Kind == ModeTokenKind.Name => ForEach(),
            "repeat" when token.Kind == ModeTokenKind.Name => Repeat(),
            "wait" when token.Kind == ModeTokenKind.Name => Wait(),
            "call" when token.Kind == ModeTokenKind.Name => CallStatement(),
            "return" when token.Kind == ModeTokenKind.Name => Return(),
            "team" when token.Kind == ModeTokenKind.Name => TeamAction(),
            _ when IsActionWord(token) => ActionStatement(),
            "ghost" when !PeekToken(1).Is(".") && !Assignments.Any(a => PeekToken(1).Is(a)) =>
                throw Error("'ghost' is called no_contact now: write no_contact s; or no_contact s off;"),
            _ => Assignment(),
        };
    }

    private bool IsActionWord(ModeToken token) =>
        token.Kind == ModeTokenKind.Name && !PeekToken(1).Is(".") && !Assignments.Any(a => PeekToken(1).Is(a))
        && ModeWords.Actions.Any(a => a.Name == token.Text || (a.Name.StartsWith(token.Text + " ", StringComparison.Ordinal)
            && !a.Name.EndsWith(" off", StringComparison.Ordinal)));

    private ModeWait Wait()
    {
        var line = Take().Line;
        var steps = Expression();
        var kind = Current.Is("abort") || Current.Is("restart") ? Take().Text : "";
        ModeExpr? condition = null;
        if (kind.Length > 0)
        {
            Expect("when");
            condition = Expression();
        }
        Expect(";");
        return new ModeWait(line, steps, kind, condition);
    }

    private ModeCallStatement CallStatement()
    {
        var line = Take().Line;
        if (Current.Kind != ModeTokenKind.Name || !PeekToken(1).Is("("))
        {
            throw Error("call names a sub and its arguments: call name(a, b);");
        }
        var name = Take();
        Expect("(");
        var call = Call(name);
        Expect(";");
        return new ModeCallStatement(line, call);
    }

    private ModeReturn Return()
    {
        var line = Take().Line;
        var value = Current.Is(";") ? null : Expression();
        Expect(";");
        return new ModeReturn(line, value);
    }

    private ModeLocal LocalStatement()
    {
        var line = Current.Line;
        var type = Type();
        var name = NewName("a local");
        var value = Accept("=") ? Expression() : null;
        Expect(";");
        return new ModeLocal(line, type, name, value);
    }

    private ModeAssign Assignment()
    {
        var line = Current.Line;
        var target = Postfix();
        var op = Assignments.FirstOrDefault(Current.Is)
            ?? throw (target is ModeName word
                ? new ModeCompileException(line, $"'{word.Name}' is not a word of api {ModeWords.ApiVersion}")
                : Error($"a statement is expected here: {Describe(Current)} does not start one"));
        _at++;
        var value = Expression();
        Expect(";");
        return new ModeAssign(line, target, op, value);
    }

    /// <summary>An action: its words (<c>no contact</c>), its arguments with commas or without (<c>no contact a b</c>,
    /// <c>cpu_mode s, 4</c>), and a last <c>off</c> that names the word's <c>off</c> form (<c>respawns s off</c>,
    /// <c>no_contact s off</c>).</summary>
    private ModeActionStatement ActionStatement()
    {
        var token = Take();
        var name = token.Text;
        while (!ModeWords.Actions.Any(a => a.Name == name) && Current.Kind == ModeTokenKind.Name
               && ModeWords.Actions.Any(a => a.Name.StartsWith(name + " " + Current.Text, StringComparison.Ordinal)))
        {
            name += " " + Take().Text;
        }
        if (!ModeWords.Actions.Any(a => a.Name == name))
        {
            throw Error($"'{name}' is not an action of api {ModeWords.ApiVersion}");
        }
        // an action's longer form whose words start with it (resume after t), but an off form (below)
        while (Current.Kind == ModeTokenKind.Name && !Current.Is("off")
               && ModeWords.Actions.Any(a => a.Name == name + " " + Current.Text))
        {
            name += " " + Take().Text;
        }
        // a word between the first two arguments in place of the comma (map_hide s from seats)
        var join = ModeWords.ActionJoins.GetValueOrDefault(ModeWords.Actions.First(a => a.Name == name).Id);
        var arguments = new List<ModeExpr>();
        while (!Current.Is(";"))
        {
            if (Current.Is("off") && ModeWords.Actions.Any(a => a.Name == name + " off"))
            {
                Take();
                name += " off";
                break;
            }
            if (arguments.Count == 1 && join is not null)
            {
                if (!Accept(join))
                {
                    throw Error($"{name} writes '{join}' before its second argument: {name} s {join} seats;");
                }
            }
            else if (arguments.Count > 0)
            {
                Accept(",");
            }
            arguments.Add(name is "tag" or "map_char" or "say" or "show_score" or "show_time" or "show_text" && Current.Kind == ModeTokenKind.Text
                ? new ModeTagText(Current.Line, Take().Text)
                : Expression());
            if (name == "tag" && arguments is [_, ModeTagText text])
            {
                arguments[1] = text with { Look = TagLook() };
            }
        }
        Expect(";");
        return new ModeActionStatement(token.Line, name, arguments);
    }

    /// <summary><c>tag</c>'s settings after its text, each once, in either order, left out for the default:
    /// <c>tag s, "TEXT", size 0.5 1.2, range 300 m;</c>. A clause is a comma, its name and its numbers.</summary>
    private ModeTagLook TagLook()
    {
        var look = ModeTagLook.None;
        while (Current.Is(",") && PeekToken(1) is { Kind: ModeTokenKind.Name, Text: "size" or "range" } setting)
        {
            _at += 2;
            if (setting.Text == "size")
            {
                if (look.SizeMin is not null)
                {
                    throw Error("tag takes one size: tag s, \"TEXT\", size 0.5 1.2;");
                }
                var min = Number("tag's size is its least and its largest, a player's name tag at its largest being 1: size 0.5 1.2");
                var max = Number("tag's size is its least and its largest, a player's name tag at its largest being 1: size 0.5 1.2");
                look = look with { SizeMin = min, SizeMax = max };
            }
            else
            {
                if (look.Range is not null)
                {
                    throw Error("tag takes one range: tag s, \"TEXT\", range 300 m;");
                }
                look = look with { Range = Number("tag's range is the metres it is seen from: range 300 m") };
            }
        }
        return look;
    }

    /// <summary>A number written in a setting: a whole, a real or metres (<c>300 m</c>).</summary>
    private float Number(string expected)
    {
        var token = Current;
        if (token.Kind is not (ModeTokenKind.Whole or ModeTokenKind.Fraction)
            || token.Kind == ModeTokenKind.Fraction && token.Text.Contains(' ', StringComparison.Ordinal) && !token.Text.EndsWith(" m", StringComparison.Ordinal)
            || token.Kind == ModeTokenKind.Fraction && token.Text.Contains('%', StringComparison.Ordinal))
        {
            throw Error($"{expected}; not {Describe(token)}");
        }
        _at++;
        return token.Kind == ModeTokenKind.Whole ? token.Whole : token.Real;
    }

    /// <summary><c>team T no contact;</c>: the action <c>team no contact</c> on team T.</summary>
    private ModeActionStatement TeamAction()
    {
        var line = Take().Line;
        var team = Expression();
        foreach (var word in new[] { "no", "contact" })
        {
            if (!Current.Is(word))
            {
                throw Error($"team T no contact; is the team action: '{word}' is expected here, not {Describe(Current)}");
            }
            Take();
        }
        Expect(";");
        return new ModeActionStatement(line, "team no contact", [team]);
    }

    private ModeIf If()
    {
        var line = Take().Line;
        Expect("(");
        var condition = Expression();
        Expect(")");
        var then = Block();
        List<ModeStatement>? otherwise = null;
        if (Accept("else"))
        {
            otherwise = Current.Is("if") ? [ElseIf()] : Block();
        }
        return new ModeIf(line, condition, then, otherwise);
    }

    private ModeIf ElseIf()
    {
        In();
        var branch = If();
        Out();
        return branch;
    }

    private ModeForEach ForEach()
    {
        var line = Take().Line;
        Expect("each");
        string bound;
        ModeExpr? set = null;
        if (Accept("seat"))
        {
            bound = "seat";
        }
        else
        {
            bound = NewName("the loop's seat");
            Expect("in");
            set = AllSeats(Expression());
        }
        var where = Accept("where") ? Expression() : null;
        var keys = new List<ModeSortKey>();
        if (Accept("by"))
        {
            do
            {
                keys.Add(new ModeSortKey(Expression(), Accept("desc")));
            }
            while (Accept(","));
        }
        return new ModeForEach(line, bound, where, keys, Block(), set);
    }

    /// <summary>A loop's or helper's set: null for <c>seats</c>, the race's every seat (a walk with no set to test).</summary>
    private static ModeExpr? AllSeats(ModeExpr set) => set is ModeName { Name: "seats" } ? null : set;

    private ModeRepeat Repeat()
    {
        var line = Take().Line;
        var count = Expression();
        return new ModeRepeat(line, count, Block());
    }

    // Expressions, the loosest first (the language's section 8).

    public ModeExpr Expression()
    {
        In();
        var expr = Or();
        Out();
        // the blocks and brackets around it and the tree it is, together
        if (_nesting + expr.Depth > ModeLimits.MostNesting)
        {
            throw ModeLimits.TooDeep(expr.Line);
        }
        return expr;
    }

    private ModeExpr Or()
    {
        var left = And();
        while (Current.Is("or"))
        {
            var line = Take().Line;
            left = new ModeBinary(line, "or", left, And());
        }
        return left;
    }

    private ModeExpr And()
    {
        var left = Not();
        while (Current.Is("and"))
        {
            var line = Take().Line;
            left = new ModeBinary(line, "and", left, Not());
        }
        return left;
    }

    private ModeExpr Not()
    {
        if (Current.Is("not"))
        {
            var line = Take().Line;
            In();
            var operand = Not();
            Out();
            return new ModeUnary(line, "not", operand);
        }
        return Comparison();
    }

    private ModeExpr Comparison()
    {
        var left = Sum();
        var op = Current.Is("in") ? "in" : Comparisons.FirstOrDefault(Current.Is);
        if (op is null || (Current.Kind != ModeTokenKind.Symbol && op != "in"))
        {
            return left;
        }
        var line = Take().Line;
        return new ModeBinary(line, op, left, Sum());
    }

    private ModeExpr Sum()
    {
        var left = Product();
        while (Current.Kind == ModeTokenKind.Symbol && (Current.Text == "+" || Current.Text == "-"))
        {
            var token = Take();
            left = new ModeBinary(token.Line, token.Text, left, Product());
        }
        return left;
    }

    private ModeExpr Product()
    {
        var left = Unary();
        while (Current.Kind == ModeTokenKind.Symbol && (Current.Text == "*" || Current.Text == "/" || Current.Text == "%" || Current.Text == "&"))
        {
            var token = Take();
            left = new ModeBinary(token.Line, token.Text, left, Unary());
        }
        return left;
    }

    private ModeExpr Unary()
    {
        if (Current.Kind == ModeTokenKind.Symbol && Current.Text == "-")
        {
            var line = Take().Line;
            In();
            var operand = Unary();
            Out();
            // A negative literal is a literal: -1 is one Push.
            return operand is ModeLiteral literal && Negate(literal) is { } negative ? negative : new ModeUnary(line, "-", operand);
        }
        return Postfix();
    }

    private ModeExpr Postfix()
    {
        var expr = Atom();
        while (Current.Is("."))
        {
            _at++;
            if (Current.Kind != ModeTokenKind.Name)
            {
                throw Error($"a field's name is expected after '.', not {Describe(Current)}");
            }
            var field = Take();
            expr = new ModeField(field.Line, expr, field.Text);
        }
        return expr;
    }

    private ModeExpr Atom()
    {
        var token = Current;
        switch (token.Kind)
        {
            case ModeTokenKind.Whole:
            case ModeTokenKind.Time:
                _at++;
                return new ModeLiteral(token.Line, ModeType.Int, unchecked((int)token.Whole), token.Text, token.Kind == ModeTokenKind.Time);
            case ModeTokenKind.Fraction:
                _at++;
                return new ModeLiteral(token.Line, ModeType.Real, ModeOperators.Cell(token.Real), token.Text);
            case ModeTokenKind.Name:
                return NameAtom();
            case ModeTokenKind.Text:
                throw Error("a mode cannot work with text: a string is only a label, a name or a choice");
            default:
                if (Accept("("))
                {
                    var line = token.Line;
                    var inner = Expression();
                    if (Accept("where"))
                    {
                        // (seats where c): a set as a value, the seats of a helper's parentheses
                        var condition = Expression();
                        Expect(")");
                        return new ModeSetCall(line, SetValue, null, "seat", condition, AllSeats(inner), [], null);
                    }
                    Expect(")");
                    return inner;
                }
                throw Error($"a value is expected here, not {Describe(token)}");
        }
    }

    private static readonly Dictionary<string, (ModeType Type, int Bits)> Words = new()
    {
        ["true"] = (ModeType.Bool, 1),
        ["false"] = (ModeType.Bool, 0),
        ["on"] = (ModeType.Bool, 1),
        ["off"] = (ModeType.Bool, 0),
        ["none"] = (ModeType.Seat, -1),
    };

    private ModeExpr NameAtom()
    {
        var token = Take();
        if (Words.TryGetValue(token.Text, out var word))
        {
            return new ModeLiteral(token.Line, word.Type, word.Bits, token.Text);
        }
        if (!Current.Is("("))
        {
            return new ModeName(token.Line, token.Text);
        }
        _at++;
        if (SetHelpers.Contains(token.Text) && !Current.Is(")"))
        {
            var first = Expression();
            if (Current.Is("for") || Current.Is("where") || OverSets.Contains(token.Text))
            {
                return SetCall(token, first);
            }
            var arguments = new List<ModeExpr> { first };
            while (Accept(","))
            {
                arguments.Add(Expression());
            }
            Expect(")");
            return new ModeCall(token.Line, token.Text, arguments);
        }
        return Call(token);
    }

    private ModeCall Call(ModeToken name)
    {
        var arguments = new List<ModeExpr>();
        if (!Accept(")"))
        {
            do
            {
                arguments.Add(Expression());
            }
            while (Accept(","));
            Expect(")");
        }
        return new ModeCall(name.Line, name.Text, arguments);
    }

    /// <summary>The rest of a set helper after its first expression: <c>count(S where c)</c>,
    /// <c>first(S where c by key [desc], ...)</c> and <c>last</c>, <c>nth(S where c by key, i)</c> (with keys, the
    /// last of the list is i), or <c>min(e for each NAME in S where c)</c>.</summary>
    private ModeSetCall SetCall(ModeToken helper, ModeExpr first)
    {
        var bound = "seat";
        ModeExpr? value = first;
        ModeExpr? set = null;
        if (OverSets.Contains(helper.Text))
        {
            set = AllSeats(first);
            value = null;
        }
        else if (Accept("for"))
        {
            Expect("each");
            bound = Accept("seat") ? "seat" : NewName("the helper's seat");
            if (Accept("in"))
            {
                set = AllSeats(Expression());
            }
        }
        var where = Accept("where") ? Expression() : null;
        var keys = new List<ModeSortKey>();
        if (helper.Text is "first" or "last" or "nth" && Accept("by"))
        {
            do
            {
                keys.Add(new ModeSortKey(Expression(), Accept("desc")));
            }
            while (Accept(","));
        }
        ModeExpr? index = null;
        if (helper.Text == "nth")
        {
            if (keys.Count > 0)
            {
                var last = keys[^1];
                keys.RemoveAt(keys.Count - 1);
                index = last.Descending || keys.Count == 0
                    ? throw new ModeCompileException(helper.Line, "nth takes its keys, then the place: nth(S where c by key, i)")
                    : last.Key;
            }
            else
            {
                Expect(",");
                index = Expression();
            }
        }
        Expect(")");
        return new ModeSetCall(helper.Line, helper.Text, value, bound, where, set, keys, index);
    }
}
