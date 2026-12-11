// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using Online.Protocol;
using Xunit;

namespace Protocol.Tests;

/// <summary>The race's values as properties (rule set 3, api 0.7.60; the owner's philosophy of 2026-12-09): the clock
/// (race.clock_limit, the event time_up), side and spin attacks per machine (seat.side_attacks, seat.spin_attacks) and
/// the race's laps (race.laps written). Each is refused in a file of an older api with the version it needs, and each
/// has the setup word it is the property of where its race needs one.</summary>
public sealed class ModePropertiesTests
{
    private static string File(string api, string body) => $"mode \"Test\" {{\n  api {api};\n}}\n{body}";

    private static string Error(string source) => Assert.Single(ModeCompiler.Compile(source).Errors);

    private static ModeCompilation Compiled(string body)
    {
        var result = ModeCompiler.Compile(File("0.7.60", body));
        Assert.Empty(result.Errors);
        return result;
    }

    [Theory]
    [InlineData("clock_limit 3min;\nrule \"R\" { event every step; do { race.clock_limit = 4min; } }\n", "race.clock_limit")]
    [InlineData("clock_limit 3min;\nglobal int c;\nrule \"R\" { event every step; do { c = race.clock_limit; } }\n", "race.clock_limit")]
    [InlineData("clock_limit 3min;\nrule \"R\" { event time_up; do { end_race; } }\n", "the event time_up")]
    [InlineData("laps 3;\nrule \"R\" { event every step; do { race.laps = 4; } }\n", "race.laps")]
    [InlineData("rule \"R\" { event lap(s); do { s.side_attacks = off; } }\n", "seat.side_attacks")]
    [InlineData("rule \"R\" { event lap(s); do { s.spin_attacks = off; } }\n", "seat.spin_attacks")]
    [InlineData("global bool b;\nrule \"R\" { event lap(s); do { b = s.side_attacks; } }\n", "seat.side_attacks")]
    [InlineData("global bool b;\nrule \"R\" { event lap(s); do { b = s.spin_attacks; } }\n", "seat.spin_attacks")]
    [InlineData("rule \"R\" { event lap(s); do { s.result_time = s.best_lap; } }\n", "seat.result_time")]
    [InlineData("global int t;\nrule \"R\" { event lap(s); do { t = s.result_time; } }\n", "seat.result_time")]
    [InlineData("rule \"R\" { event lap(s); do { show_time s, s.best_lap, \"BEST\"; } }\n", "show_time")]
    [InlineData("global int t;\nrule \"R\" { event lap(s); do { t = s.best_lap_time; } }\n", "seat.best_lap_time")]
    [InlineData("rule \"R\" { event lap(s); do { s.disqualified = on; } }\n", "seat.disqualified")]
    [InlineData("global bool b;\nrule \"R\" { event lap(s); do { b = s.disqualified; } }\n", "seat.disqualified")]
    public void AnOlderFileIsToldTheVersionItNeeds(string body, string what)
    {
        Assert.Equal($"line 2: {what} needs api 0.7.60: this file says api 0.6.5", Error(File("0.6.5", body)));
        Assert.Empty(ModeCompiler.Compile(File("0.7.60", body)).Errors);
    }

    /// <summary>clock_beeps (api 0.7.60; the owner, 2026-12-11): a setup word, refused at its line in an older file; off
    /// is the package's 0, on its 1, and left out the package has no such word (the game's ticks).</summary>
    [Fact]
    public void TheClocksBeepsAreASetupWordOf0760()
    {
        Assert.Equal("line 5: clock_beeps needs api 0.7.60: this file says api 0.6.5",
            Error(File("0.6.5", "clock_limit 3min;\nclock_beeps off;\n")));
        Assert.Equal([0], Assert.Single(Compiled("clock_limit 3min;\nclock_beeps off;\n").Mode!.Setups, s => s.Id == ModeSetup.ClockBeeps).Arguments.Select(a => a.Value));
        Assert.Equal([1], Assert.Single(Compiled("clock_limit 3min;\nclock_beeps on;\n").Mode!.Setups, s => s.Id == ModeSetup.ClockBeeps).Arguments.Select(a => a.Value));
        Assert.DoesNotContain(Compiled("clock_limit 3min;\n").Mode!.Setups, s => s.Id == ModeSetup.ClockBeeps);
    }

    [Fact]
    public void TheClocksWordsNeedTheClock()
    {
        Assert.Equal("line 4: race.clock_limit moves the race's clock: a mode with it needs clock_limit, the clock's start",
            Error(File("0.7.60", "rule \"R\" { event every step; do { race.clock_limit = 4min; } }\n")));
        Assert.Equal("line 4: time_up comes when the race's clock runs out: a mode with it needs clock_limit",
            Error(File("0.7.60", "rule \"R\" { event time_up; do { end_race; } }\n")));
        // a read alone is 0 without a clock: no refusal
        Assert.Empty(ModeCompiler.Compile(File("0.7.60", "global int c;\nrule \"R\" { event every step; do { c = race.clock_limit; } }\n")).Errors);
        // show_clock and clock_limit stay one or the other
        Assert.Contains("show_clock and clock_limit", Error(File("0.7.60",
            "clock_limit 1min;\nrule \"R\" { event every step; while true; do { show_clock 60; } }\nrule \"T\" { event time_up; do { } }\n")));
    }

    [Fact]
    public void TheClocksWordsCompileAsTheirRowsSay()
    {
        var mode = Compiled("param length \"Race length\" delay 3min..7min step 30s default 3min;\nclock_limit length;\n" +
                            "rule \"More\" { event time_up; do { race.clock_limit += 30s; } }\n").Mode!;
        Assert.Equal(ModeEvent.TimeUp, Assert.Single(mode.Rules).Event);
        var code = ModeDisassembler.List(ModeCompiler.Compile(File("0.7.60",
            "clock_limit 3min;\nrule \"More\" { event time_up; do { race.clock_limit += 30s; } }\n")).Package!);
        Assert.Contains("RaceRead clock_limit", code, StringComparison.Ordinal);
        Assert.Contains("Action race.clock_limit", code, StringComparison.Ordinal);
    }

    [Fact]
    public void TheLapsAreWrittenOnlyInARaceWithAFinishLine()
    {
        Assert.Equal("line 5: race.laps changes the laps to the finish line, and laps unlimited has none: a race with no finish line is a race type of its own",
            Error(File("0.7.60", "laps unlimited;\nrule \"R\" { event every step; do { race.laps = 4; } }\n")));
        Assert.Contains("laps unlimited has none", Error(File("0.7.60", "laps 0;\nrule \"R\" { event every step; do { race.laps = 4; } }\n")));
        // a number, a parameter (whose 0 the game leaves as it is), by course, or the game's own 3
        Compiled("laps 3;\nrule \"R\" { event every step; do { race.laps = 4; } }\n");
        Compiled("param n \"Laps\" number 0..9 default 3;\nlaps n;\nrule \"R\" { event every step; do { race.laps += 1; } }\n");
        Compiled("rule \"R\" { event every step; do { race.laps = race.laps - 1; } }\n");
        Compiled("laps by course { \"Mute City: Sonic Oval\": 8; else: 3; }\nrule \"R\" { event lap(s); do { race.laps = 9; } }\n");
        // a whole number
        Assert.Contains("race.laps", Error(File("0.7.60", "rule \"R\" { event every step; do { race.laps = 1.5; } }\n")));
    }

    /// <summary>The community's rule: side attacks off for each machine after its own first lap.</summary>
    [Fact]
    public void SideAttacksAreAMachinesOwn()
    {
        var code = ModeDisassembler.List(Compiled(
            "rule \"No side attacks after your first lap\" { event lap(s); when s.lap >= 1; do { s.side_attacks = off; } }\n" +
            "rule \"Spin back\" { event lap(s); do { s.spin_attacks = not s.spin_attacks; race.spin_attacks = on; } }\n").Package!);
        Assert.Contains("Action seat.side_attacks", code, StringComparison.Ordinal);
        Assert.Contains("SeatRead spin_attacks", code, StringComparison.Ordinal);
        Assert.Contains("Action race.spin_attacks", code, StringComparison.Ordinal);
        Assert.Contains("seat.side_attacks", Error(File("0.7.60", "rule \"R\" { event lap(s); do { s.side_attacks = 1; } }\n")));
        Assert.Contains("seat.spin_attacks", Error(File("0.7.60", "rule \"R\" { event lap(s); do { s.spin_attacks += true; } }\n")));
    }

    /// <summary>The fast lap contest's words: a machine's results time (seat.result_time, read and written, in
    /// thousandths), SCORE as a time (show_time, in thousandths; show_score's arguments: the label and the font
    /// optional) and the game's own best lap in thousandths (seat.best_lap_time).</summary>
    [Fact]
    public void AResultsTimeAndATimeOnTheHud()
    {
        var code = ModeDisassembler.List(Compiled(
            "rule \"Best\" { event each seat; while seat.best_lap_time > 0; do { show_time seat, seat.best_lap_time, \"BEST\"; seat.result_time = seat.best_lap_time; } }\n" +
            "rule \"Plain\" { event lap(s); do { show_time s, 60; show_time s, 120, \"LAP\", CAPS; s.result_time = s.result_time - 1; } }\n").Package!);
        Assert.Contains("Action show_time", code, StringComparison.Ordinal);
        Assert.Contains("Action seat.result_time", code, StringComparison.Ordinal);
        Assert.Contains("SeatRead result_time", code, StringComparison.Ordinal);
        Assert.Contains("SeatRead best_lap_time", code, StringComparison.Ordinal);
        Assert.Equal("line 4: show_time takes its label in quotes: show_time s, n, \"BEST\";",
            Error(File("0.7.60", "rule \"R\" { event lap(s); do { show_time s, 60, 3; } }\n")));
        Assert.Contains("seat.result_time", Error(File("0.7.60", "rule \"R\" { event lap(s); do { s.result_time = 1.5; } }\n")));
    }

    /// <summary>A machine disqualified in the results (seat.disqualified, api 0.7.60, read and written, a bool; the owner,
    /// 2026-12-11, of the fast lap's racer with no lap): on and off, read back; a number is refused.</summary>
    [Fact]
    public void ADisqualifiedRow()
    {
        var code = ModeDisassembler.List(Compiled(
            "clock_limit 30s;\nrule \"Clock\" { event time_up; do { for each seat where seat.best_lap_time == 0 { seat.disqualified = on; } } }\n" +
            "rule \"Back\" { event lap(s); when s.disqualified; do { s.disqualified = off; } }\n").Package!);
        Assert.Contains("Action seat.disqualified", code, StringComparison.Ordinal);
        Assert.Contains("SeatRead disqualified", code, StringComparison.Ordinal);
        Assert.Contains("seat.disqualified", Error(File("0.7.60", "rule \"R\" { event lap(s); do { s.disqualified = 2; } }\n")));
    }

    /// <summary>A package that says rule set 2 and holds a word of rule set 3 is no compiler's: refused when read, as
    /// a game of 0.7.53 refuses a package of rule set 3 whole (newer than its build).</summary>
    [Fact]
    public void APackageHoldsNothingNewerThanItsRuleSet()
    {
        var package = ModeCompiler.Compile(File("0.7.60", "clock_limit 1min;\nrule \"R\" { event time_up; do { end_race; } }\n")).Package!;
        Assert.Equal(3, ModePackage.Read(package).Api);
        var older = (byte[])package.Clone();
        older[7] = 2;
        Assert.Equal("the package is of rule set 2 and holds the event time_up, which is of rule set 3 (api 0.7.60)",
            Assert.Throws<InvalidDataException>(() => ModePackage.Read(older)).Message);
        Assert.Equal("This lobby's game mode needs Piconet 0.7.60. Update the launcher to race it.", ModeLevels.UpdateText(3));
    }
}
