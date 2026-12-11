// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Globalization;
using Tomlyn;
using Tomlyn.Model;

namespace Online.Protocol;

/// <summary>A mode of Quick Play's rotation, compiled (<see cref="ModeCompiler"/>): its file's name, its package and
/// the package's content hash. Values: the parameters as a custom lobby's host set them, in <c>PARM</c>'s order, checked
/// (<see cref="ModePackage.ValuesRefusal"/>); null: their defaults, as Quick Play races every mode.</summary>
public sealed record RotationMode(string File, ModePackage Package, string Hash, IReadOnlyList<int>? Values = null)
{
    /// <summary>What the mode states of the race, on its parameters' values.</summary>
    public ModeTerms Terms { get; } = ModeTerms.Of(Package, Values);

    /// <summary>The race's laps on a course as the mode states them (<c>laps</c>, or its <c>laps by course</c>); null:
    /// it states none, so the lobby's laps. 0: unlimited.</summary>
    public int? Laps(int course) => Terms.Laps(course);

    /// <summary>The mode says <c>cpus on</c> or <c>cpus always</c>: its race may hold CPUs (left out, none).</summary>
    public bool CpusAllowed => Terms.CpusAllowed;

    /// <summary>The mode says <c>cpus on</c>: players vote CPUs into its race (off, none; always, no vote is needed).</summary>
    public bool CpuVote => Terms.CpuFill == CpuFillMode.Vote;

    /// <summary>The mode as a lobby's rules and the lobby browser name it (<see cref="LobbyRules.Mode"/>,
    /// <see cref="LobbyList.Modes"/>): its hash and share code, its header, what it owns of the race, and its settings on
    /// their values (null: none).</summary>
    public LobbyMode Named() => new(Hash, ModePackage.ShareCode(Hash), Package.Name, Package.Api, Package.Badge, Package.About,
        Terms.Rules(), Terms.Pack, Package.Params.Count > 0 ? Package.Params : null,
        Package.Params.Count > 0 ? Values ?? [.. Package.Params.Select(p => p.Default)] : null,
        Terms.Machines is { Count: > 0 } machines ? machines : null, Terms.CustomsOff,
        Terms.Courses is { Count: > 0 } courses ? courses : null, Terms.PackParam);

    /// <summary>The mode as <see cref="Named"/> names it, its terms' CPUs as a race has them on a lobby whose own rule is
    /// <paramref name="lobbyCpuFill"/> (<see cref="ModeTerms.CpuFillOn"/>): Quick Play's rules as a server says them.</summary>
    public LobbyMode NamedOn(CpuFillMode lobbyCpuFill)
    {
        var named = Named();
        return named.Terms is { } terms
            ? named with { Terms = new Dictionary<string, int>(terms, StringComparer.Ordinal) { [HostRules.CpuFill.Name] = (int)Terms.CpuFillOn(lobbyCpuFill) } }
            : named;
    }

    /// <summary>The match start's <c>setup.mode</c>: the package on its parameters' values.</summary>
    public ModeStart Start() => Package.Start(Values);

    /// <summary>The vote card of this mode on a course (<see cref="CourseVote.RandomCourse"/>: laps not known): its
    /// line of what it is on every card; a spicy mode's carries its badge and the rules it changes too.</summary>
    /// <param name="course">The card's course.</param>
    /// <param name="spicy">A spicy option's: its badge and its rules.</param>
    /// <param name="lobbyLaps">The lobby's laps, for a mode that states none.</param>
    public VoteCard Card(int course, bool spicy, int lobbyLaps = 3) => new(Package.Name,
        course == CourseVote.RandomCourse ? null : Laps(course) ?? lobbyLaps,
        spicy && Package.Badge.Length > 0 ? Package.Badge : null,
        Package.About.Length > 0 ? Package.About : null,
        spicy && ModeRuleLines.Of(Package) is { Count: > 0 } rules ? rules : null);

    /// <summary>The vote card with the race's rules for the vote panel (<see cref="VoteCard.Terms"/>,
    /// <see cref="VoteCard.Pack"/>, <see cref="VoteCard.Moved"/>): this mode's terms on the card's course with the race's
    /// seats, and the keys whose value is not <paramref name="quickPlay"/>'s on the same course with its seats (null:
    /// nothing to compare with, Moved null).</summary>
    /// <param name="course">The card's course.</param>
    /// <param name="spicy">A spicy option's.</param>
    /// <param name="lobbyLaps">The lobby's laps, for a mode that states none.</param>
    /// <param name="seats">The race's seats under this mode (the lobby's, within the mode's racers).</param>
    /// <param name="quickPlay">Quick Play's normal mode, on its defaults.</param>
    /// <param name="quickPlaySeats">Quick Play's seats under it.</param>
    /// <param name="lobbyCpuFill">The lobby's own CPU rule (<see cref="ModeTerms.CpuFillOn"/>).</param>
    /// <param name="quickPlayCpuFill">Quick Play's own CPU rule, the server's.</param>
    public VoteCard Card(int course, bool spicy, int lobbyLaps, int seats, RotationMode? quickPlay, int quickPlaySeats,
        CpuFillMode lobbyCpuFill = CpuFillMode.Vote, CpuFillMode quickPlayCpuFill = CpuFillMode.Vote)
    {
        var card = Card(course, spicy, lobbyLaps);
        var terms = TermsOn(course, lobbyLaps, seats, lobbyCpuFill);
        var pack = Terms.Pack ?? "";
        if (quickPlay is null)
        {
            return card with { Terms = terms, Pack = pack };
        }
        var own = quickPlay.TermsOn(course, lobbyLaps, quickPlaySeats, quickPlayCpuFill);
        var moved = terms.Where(t => !own.TryGetValue(t.Key, out var v) || v != t.Value).Select(t => t.Key)
            .Concat(own.Keys.Where(k => !terms.ContainsKey(k)))
            .ToList();
        if (pack != (quickPlay.Terms.Pack ?? ""))
        {
            moved.Add(VoteCard.PackKey);
        }
        return card with { Terms = terms, Pack = pack, Moved = moved };
    }

    /// <summary>The race's rules by key on a course (<see cref="VoteCard.Terms"/>): the mode's, its laps on the course
    /// (on Random: its one number, or by course), the race's seats and its CPUs on the lobby's rule.</summary>
    private Dictionary<string, int> TermsOn(int course, int lobbyLaps, int seats, CpuFillMode lobbyCpuFill)
    {
        var terms = new Dictionary<string, int>(Terms.Rules(), StringComparer.Ordinal)
        {
            [HostRules.CpuFill.Name] = (int)Terms.CpuFillOn(lobbyCpuFill),
        };
        if (course != CourseVote.RandomCourse)
        {
            terms[HostRules.Laps.Name] = Laps(course) ?? lobbyLaps;
        }
        terms[HostRules.Racers.Name] = seats;
        return terms;
    }
}

/// <summary>A spicy option of the rotation: its mode (whose file says the courses it is raced on) and its weight in the
/// draw among the spicy options. Always (<c>always = true</c>): on every vote's cards instead, one card of
/// <see cref="QuickPlayRotation.SpicyCards"/>, and in no draw (its weight 0).</summary>
public sealed record RotationSpicy(RotationMode Mode, int Weight, bool Always = false);

/// <summary>One option of Quick Play's vote: a course (<see cref="CourseVote.RandomCourse"/> for "Random course") with
/// the mode it is raced in; Spicy: one of the rotation's spicy options.</summary>
public sealed record QuickPlayOption(int Course, RotationMode Mode, bool Spicy)
{
    public VoteCard Card => Mode.Card(Course, Spicy);
}

/// <summary>
/// Quick Play's rotation (piconet-docs research/game-modes/ design 6): the coordinator's list of mode files, its
/// <c>quickplay.toml</c>, and those files compiled. A vote card is a (course, mode) pair: the vote shows
/// <see cref="Cards"/> course cards, <see cref="SpicyCards"/> of them spicy (an option that is always on the cards,
/// each, and the rest drawn: each another spicy option while there are more), and "Random course", which lands
/// on a spicy option with the chance <see cref="RandomSpicyChance"/>. Which courses a mode races on is its own file's
/// <c>courses</c> word (left out, or <c>all</c>: the pool); the rotation says only which modes, their weights and the
/// card counts. Quick Play never has leaderboards: a file that
/// asks for them is refused. The service reads it at its start, and the launcher's stand-in service the same files,
/// so a test races what the service races.
/// </summary>
public sealed class QuickPlayRotation
{
    /// <summary>The rotation's file, in its folder beside the mode files it names.</summary>
    public const string FileName = "quickplay.toml";

    /// <summary>The steps of a chance's draw.</summary>
    private const int ChanceSteps = 1_000_000;

    private static readonly string[] TopKeys = ["cards", "spicy_cards", "random_spicy_chance", "leaderboards", "show_laps", "lobby_modes", "normal", "spicy"];

    private QuickPlayRotation(int cards, int spicyCards, double randomSpicyChance, bool showLaps, RotationMode normal,
        IReadOnlyList<RotationSpicy> spicy, IReadOnlyList<RotationMode> lobbyModes)
    {
        LobbyModes = lobbyModes;
        Cards = cards;
        SpicyCards = spicyCards;
        RandomSpicyChance = randomSpicyChance;
        ShowLaps = showLaps;
        Normal = normal;
        Spicy = spicy;
    }

    /// <summary>The course cards a vote shows, besides "Random course".</summary>
    public int Cards { get; }

    /// <summary>The spicy cards among them (when the pool holds a spicy option's course): one of each option that is
    /// <see cref="RotationSpicy.Always"/>, the rest drawn from the others.</summary>
    public int SpicyCards { get; }

    /// <summary>The chance that "Random course" lands on a spicy option, 0 to 1.</summary>
    public double RandomSpicyChance { get; }

    /// <summary>Whether the cards show the lap count.</summary>
    public bool ShowLaps { get; }

    /// <summary>The normal option: the mode every other card races.</summary>
    public RotationMode Normal { get; }

    /// <summary>The spicy options, in the file's order.</summary>
    public IReadOnlyList<RotationSpicy> Spicy { get; }

    /// <summary>A custom lobby's official modes (<c>lobby_modes</c>), in the order its host is offered them: Quick Play's
    /// normal rules first, then those rules with each stat pack, then the others. Not the rotation's: no vote card races
    /// them unless the rotation names them too. Empty: the file lists none.</summary>
    public IReadOnlyList<RotationMode> LobbyModes { get; }

    /// <summary>Every mode of the rotation, the normal one first.</summary>
    public IEnumerable<RotationMode> Modes => Spicy.Select(s => s.Mode).Prepend(Normal);

    /// <summary>The newest api the rotation's modes need: a launcher that runs it can race every card
    /// (<see cref="Hello.Modes"/>).</summary>
    public int Api => Modes.Max(m => m.Package.Api);

    /// <summary>Whether any mode of the rotation may hold CPUs.</summary>
    public bool CpusAllowed => Modes.Any(m => m.CpusAllowed);

    /// <summary>Whether any mode of the rotation lets players vote CPUs in (otherwise there is no CPU vote).</summary>
    public bool CpuVote => Modes.Any(m => m.CpuVote);

    /// <summary>The rotation in a folder: its <see cref="FileName"/> and the mode files it names, compiled. Anything
    /// wrong (a file missing, a key unknown, a value out of range, a mode that does not compile) throws
    /// <see cref="InvalidDataException"/> with the file and what is wrong, a compile error with its line.</summary>
    public static QuickPlayRotation Read(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var path = Path.Combine(folder, FileName);
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"{path}: no such file");
        }
        TomlTable table;
        try
        {
            table = TomlSerializer.Deserialize<TomlTable>(File.ReadAllText(path))!;
        }
        catch (Exception error) when (error is not InvalidDataException)
        {
            throw new InvalidDataException($"{FileName}: not TOML: {error.Message}", error);
        }
        if (table.Keys.FirstOrDefault(k => !TopKeys.Contains(k)) is { } unknown)
        {
            throw new InvalidDataException($"{FileName}: '{unknown}' is not a key of the rotation: {string.Join(", ", TopKeys)}");
        }
        var cards = Whole(table, "cards", 5, 1, CoursePool.Default.Count);
        var spicyCards = Whole(table, "spicy_cards", 1, 0, cards);
        var chance = table.TryGetValue("random_spicy_chance", out var c) ? Number(c, "random_spicy_chance") : 0;
        if (chance is < 0 or > 1)
        {
            throw new InvalidDataException($"{FileName}: random_spicy_chance is a chance from 0 to 1, not {chance.ToString(CultureInfo.InvariantCulture)}");
        }
        if (table.TryGetValue("leaderboards", out var boards) && boards is not false)
        {
            throw new InvalidDataException($"{FileName}: Quick Play never has leaderboards: leaderboards = false, or leave it out");
        }
        var showLaps = !table.TryGetValue("show_laps", out var laps) || (laps as bool? ?? throw new InvalidDataException($"{FileName}: show_laps is true or false"));
        var modes = new Dictionary<string, RotationMode>(StringComparer.Ordinal);
        if (!table.TryGetValue("normal", out var n) || n is not TomlTable normal)
        {
            throw new InvalidDataException($"{FileName}: no [normal] option: the mode every other card races");
        }
        var (normalMode, _) = Option(folder, normal, "[normal]", modes, spicy: false, weighted: false);
        var spicy = SpicyOptions(folder, table, modes, spicyCards);
        var lobbyModes = new List<RotationMode>();
        if (table.TryGetValue("lobby_modes", out var l))
        {
            if (l is not TomlArray files || files.Any(f => f is not string))
            {
                throw new InvalidDataException($"{FileName}: lobby_modes is a list of mode files, lobby_modes = [\"competitive.fzmode\"]");
            }
            foreach (var file in files.Cast<string>())
            {
                if (lobbyModes.Any(m => m.File == file))
                {
                    throw new InvalidDataException($"{FileName}: lobby_modes names {file} twice");
                }
                var mode = modes.TryGetValue(file, out var known) ? known : Compiled(folder, file, rotation: false);
                modes[file] = mode;
                lobbyModes.Add(mode);
            }
        }
        return new QuickPlayRotation(cards, spicyCards, chance, showLaps, normalMode, spicy, lobbyModes);
    }

    /// <summary>The <c>[[spicy]]</c> options, in the file's order, checked against <c>spicy_cards</c>: an option
    /// always on the cards (<see cref="Always"/>) is one of them each, so they are no more than it, and the rest need an
    /// option that is drawn; an always option's mode is named by no other option.</summary>
    private static List<RotationSpicy> SpicyOptions(string folder, TomlTable table, Dictionary<string, RotationMode> modes, int spicyCards)
    {
        var spicy = new List<RotationSpicy>();
        if (table.TryGetValue("spicy", out var s))
        {
            if (s is not TomlTableArray options)
            {
                throw new InvalidDataException($"{FileName}: spicy is a list of options, [[spicy]]");
            }
            foreach (var option in options)
            {
                var what = $"[[spicy]] {spicy.Count + 1}";
                var always = Always(option, what);
                var (mode, weight) = Option(folder, option, what, modes, spicy: true, weighted: !always);
                spicy.Add(new RotationSpicy(mode, weight, always));
            }
        }
        if (spicyCards > 0 && spicy.Count == 0)
        {
            throw new InvalidDataException($"{FileName}: spicy_cards is {spicyCards}, and there is no [[spicy]] option");
        }
        var alwaysCount = spicy.Count(o => o.Always);
        if (alwaysCount > spicyCards)
        {
            var named = string.Join(", ", spicy.Select((o, i) => (o, i)).Where(x => x.o.Always).Select(x => $"[[spicy]] {x.i + 1} ({x.o.Mode.File})"));
            throw new InvalidDataException($"{FileName}: {alwaysCount} [[spicy]] options are always on the cards, more than spicy_cards = {spicyCards}: {named}");
        }
        if (alwaysCount > 0 && spicyCards > alwaysCount && spicy.All(o => o.Always))
        {
            throw new InvalidDataException($"{FileName}: spicy_cards is {spicyCards}, {alwaysCount} of them always, and no [[spicy]] option without always to draw the rest from");
        }
        for (var i = 0; i < spicy.Count; i++)
        {
            var file = spicy[i].Mode.File;
            if (spicy[i].Always && spicy.Count(o => o.Mode.File == file) > 1)
            {
                throw new InvalidDataException($"{FileName} [[spicy]] {i + 1}: {file} is always on the cards, and another [[spicy]] option names it too");
            }
        }
        return spicy;
    }

    /// <summary>A vote's options: <see cref="Cards"/> course cards from the pool, <see cref="SpicyCards"/> of them
    /// spicy (first one of each option that is always on the cards, in the file's order, then the rest each a spicy
    /// option from the spicy bag of the others; each on one course from that mode's bag, among those of its list the
    /// pool holds; a normal card when none is held), taken first, and the normal cards from the normal mode's bag, at
    /// places drawn among the cards, every course once; then "Random course". Each spicy card is another option while
    /// one not yet on a card has a course left (so two spicy cards of a rotation of two are both of them); only past
    /// that may an option come again, on another course. <paramref name="bags"/> are the lobby's, kept from vote to
    /// vote: what a card offers is out of its bag until the rest have been offered. No card is a course in a mode
    /// that <paramref name="allowed"/> refuses (null: none is refused), unless the vote would have no card at all.
    /// <paramref name="draw"/>(n) draws a whole number from 0 to n - 1.</summary>
    public IReadOnlyList<QuickPlayOption> Vote(IReadOnlyList<int> pool, Func<int, int> draw, RotationBags bags,
        Func<int, RotationMode, bool>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(bags);
        var used = new HashSet<int>();
        var spicy = new List<QuickPlayOption>();
        var always = Spicy.Where(s => s.Always).ToList();
        foreach (var option in always)
        {
            if (Course(option.Mode, pool, draw, bags, used, allowed) is { } course)
            {
                spicy.Add(new QuickPlayOption(course, option.Mode, true));
                used.Add(course);
            }
        }
        for (var i = 0; i < SpicyCards - always.Count && SpicyOption(pool, draw, bags, used, spicy, allowed) is { } option; i++)
        {
            spicy.Add(option);
            used.Add(option.Course);
        }
        var cards = new List<QuickPlayOption>();
        while (cards.Count < Cards - spicy.Count && Course(Normal, pool, draw, bags, used, allowed) is { } course)
        {
            cards.Add(new QuickPlayOption(course, Normal, false));
            used.Add(course);
        }
        if (allowed is not null && cards.Count + spicy.Count == 0)
        {
            return Vote(pool, draw, bags);   // (a pool of the one course that is refused)
        }
        foreach (var option in spicy)
        {
            cards.Insert(draw(cards.Count + 1), option);
        }
        cards.Add(new QuickPlayOption(CourseVote.RandomCourse, Normal, false));
        return cards;
    }

    /// <summary>One vote by itself, of bags of its own: every course and spicy option at its chance.</summary>
    public IReadOnlyList<QuickPlayOption> Vote(IReadOnlyList<int> pool, Func<int, int> draw) => Vote(pool, draw, new RotationBags());

    /// <summary>What "Random course" races: with the chance <see cref="RandomSpicyChance"/> a spicy option (the spicy
    /// bag's next, never one that is always on the cards, then the next course of its bag the pool holds), otherwise
    /// the normal mode on the next course of its bag. The bags are the vote's (<see cref="Vote(IReadOnlyList{int}, Func{int, int}, RotationBags, Func{int, RotationMode, bool}?)"/>),
    /// and so is <paramref name="allowed"/>, which gives way when the normal mode has nothing else. A list the pool
    /// holds nothing of is drawn from whole: the mode's word stands over the pool.</summary>
    public QuickPlayOption Random(IReadOnlyList<int> pool, Func<int, int> draw, RotationBags bags,
        Func<int, RotationMode, bool>? allowed = null)
    {
        ArgumentNullException.ThrowIfNull(pool);
        ArgumentNullException.ThrowIfNull(draw);
        ArgumentNullException.ThrowIfNull(bags);
        if (Spicy.Any(s => !s.Always) && draw(ChanceSteps) < RandomSpicyChance * ChanceSteps && SpicyOption(pool, draw, bags, [], [], allowed) is { } spicy)
        {
            return spicy;
        }
        if ((Course(Normal, pool, draw, bags, [], allowed) ?? Course(Normal, pool, draw, bags, [], null)) is { } course)
        {
            return new QuickPlayOption(course, Normal, false);
        }
        var whole = (Normal.Terms.Courses ?? pool).ToList();
        return new QuickPlayOption(whole[draw(whole.Count)], Normal, false);
    }

    /// <summary>One draw by itself, of bags of its own.</summary>
    public QuickPlayOption Random(IReadOnlyList<int> pool, Func<int, int> draw) => Random(pool, draw, new RotationBags());

    /// <summary>The spicy bag's next option (of those not always on the cards) with a course left (of the pool, not
    /// <paramref name="used"/>, allowed), on the next such course of its bag: an option not yet on one of the vote's <paramref name="cards"/> while there is
    /// one, else any. Null: no option has a course left.</summary>
    private QuickPlayOption? SpicyOption(IReadOnlyList<int> pool, Func<int, int> draw, RotationBags bags, HashSet<int> used,
        IReadOnlyList<QuickPlayOption> cards, Func<int, RotationMode, bool>? allowed)
    {
        RotationMode Mode(string file) => Spicy.First(s => s.Mode.File == file && !s.Always).Mode;
        bool Open(string file) => Mode(file) is var mode && Within(mode, pool).Any(c => !used.Contains(c) && (allowed?.Invoke(c, mode) ?? true));
        var files = Spicy.Where(s => !s.Always).SelectMany(s => Enumerable.Repeat(s.Mode.File, s.Weight)).ToList();
        if (!bags.Spicy.TryTake(files, draw, f => Open(f) && !cards.Any(c => c.Mode.File == f), out var chosen)
            && !bags.Spicy.TryTake(files, draw, Open, out chosen))
        {
            return null;
        }
        return Course(Mode(chosen), pool, draw, bags, used, allowed) is { } course ? new QuickPlayOption(course, Mode(chosen), true) : null;
    }

    /// <summary>The next course of a mode's bag: of the pool, not <paramref name="used"/>, allowed. Null: none.</summary>
    private static int? Course(RotationMode mode, IReadOnlyList<int> pool, Func<int, int> draw, RotationBags bags, HashSet<int> used,
        Func<int, RotationMode, bool>? allowed) =>
        bags.Courses(mode.File).TryTake([.. Within(mode, pool)], draw, c => !used.Contains(c) && (allowed?.Invoke(c, mode) ?? true), out var course)
            ? course : null;

    /// <summary>The courses of the pool a mode may race on: its list's, or all of them (no list, <c>courses all</c>).</summary>
    private static IEnumerable<int> Within(RotationMode mode, IReadOnlyList<int> pool) =>
        mode.Terms.Courses is { Count: > 0 } listed ? listed.Where(pool.Contains) : pool;

    private static (RotationMode Mode, int Weight) Option(string folder, TomlTable option,
        string what, Dictionary<string, RotationMode> modes, bool spicy, bool weighted)
    {
        string[] keys = spicy ? ["mode", "weight", "always"] : ["mode"];
        if (option.ContainsKey("courses"))
        {
            throw new InvalidDataException($"{FileName} {what}: courses is no key of the rotation any more: the mode file says them, courses [\"Venue: Track\"]; (left out: the pool)");
        }
        if (option.Keys.FirstOrDefault(k => !keys.Contains(k)) is { } unknown)
        {
            throw new InvalidDataException($"{FileName} {what}: '{unknown}' is not a key of an option: {string.Join(", ", keys)}");
        }
        if (!option.TryGetValue("mode", out var m) || m is not string file || file.Length == 0)
        {
            throw new InvalidDataException($"{FileName} {what}: mode names its mode file, mode = \"competitive.fzmode\"");
        }
        if (!modes.TryGetValue(file, out var mode))
        {
            mode = Compiled(folder, file);
            modes[file] = mode;
        }
        var weight = weighted ? Whole(option, "weight", 1, 1, 1000, $" {what}") : 0;
        return (mode, weight);
    }

    /// <summary>A spicy option's <c>always</c>: true, on every vote's cards, and then no weight (it is in no draw);
    /// false or left out, drawn at its weight.</summary>
    private static bool Always(TomlTable option, string what)
    {
        if (!option.TryGetValue("always", out var a))
        {
            return false;
        }
        if (a is not bool always)
        {
            throw new InvalidDataException($"{FileName} {what}: always is true or false");
        }
        if (always && option.ContainsKey("weight"))
        {
            var file = option.TryGetValue("mode", out var m) && m is string f ? $" ({f})" : "";
            throw new InvalidDataException($"{FileName} {what}{file}: an option always on the cards is in no draw: always = true, or a weight, not both");
        }
        return always;
    }

    private static RotationMode Compiled(string folder, string file, bool rotation = true)
    {
        if (file != Path.GetFileName(file) || !file.EndsWith(".fzmode", StringComparison.Ordinal))
        {
            throw new InvalidDataException($"{FileName}: '{file}' is not a mode file beside it (a name ending .fzmode)");
        }
        var path = Path.Combine(folder, file);
        if (!File.Exists(path))
        {
            throw new InvalidDataException($"{FileName}: its mode {file} is not there ({path})");
        }
        var compiled = ModeCompiler.Compile(File.ReadAllText(path));
        if (!compiled.Succeeded)
        {
            throw new InvalidDataException($"{file} {compiled.Errors[0]}");
        }
        // a card names one course of the mode's list, so a pin is no card's, and a Quick Play lobby's seats are its own.
        // (A list holds courses of the pool alone, CoursePool.Default: the compiler refuses any other, line and all.)
        var terms = ModeTerms.Of(compiled.Mode!);
        if (terms.Solo)
        {
            throw new InvalidDataException(rotation ? $"{file}: a solo mode is raced alone, and no rotation holds it"
                : $"{file}: a solo mode is raced alone, and no lobby holds it");
        }
        if (rotation && (terms.Course is not null || terms.Racers is not null))
        {
            throw new InvalidDataException($"{file}: a mode of Quick Play's rotation says neither course nor racers: its cards draw from its courses, and its lobby has the seats");
        }
        return new RotationMode(file, compiled.Mode!, compiled.Hash!);
    }

    private static int Whole(TomlTable table, string key, int absent, int least, int most, string what = "")
    {
        if (!table.TryGetValue(key, out var v))
        {
            return absent;
        }
        if (v is not long value || value < least || value > most)
        {
            throw new InvalidDataException($"{FileName}{what}: {key} is a whole number from {least} to {most}");
        }
        return (int)value;
    }

    private static double Number(object value, string key) => value switch
    {
        double d => d,
        long l => l,
        _ => throw new InvalidDataException($"{FileName}: {key} is a number"),
    };
}
