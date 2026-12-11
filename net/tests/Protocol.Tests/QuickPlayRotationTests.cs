// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using Online.Protocol;
using TestSupport;

namespace Protocol.Tests;

/// <summary>Quick Play's rotation (QuickPlayRotation) over protocol/tests/vectors/quickplay/, a rotation of today's
/// words, and the official protocol/quickplay/ as far as today's compiler takes it: the cards of a vote, Random's draw,
/// the laps and the CPU flag, what a file that does not load says, and the messages that carry a mode.</summary>
public sealed class QuickPlayRotationTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("rotation-").FullName;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private static string Vectors => RepositoryFolder.Protocol("protocol", "tests", "vectors", "quickplay");

    private static QuickPlayRotation Rotation() => QuickPlayRotation.Read(Vectors);

    /// <summary>The vectors' rotation copied to a folder of the test's own, its file replaced by <paramref name="toml"/>.</summary>
    private string WithFile(string toml)
    {
        foreach (var file in Directory.GetFiles(Vectors, "*.fzmode"))
        {
            File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)), overwrite: true);
        }
        File.WriteAllText(Path.Combine(_folder, QuickPlayRotation.FileName), toml);
        return _folder;
    }

    [Fact]
    public void TheVectorsRotationReads()
    {
        var rotation = Rotation();
        Assert.Equal(5, rotation.Cards);
        Assert.Equal(1, rotation.SpicyCards);
        Assert.Equal(0.15, rotation.RandomSpicyChance);
        Assert.Equal("Quick Play", rotation.Normal.Package.Name);
        var spicy = Assert.Single(rotation.Spicy);
        Assert.Equal("OVERDRIVE", spicy.Mode.Package.Badge);
        Assert.Equal([8], spicy.Mode.Terms.Courses!);
        Assert.Equal(1, rotation.Api);
        Assert.True(rotation.CpusAllowed);
        Assert.True(rotation.CpuVote);
    }

    [Fact]
    public void EveryVoteHasFiveCardsOneSpicyAndRandom()
    {
        var rotation = Rotation();
        var random = new Random(7);
        for (var round = 0; round < 200; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next);
            Assert.Equal(6, vote.Count);
            Assert.Equal(CourseVote.RandomCourse, vote[^1].Course);
            var spicy = Assert.Single(vote, o => o.Spicy);
            Assert.Equal(8, spicy.Course);
            Assert.Equal("OVERDRIVE", spicy.Card.Badge);
            Assert.Equal(0, spicy.Card.Laps);   // laps unlimited
            Assert.Equal(5, vote.Take(5).Select(o => o.Course).Distinct().Count());
            Assert.All(vote.Take(5).Where(o => !o.Spicy), o => Assert.Equal((3, (string?)null), (o.Card.Laps!.Value, o.Card.Badge)));
            Assert.Null(vote[^1].Card.Laps);
        }
    }

    [Fact]
    public void TheSpicyCardTakesEveryPlace()
    {
        var rotation = Rotation();
        var random = new Random(3);
        var places = Enumerable.Range(0, 400).Select(_ => rotation.Vote(CoursePool.Default, random.Next).ToList().FindIndex(o => o.Spicy));
        Assert.Equal([0, 1, 2, 3, 4], places.Distinct().Order());
    }

    [Fact]
    public void APoolWithoutTheSpicyCourseShowsNormalCardsOnly()
    {
        var pool = CoursePool.Default.Where(c => c != 8).ToList();
        var vote = Rotation().Vote(pool, new Random(1).Next);
        Assert.Equal(6, vote.Count);
        Assert.DoesNotContain(vote, o => o.Spicy);
        Assert.All(vote.Take(5), o => Assert.Contains(o.Course, pool));
    }

    [Fact]
    public void RandomLandsOnSpicyAtItsChance()
    {
        var rotation = Rotation();
        var random = new Random(11);
        var draws = Enumerable.Range(0, 20_000).Select(_ => rotation.Random(CoursePool.Default, random.Next)).ToList();
        var spicy = draws.Count(d => d.Spicy) / (double)draws.Count;
        Assert.InRange(spicy, 0.13, 0.17);
        Assert.All(draws.Where(d => d.Spicy), d => Assert.Equal(8, d.Course));
        Assert.All(draws.Where(d => !d.Spicy), d => Assert.Same(rotation.Normal, d.Mode));
    }

    [Fact]
    public void AChanceOfNoneNeverLandsOnSpicy()
    {
        var rotation = QuickPlayRotation.Read(WithFile("""
            random_spicy_chance = 0
            [normal]
            mode = "competitive.fzmode"
            [[spicy]]
            mode = "overdrive.fzmode"
            """));
        var random = new Random(5);
        Assert.DoesNotContain(Enumerable.Range(0, 2000).Select(_ => rotation.Random(CoursePool.Default, random.Next)), d => d.Spicy);
    }

    [Fact]
    public void TheMatchStartCarriesTheModeOnItsDefaults()
    {
        var spicy = Rotation().Spicy[0].Mode;
        var start = spicy.Start();
        Assert.Equal(spicy.Hash, start.Hash);
        Assert.Equal([10], start.Params);
        Assert.Equal(spicy.Hash, ModePackage.Hash(Convert.FromBase64String(start.Package)));
    }

    [Theory]
    [InlineData("leaderboards = true\n[normal]\nmode = \"competitive.fzmode\"", "never has leaderboards")]
    [InlineData("cards = 5", "no [normal] option")]
    [InlineData("votes = 3\n[normal]\nmode = \"competitive.fzmode\"", "'votes' is not a key")]
    [InlineData("random_spicy_chance = 1.5\n[normal]\nmode = \"competitive.fzmode\"", "a chance from 0 to 1")]
    [InlineData("[normal]\nmode = \"missing.fzmode\"", "missing.fzmode is not there")]
    [InlineData("[normal]\nmode = \"../competitive.fzmode\"", "is not a mode file beside it")]
    [InlineData("[normal]\nmode = \"competitive.fzmode\"\ncourses = [2]", "the mode file says them")]
    [InlineData("spicy_cards = 0\n[normal]\nmode = \"competitive.fzmode\"\ncourses = \"pool\"", "the mode file says them")]
    [InlineData("[normal]\nmode = \"competitive.fzmode\"\n[[spicy]]\nmode = \"overdrive.fzmode\"\ncourses = [8]", "the mode file says them")]
    [InlineData("[normal]\nmode = \"competitive.fzmode\"", "spicy_cards is 1, and there is no [[spicy]] option")]
    public void AFileThatDoesNotLoadSaysWhy(string toml, string says)
    {
        var error = Assert.Throws<InvalidDataException>(() => QuickPlayRotation.Read(WithFile(toml)));
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    /// <summary>A rotation of a normal mode and a spicy one, whose words are the test's: the normal says nothing unless told.</summary>
    private QuickPlayRotation WithCourses(string spicyWords, string normalWords = "", int cards = 5)
    {
        var folder = WithFile($"cards = {cards}\nrandom_spicy_chance = 0.5\n[normal]\nmode = \"n.fzmode\"\n[[spicy]]\nmode = \"s.fzmode\"\n");
        File.WriteAllText(Path.Combine(folder, "n.fzmode"), $"mode \"N\" {{ api 1; }}\n{normalWords}\n");
        File.WriteAllText(Path.Combine(folder, "s.fzmode"), $"mode \"S\" {{ api 1; badge \"S\"; }}\n{spicyWords}\n");
        return QuickPlayRotation.Read(folder);
    }

    private const string TwoCourses = "courses [\"Lightning: Loop Cross\", \"Mute City: Sonic Oval\"];";

    /// <summary>A list of several: one card for the mode each vote, on a course drawn from the list (both come up), and
    /// no course on two cards. Random's spicy draw takes one course of the list too.</summary>
    [Fact]
    public void AListOfSeveralIsOneCardOnOneOfItsCourses()
    {
        var rotation = WithCourses(TwoCourses);
        var random = new Random(4);
        var seen = new HashSet<int>();
        for (var round = 0; round < 300; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next);
            var spicy = Assert.Single(vote, o => o.Spicy);
            Assert.True(spicy.Course is 8 or 36);
            seen.Add(spicy.Course);
            Assert.Equal(5, vote.Take(5).Select(o => o.Course).Distinct().Count());
        }
        Assert.Equal([8, 36], seen.Order());
        var draws = Enumerable.Range(0, 2000).Select(_ => rotation.Random(CoursePool.Default, random.Next)).ToList();
        Assert.Equal([8, 36], draws.Where(d => d.Spicy).Select(d => d.Course).Distinct().Order());
        Assert.Contains(draws, d => !d.Spicy && d.Course is not (8 or 36));
    }

    /// <summary>A spicy mode without a list is on any course of the pool; <c>courses all</c> the same.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("courses all;")]
    public void ASpicyModeWithoutAListIsOnAnyCourse(string words)
    {
        var rotation = WithCourses(words);
        var random = new Random(6);
        var seen = Enumerable.Range(0, 1000).Select(_ => Assert.Single(rotation.Vote(CoursePool.Default, random.Next), o => o.Spicy).Course).ToHashSet();
        Assert.Equal(CoursePool.Default.Order(), seen.Order());
    }

    /// <summary>The spicy card is drawn first: a normal mode whose list is the spicy one's course and one other shows the
    /// other alone, never the same course twice. Random stays on the normal mode's list.</summary>
    [Fact]
    public void TheNormalCardsDrawFromWhatTheSpicyCardLeft()
    {
        var rotation = WithCourses("courses [\"Lightning: Loop Cross\"];", TwoCourses);
        var random = new Random(8);
        for (var round = 0; round < 100; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next);
            Assert.Equal(8, Assert.Single(vote, o => o.Spicy).Course);
            Assert.Equal(36, Assert.Single(vote, o => !o.Spicy && o.Course != CourseVote.RandomCourse).Course);
            Assert.Equal(CourseVote.RandomCourse, vote[^1].Course);
            var drawn = rotation.Random(CoursePool.Default, random.Next);
            Assert.True(drawn.Course is 8 or 36);
        }
    }

    /// <summary>Spicy options of the test's own, every one a mode file whose words are <paramref name="spicyWords"/>,
    /// <paramref name="spicyCards"/> cards of them a vote.</summary>
    private QuickPlayRotation WithSpicy(int spicyCards, params string[] spicyWords)
    {
        var options = string.Concat(spicyWords.Select((_, i) => $"[[spicy]]\nmode = \"s{i}.fzmode\"\nweight = {i + 1}\n"));
        var folder = WithFile($"spicy_cards = {spicyCards}\nrandom_spicy_chance = 0.5\n[normal]\nmode = \"n.fzmode\"\n{options}");
        File.WriteAllText(Path.Combine(folder, "n.fzmode"), "mode \"N\" { api 1; }\n");
        for (var i = 0; i < spicyWords.Length; i++)
        {
            File.WriteAllText(Path.Combine(folder, $"s{i}.fzmode"), $"mode \"S{i}\" {{ api 1; badge \"S{i}\"; }}\n{spicyWords[i]}\n");
        }
        return QuickPlayRotation.Read(folder);
    }

    /// <summary>Two spicy cards of two or more options are two of them, each on its own course, at every place; the
    /// weights still choose which (of three, the heaviest comes most). Random's spicy draw is any of them.</summary>
    [Fact]
    public void TwoSpicyCardsAreTwoOptionsOnTwoCourses()
    {
        var rotation = WithSpicy(2, "", "", "");
        var random = new Random(21);
        var shown = new Dictionary<string, int>();
        var places = new HashSet<int>();
        for (var round = 0; round < 3000; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next).ToList();
            Assert.Equal(6, vote.Count);
            var spicy = vote.Where(o => o.Spicy).ToList();
            Assert.Equal(2, spicy.Count);
            Assert.NotEqual(spicy[0].Mode.File, spicy[1].Mode.File);
            Assert.Equal(5, vote.Take(5).Select(o => o.Course).Distinct().Count());   // no course twice in a vote
            Assert.All(spicy, o => Assert.Equal(o.Mode.Package.Badge, o.Card.Badge));
            foreach (var o in spicy)
            {
                shown[o.Mode.File] = shown.GetValueOrDefault(o.Mode.File) + 1;
                places.Add(vote.IndexOf(o));
            }
        }
        Assert.Equal([0, 1, 2, 3, 4], places.Order());
        Assert.True(shown["s0.fzmode"] < shown["s1.fzmode"] && shown["s1.fzmode"] < shown["s2.fzmode"], string.Join(", ", shown));
        var draws = Enumerable.Range(0, 4000).Select(_ => rotation.Random(CoursePool.Default, random.Next)).Where(d => d.Spicy).ToList();
        Assert.Equal(["s0.fzmode", "s1.fzmode", "s2.fzmode"], draws.Select(d => d.Mode.File).Distinct().Order());
    }

    /// <summary>A lobby's bags, kept from vote to vote: every course of the pool is on a normal card once before any is
    /// on one again, and no vote shows a course twice.</summary>
    [Fact]
    public void ALobbysVotesShowEveryCourseBeforeAnyAgain()
    {
        var rotation = WithSpicy(0);
        var (bags, random, shown) = (new RotationBags(), new Random(31), new List<int>());
        while (shown.Count < CoursePool.Default.Count * 6)
        {
            var cards = rotation.Vote(CoursePool.Default, random.Next, bags).Where(o => o.Course != CourseVote.RandomCourse).ToList();
            Assert.Equal(5, cards.Select(o => o.Course).Distinct().Count());
            shown.AddRange(cards.Select(o => o.Course));
        }
        foreach (var pass in shown.Chunk(CoursePool.Default.Count).Where(c => c.Length == CoursePool.Default.Count))
        {
            Assert.Equal(CoursePool.Default.Order(), pass.Order());
        }
    }

    /// <summary>The spicy options take turns by the spicy bag: of three weighing 1, 2 and 3, six votes' spicy cards are
    /// the first once, the second twice and the third three times, each on its own bag of courses.</summary>
    [Fact]
    public void ALobbysSpicyCardsGoThroughTheOptionsByWeight()
    {
        var rotation = WithSpicy(1, "", "", "");
        var (bags, random) = (new RotationBags(), new Random(32));
        var courses = new Dictionary<string, List<int>>();
        for (var pass = 0; pass < 40; pass++)
        {
            var spicy = Enumerable.Range(0, 6).Select(_ => Assert.Single(rotation.Vote(CoursePool.Default, random.Next, bags), o => o.Spicy)).ToList();
            Assert.Equal(["s0.fzmode", "s1.fzmode", "s1.fzmode", "s2.fzmode", "s2.fzmode", "s2.fzmode"], spicy.Select(o => o.Mode.File).Order());
            foreach (var o in spicy)
            {
                courses.TryAdd(o.Mode.File, []);
                courses[o.Mode.File].Add(o.Course);
            }
        }
        foreach (var pass in courses.Values.SelectMany(c => c.Chunk(CoursePool.Default.Count)).Where(c => c.Length == CoursePool.Default.Count))
        {
            Assert.Equal(CoursePool.Default.Order(), pass.Order());
        }
    }

    /// <summary>"Random course" takes from the lobby's bags too: with no spicy chance, its draws go through the pool,
    /// every course once a pass.</summary>
    [Fact]
    public void RandomTakesFromTheLobbysBags()
    {
        var rotation = WithSpicy(0);
        var (bags, random) = (new RotationBags(), new Random(33));
        for (var pass = 0; pass < 20; pass++)
        {
            var draws = Enumerable.Range(0, CoursePool.Default.Count).Select(_ => rotation.Random(CoursePool.Default, random.Next, bags)).ToList();
            Assert.Equal(CoursePool.Default.Order(), draws.Select(d => d.Course).Order());
        }
    }

    /// <summary>What the vote's holder refuses (the lobby's last race) is on no card and no draw while anything else is
    /// left, in its mode alone; a pool of that one course still has its card.</summary>
    [Fact]
    public void ARefusedCourseIsOnNoCardWhileAnotherIsLeft()
    {
        var rotation = WithSpicy(1, "");
        var (bags, random) = (new RotationBags(), new Random(34));
        bool Allowed(int course, RotationMode mode) => course != 8 || mode.File != "n.fzmode";
        var spicyOnIt = 0;
        for (var round = 0; round < 400; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next, bags, Allowed);
            Assert.Equal(6, vote.Count);
            Assert.DoesNotContain(vote, o => o.Course == 8 && !o.Spicy);
            spicyOnIt += vote.Count(o => o.Course == 8 && o.Spicy);
            var drawn = rotation.Random(CoursePool.Default, random.Next, bags, Allowed);
            Assert.False(drawn.Course == 8 && !drawn.Spicy);
        }
        Assert.True(spicyOnIt > 0);
        var only = WithSpicy(0).Vote([8], random.Next, new RotationBags(), (_, _) => false);
        Assert.Equal([8, CourseVote.RandomCourse], only.Select(o => o.Course));
        Assert.Equal(8, WithSpicy(0).Random([8], random.Next, new RotationBags(), (_, _) => false).Course);
    }

    /// <summary>Two spicy cards of one option are that option twice, on two courses. Two options on one course, the
    /// same one, are one spicy card: the other has no course left, and its place is a normal card's.</summary>
    [Fact]
    public void ASpicyOptionComesAgainOnlyWhenNoOtherIsLeft()
    {
        var random = new Random(22);
        var one = WithSpicy(2, "");
        for (var round = 0; round < 200; round++)
        {
            var spicy = one.Vote(CoursePool.Default, random.Next).Where(o => o.Spicy).ToList();
            Assert.Equal(2, spicy.Count);
            Assert.Equal(spicy[0].Mode.File, spicy[1].Mode.File);
            Assert.NotEqual(spicy[0].Course, spicy[1].Course);
        }
        const string LoopCross = "courses [\"Lightning: Loop Cross\"];";
        var crowded = WithSpicy(2, LoopCross, LoopCross);
        var drawn = new HashSet<string>();
        for (var round = 0; round < 200; round++)
        {
            var vote = crowded.Vote(CoursePool.Default, random.Next);
            var spicy = Assert.Single(vote, o => o.Spicy);
            Assert.Equal(8, spicy.Course);
            drawn.Add(spicy.Mode.File);
            Assert.Equal(5, vote.Take(5).Select(o => o.Course).Distinct().Count());
        }
        Assert.Equal(["s0.fzmode", "s1.fzmode"], drawn.Order());
    }

    /// <summary>A course outside the pool (each game would differ on 37, 38, 41) stops the load with the file and its line.</summary>
    [Theory]
    [InlineData("Story: Chapter 1")]
    [InlineData("Story: Chapter 2")]
    [InlineData("Story: Chapter 5")]
    public void AModeListingACourseOutsideThePoolIsRefusedAtLoad(string course)
    {
        var error = Assert.Throws<InvalidDataException>(() => WithCourses($"courses [\"{course}\"];"));
        Assert.StartsWith("s.fzmode line ", error.Message, StringComparison.Ordinal);
        Assert.Contains("no course of the pool", error.Message, StringComparison.Ordinal);
    }

    /// <summary>A pin is still no mode of the rotation's.</summary>
    [Fact]
    public void AModePinningACourseIsRefusedAtLoad()
    {
        var error = Assert.Throws<InvalidDataException>(() => WithCourses("course \"Lightning: Loop Cross\";"));
        Assert.Contains("says neither course nor racers", error.Message, StringComparison.Ordinal);
    }

    /// <summary>The official lists: Knockout, Ghost race and the normal mode all on the whole pool (Knockout's courses
    /// word went, owner 2026-11-05).</summary>
    [Fact]
    public void TheOfficialListsAreInTheModeFiles()
    {
        var rotation = Official();
        // every option races the pool but Death Race, whose own `courses` word (Drift Highway alone) is in its file
        Assert.All(rotation.Spicy.Where(s => s.Mode.File != "death_race.fzmode"), s => Assert.Null(s.Mode.Terms.Courses));
        Assert.Equal(DeathRaceCourses, rotation.Spicy.Single(s => s.Mode.File == "death_race.fzmode").Mode.Terms.Courses);
        Assert.Null(rotation.Normal.Terms.Courses);
    }

    [Fact]
    public void AModeThatDoesNotCompileIsNamedWithItsLine()
    {
        var folder = WithFile("spicy_cards = 0\n[normal]\nmode = \"broken.fzmode\"");
        File.WriteAllText(Path.Combine(folder, "broken.fzmode"), "mode \"Broken\" {\n  api 1;\n}\n\nlaps 100;\n");
        var error = Assert.Throws<InvalidDataException>(() => QuickPlayRotation.Read(folder));
        Assert.StartsWith("broken.fzmode line 5: ", error.Message, StringComparison.Ordinal);
    }

    private static QuickPlayRotation Official() => QuickPlayRotation.Read(RepositoryFolder.Protocol("protocol", "quickplay"));

    /// <summary>Death Race's `courses`: Big Blue: Drift Highway alone (the owner, 2026-12-06: "Drift Highway only", live
    /// through the mode store that day; eleven before), a course of the pool.</summary>
    private static readonly int[] DeathRaceCourses = [14];

    [Fact]
    public void TheOfficialRotationLoads()
    {
        var rotation = Official();
        // eleven course cards (twelve with Random: the vote's two rows of six), one of them spicy; Overdrive 1.5 times as often as each other spicy option (the owner, 2026-11-29: "Make Overdrive 1.5x"; live's 3 and 1)
        Assert.Equal((11, 1, 0.15, true), (rotation.Cards, rotation.SpicyCards, rotation.RandomSpicyChance, rotation.ShowLaps));
        Assert.Equal("Quick Play", rotation.Normal.Package.Name);
        Assert.Equal([("Knockout", "KNOCKOUT", 2), ("Ghost race", "GHOST RACE", 2), ("Overdrive", "OVERDRIVE", 3), ("Death Race", "DEATH RACE", 2), ("Crown", "CROWN", 2)],
            rotation.Spicy.Select(s => (s.Mode.Package.Name, s.Mode.Package.Badge, s.Weight)));
        Assert.True(rotation.CpusAllowed);
    }

    /// <summary>Every (course, mode) of the rotation compiles to a package every game can read, its match start's
    /// hash the package's, on the parameters' defaults.</summary>
    [Fact]
    public void EveryOfficialCardCompiles()
    {
        var rotation = Official();
        var random = new Random(9);
        var seen = new HashSet<(int, string)>();
        for (var round = 0; round < 3000; round++)   // one spicy card a vote: enough votes for each option on every course
        {
            foreach (var option in rotation.Vote(CoursePool.Default, random.Next))
            {
                seen.Add((option.Course, option.Mode.File));
            }
        }
        // every course of the pool in the five modes that race it, Death Race's one, Random
        Assert.Equal(5 * CoursePool.Default.Count + DeathRaceCourses.Length + 1, seen.Count);
        foreach (var mode in rotation.Modes)
        {
            var again = ModeCompiler.Compile(File.ReadAllText(RepositoryFolder.Protocol("protocol", "quickplay", mode.File)));
            Assert.True(again.Succeeded, string.Join("; ", again.Errors));
            Assert.Equal(mode.Hash, again.Hash);
            var start = mode.Start();
            var package = Convert.FromBase64String(start.Package);
            Assert.Equal(mode.Hash, ModePackage.Hash(package));
            Assert.Equal(mode.Package.Params.Select(p => p.Default), start.Params);
            Assert.Equal(mode.Package.Name, ModePackage.Read(package).Name);
        }
    }

    /// <summary>Design 6's table, course by course: the scene's laps where it has them, else 3.</summary>
    [Fact]
    public void TheOfficialCardsLapsGoByCourse()
    {
        var table = new Dictionary<string, int>
        {
            ["Sonic Oval"] = 8,
            ["Screw Drive"] = 6,
            ["Drift Highway"] = 6,
            ["Split Oval"] = 6,
            ["Twist Road"] = 6,
            ["Mobius Ring"] = 4,
            ["Meteor Stream"] = 4,
        };
        var normal = Official().Normal;
        foreach (var course in CourseTable.Courses)
        {
            var laps = table.GetValueOrDefault(course.Track, 3);
            Assert.Equal(laps, normal.Laps(course.Course));
            Assert.Equal((laps, (string?)null, normal.Package.About), (normal.Card(course.Course, spicy: false).Laps!.Value,
                normal.Card(course.Course, spicy: false).Badge, normal.Card(course.Course, spicy: false).About));
        }
        Assert.Null(normal.Card(CourseVote.RandomCourse, spicy: false).Laps);
    }

    /// <summary>Ghost race keeps its own copy of Quick Play's table (a mode file's laps change with a put to the mode
    /// store, a library macro's only with a build): on every course its laps are the normal mode's, and its spicy card
    /// says them. A host's number is every course's.</summary>
    [Fact]
    public void GhostRaceHasQuickPlaysLapsOnEveryCourse()
    {
        var rotation = Official();
        var ghost = rotation.Spicy.Single(s => s.Mode.File == "ghost_race.fzmode").Mode;
        foreach (var course in CourseTable.Courses)
        {
            Assert.Equal(rotation.Normal.Laps(course.Course), ghost.Laps(course.Course));
            Assert.Equal((rotation.Normal.Laps(course.Course), "GHOST RACE"), (ghost.Card(course.Course, spicy: true).Laps, ghost.Card(course.Course, spicy: true).Badge));
        }
        var laps = ghost.Package.Params[0];
        Assert.Equal(("Laps", "By course", 1, 99), (laps.Label, laps.Or, laps.Least, laps.Top));
        var values = ghost.Package.Params.Select(p => p.Default).ToArray();
        values[0] = 5;
        var hosted = new RotationMode(ghost.File, ghost.Package, ghost.Hash, values);
        Assert.All(CourseTable.Courses, c => Assert.Equal(5, hosted.Laps(c.Course)));
    }

    /// <summary>One spicy card a vote, one option of the five (Knockout,
    /// Ghost race, Overdrive, Death Race, Crown) on a course of the pool (Death Race on its one), Overdrive at
    /// weight 3 and the others at 2 (the owner, 2026-11-29: Overdrive 1.5x): over 3000 votes every option comes on every course it races, at every place, and
    /// Overdrive is about three in eleven of the spicy cards, each other about two in eleven.</summary>
    [Fact]
    public void TheOfficialVoteHasOneSpicyCardOnACourseOfThePool()
    {
        var rotation = Official();
        var random = new Random(13);
        var places = new HashSet<int>();
        var courses = new Dictionary<string, HashSet<int>>();
        var times = new Dictionary<string, int>();
        const int votes = 3000;
        for (var round = 0; round < votes; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next);
            Assert.Equal(12, vote.Count);
            Assert.Equal(CourseVote.RandomCourse, vote[^1].Course);
            var card = Assert.Single(vote, o => o.Spicy);
            places.Add(vote.ToList().IndexOf(card));
            var laps = card.Mode.File == "ghost_race.fzmode" ? rotation.Normal.Laps(card.Course) : 0;   // the others: no finish line
            var expected = card.Mode.File switch
            {
                "knockout.fzmode" => ("Knockout", "KNOCKOUT"),
                "ghost_race.fzmode" => ("Ghost race", "GHOST RACE"),
                "overdrive.fzmode" => ("Overdrive", "OVERDRIVE"),
                "death_race.fzmode" => ("Death Race", "DEATH RACE"),
                "crown.fzmode" => ("Crown", "CROWN"),
                _ => throw new InvalidDataException(card.Mode.File),
            };
            Assert.Equal((expected.Item1, expected.Item2, laps), (card.Mode.Package.Name, card.Card.Badge, card.Card.Laps!.Value));
            Assert.Contains(card.Course, CoursePool.Default);
            Assert.NotNull(card.Card.About);
            if (!courses.TryGetValue(card.Mode.File, out var seen))
            {
                courses[card.Mode.File] = seen = [];
            }
            seen.Add(card.Course);
            times[card.Mode.File] = times.GetValueOrDefault(card.Mode.File) + 1;
            Assert.Equal(11, vote.Take(11).Select(o => o.Course).Distinct().Count());   // no course twice in a vote
            Assert.All(vote.Where(o => !o.Spicy), o => Assert.Equal(("Quick Play", (string?)null), (o.Mode.Package.Name, o.Card.Badge)));
            Assert.All(vote.Take(11).Where(o => !o.Spicy), o => Assert.Equal(rotation.Normal.Laps(o.Course), o.Card.Laps));
        }
        Assert.Equal([0, 1, 2, 3, 4, 5, 6, 7, 8, 9, 10], places.Order());
        string[] files = ["crown.fzmode", "death_race.fzmode", "ghost_race.fzmode", "knockout.fzmode", "overdrive.fzmode"];
        Assert.Equal(files, courses.Keys.Order(StringComparer.Ordinal));
        foreach (var (file, seen) in courses)
        {
            // every course of the pool; Death Race: its one
            Assert.Equal(file == "death_race.fzmode" ? DeathRaceCourses : CoursePool.Default.Order(), seen.Order());
            Assert.InRange(times[file] / (double)votes, file == "overdrive.fzmode" ? 0.24 : 0.15, file == "overdrive.fzmode" ? 0.31 : 0.22);   // 3/11, 2/11
        }
    }

    /// <summary>A spicy option of one course (Death Race on Drift Highway, the owner, 2026-12-06) never makes a card
    /// impossible or a vote stall. While the lobby's last race was Death Race there (the server's <c>allowed</c>
    /// refuses that card, as the coordinator's rotation vote does) it is not open: the vote's spicy card and Random take
    /// another option, every vote still has its eleven cards, one spicy, and Random. Unrefused, its cards and Random's
    /// landings on it are all on Drift Highway. With two spicy cards a vote (the rotation's file says one today), the
    /// two are two options on two courses: Death Race comes only while Drift Highway is free, and the lobby's bags kept
    /// from vote to vote never hold it back for good.</summary>
    [Fact]
    public void ASpicyOptionOfOneCourseNeverStallsAVote()
    {
        var rotation = Official();
        const int drift = 14;   // Big Blue: Drift Highway
        Assert.Equal([drift], rotation.Spicy.Single(s => s.Mode.File == "death_race.fzmode").Mode.Terms.Courses!);
        Assert.Contains(drift, CoursePool.Default);
        static bool NotTheLastRace(int course, RotationMode mode) => !(course == drift && mode.File == "death_race.fzmode");
        var random = new Random(23);
        var bags = new RotationBags();
        for (var round = 0; round < 2000; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next, bags, NotTheLastRace);
            Assert.Equal(12, vote.Count);
            Assert.Equal(CourseVote.RandomCourse, vote[^1].Course);
            Assert.NotEqual("death_race.fzmode", Assert.Single(vote, o => o.Spicy).Mode.File);
            Assert.Equal(11, vote.Take(11).Select(o => o.Course).Distinct().Count());
            var drawn = rotation.Random(CoursePool.Default, random.Next, bags, NotTheLastRace);
            Assert.False(drawn.Spicy && drawn.Mode.File == "death_race.fzmode");
        }
        var deathRace = 0;
        for (var round = 0; round < 2000; round++)
        {
            var card = Assert.Single(rotation.Vote(CoursePool.Default, random.Next, bags), o => o.Spicy);
            var drawn = rotation.Random(CoursePool.Default, random.Next, bags);
            foreach (var option in new[] { card, drawn }.Where(o => o.Spicy && o.Mode.File == "death_race.fzmode"))
            {
                Assert.Equal(drift, option.Course);
                deathRace++;
            }
        }
        Assert.InRange(deathRace, 300, 500);   // the vote's card at 2 in 11 (about 364), Random's few on top

        var official = RepositoryFolder.Protocol("protocol", "quickplay");
        foreach (var file in Directory.GetFiles(official, "*.fzmode"))
        {
            File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)), overwrite: true);
        }
        var toml = File.ReadAllText(Path.Combine(official, QuickPlayRotation.FileName));
        Assert.Contains("spicy_cards = 1 ", toml, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_folder, QuickPlayRotation.FileName), toml.Replace("spicy_cards = 1 ", "spicy_cards = 2 ", StringComparison.Ordinal));
        var two = QuickPlayRotation.Read(_folder);
        Assert.Equal(2, two.SpicyCards);
        var twoBags = new RotationBags();
        var withDeathRace = 0;
        for (var round = 0; round < 2000; round++)
        {
            var vote = two.Vote(CoursePool.Default, random.Next, twoBags, round % 2 == 0 ? null : NotTheLastRace);
            Assert.Equal(12, vote.Count);
            var spicy = vote.Where(o => o.Spicy).ToList();
            Assert.Equal(2, spicy.Count);
            Assert.NotEqual(spicy[0].Mode.File, spicy[1].Mode.File);
            Assert.NotEqual(spicy[0].Course, spicy[1].Course);
            Assert.Equal(11, vote.Take(11).Select(o => o.Course).Distinct().Count());
            if (spicy.SingleOrDefault(o => o.Mode.File == "death_race.fzmode") is { } card)
            {
                Assert.Equal(drift, card.Course);
                Assert.True(round % 2 == 0);   // never while refused
                withDeathRace++;
            }
        }
        // about its share of all 4000 spicy cards (2 in 11: 727), though it is refused in half the votes: the bag gives
        // back in the next vote what a refused one held back
        Assert.InRange(withDeathRace, 550, 900);
    }

    [Fact]
    public void TheOfficialRandomLandsOnASpicyOptionAtItsChance()
    {
        var rotation = Official();
        var random = new Random(17);
        var draws = Enumerable.Range(0, 20_000).Select(_ => rotation.Random(CoursePool.Default, random.Next)).ToList();
        Assert.InRange(draws.Count(d => d.Spicy) / (double)draws.Count, 0.13, 0.17);
        foreach (var name in new[] { "Knockout", "Ghost race", "Overdrive", "Death Race", "Crown" })
        {
            var share = draws.Count(d => d.Spicy && d.Mode.Package.Name == name) / (double)draws.Count(d => d.Spicy);
            Assert.InRange(share, name == "Overdrive" ? 0.24 : 0.15, name == "Overdrive" ? 0.31 : 0.22);   // Overdrive at weight 3 (3/11), the others at 2 (2/11)
        }
        Assert.All(draws.Where(d => d.Spicy), d => Assert.True(d.Mode.Package.Name is "Knockout" or "Ghost race" or "Overdrive" or "Death Race" or "Crown"));
        Assert.All(draws.Where(d => d.Spicy), d => Assert.Contains(d.Course, CoursePool.Default));
        Assert.All(draws.Where(d => d.Spicy && d.Mode.Package.Name == "Death Race"), d => Assert.Contains(d.Course, DeathRaceCourses));
    }

    /// <summary>Its terms: no lap count, a race the mode ends, CPUs only by the vote.</summary>
    [Fact]
    public void KnockoutsTermsAreItsWords()
    {
        var terms = Official().Spicy[0].Mode.Terms;
        Assert.Equal(0, terms.Laps(8));
        Assert.Equal(0, terms.FinishLimit);
        Assert.True(terms.CpusAllowed);
    }

    /// <summary>Quick Play's own end stays: a mode's race has no finish limit unless it states it.</summary>
    [Fact]
    public void TheOfficialNormalModeStatesTheFinishLimit()
    {
        var compiled = ModeCompiler.Compile(File.ReadAllText(RepositoryFolder.Protocol("protocol", "quickplay", "competitive.fzmode")));
        Assert.True(compiled.Succeeded, string.Join("; ", compiled.Errors));
        var terms = ModeTerms.Of(compiled.Mode!);
        Assert.Equal(90, terms.FinishLimit);
        Assert.True(terms.CpusAllowed);
        Assert.Equal(CpuFillMode.Vote, terms.CpuFill);
        Assert.Equal(8, terms.Laps(CourseTable.Courses.First(c => c.Track == "Sonic Oval").Course));
    }

    /// <summary>Each official mode's progress (<see cref="ModeTerms.Progress"/>, the Quick Play page's NOW): Knockout
    /// and Overdrive by the racers still in, Death Race and Crown by their clock (its length the one their code ends the
    /// race at, the parameter's default here, a host's value in a custom lobby), Quick Play's normal mode and Ghost race
    /// by their laps (no word).</summary>
    [Theory]
    [InlineData("competitive", null, 0)]
    [InlineData("ghost_race", null, 0)]
    [InlineData("knockout", RaceProgress.PlayersLeft, 0)]
    [InlineData("overdrive", RaceProgress.PlayersLeft, 0)]
    [InlineData("death_race", RaceProgress.TimeLeft, 3 * 60 * 60)]
    [InlineData("crown", RaceProgress.TimeLeft, 4 * 60 * 60)]
    public void AnOfficialModeSaysItsProgress(string file, string? kind, int length)
    {
        var compiled = ModeCompiler.Compile(File.ReadAllText(RepositoryFolder.Protocol("protocol", "quickplay", file + ".fzmode")));
        Assert.True(compiled.Succeeded, string.Join("; ", compiled.Errors));
        var progress = ModeTerms.Of(compiled.Mode!).Progress;
        Assert.Equal(kind, progress?.Kind);
        Assert.Equal(length, progress?.LengthSteps ?? 0);
    }

    /// <summary>The progress words: a time or a parameter's value for the clock (a host's value read through), one of
    /// them a file, <c>progress laps</c> as no word, a word of api 0.6.5, and a mode's package holds none of them (the
    /// coordinator's alone).</summary>
    [Fact]
    public void TheProgressWordsAreTheCoordinators()
    {
        static ModePackage Mode(string words) => ModeCompiler.Compile(
            "mode \"P\" { api 0.6.5; }\nparam length \"Race length\" delay 2min..8min step 30s default 4min;\nlaps unlimited;\n" + words) is
            { Succeeded: true } r ? r.Mode! : throw new InvalidOperationException(words);
        Assert.Equal(new ModeProgress(RaceProgress.TimeLeft, 5 * 60 * 60), ModeTerms.Of(Mode("progress time_left 5min;\n")).Progress);
        var byParam = Mode("progress time_left length;\n");
        Assert.Equal(4 * 60 * 60, ModeTerms.Of(byParam).Progress!.LengthSteps);
        Assert.Equal(6 * 60 * 60, ModeTerms.Of(byParam, [6 * 60 * 60]).Progress!.LengthSteps);
        Assert.Equal(new ModeProgress(RaceProgress.ScoreLeader), ModeTerms.Of(Mode("progress score_leader;\n")).Progress);
        Assert.Equal(new ModeProgress(RaceProgress.PlayersLeft), ModeTerms.Of(Mode("progress players_left;\n")).Progress);
        Assert.Null(ModeTerms.Of(Mode("progress laps;\n")).Progress);
        Assert.Null(ModeTerms.Of(Mode("")).Progress);
        Assert.Contains("one of them", string.Join(" ", ModeCompiler.Compile(
            "mode \"P\" { api 0.6.5; }\nprogress players_left;\nprogress score_leader;\n").Errors), StringComparison.Ordinal);
        Assert.Equal(Mode("").Setups.Select(w => w.Id), Mode("progress players_left;\n").Setups.Select(w => w.Id));
        Assert.False(ModeCompiler.Compile("mode \"P\" { api 1; }\nprogress players_left;\n").Succeeded);   // (a word of 0.6.5)
    }

    /// <summary>The vote panel's rules on a card (<see cref="VoteCard.Terms"/>, <see cref="VoteCard.Pack"/>,
    /// <see cref="VoteCard.Moved"/>): a normal card races Quick Play's own rules, so nothing moved, with its laps on
    /// its course and the race's seats; Knockout's card names what it changes against them (its laps unlimited, no
    /// finish limit), its CPUs, mines and stats being Quick Play's; every card has its mode's line; a reader from
    /// before passes over the members, and an older card reads as none.</summary>
    [Fact]
    public void ACardSaysItsRulesAndWhichAreNotQuickPlays()
    {
        var rotation = Official();
        var normal = rotation.Normal;
        var sonic = CourseTable.Courses.First(c => c.Track == "Sonic Oval").Course;
        var card = normal.Card(sonic, spicy: false, 3, 30, normal, 30);
        Assert.Equal(normal.Package.About, card.About);
        Assert.Null(card.Badge);
        Assert.Equal("GX Unleashed", card.Pack);
        Assert.Empty(card.Moved!);
        var terms = card.Terms!;
        Assert.Equal((8, 30, (int)CpuFillMode.Vote, 200, 90, 3, 0), (terms["laps"], terms["racers"], terms["cpu-fill"],
            terms["mine-regen"], terms["finish-limit"], terms["cpu-level"], terms["boost-start"]));
        Assert.Equal((100, 100, 0), (terms["machine-setting"], terms[LobbyRules.SettingHighKey], terms["mixed-packs"]));
        Assert.False(terms.ContainsKey("course-select"));

        var random = normal.Card(CourseVote.RandomCourse, spicy: false, 3, 30, normal, 30);
        Assert.Equal((ModeTerms.LapsByCourse, 0), (random.Terms!["laps"], random.Moved!.Count));

        var knockout = rotation.Spicy.Single(s => s.Mode.File == "knockout.fzmode").Mode;
        var spicy = knockout.Card(sonic, spicy: true, 3, 30, normal, 30);
        Assert.Equal(("KNOCKOUT", knockout.Package.About, "GX Unleashed"), (spicy.Badge, spicy.About, spicy.Pack));
        Assert.Equal((0, 0), (spicy.Terms!["laps"], spicy.Terms["finish-limit"]));
        Assert.Equal(["finish-limit", "laps"], spicy.Moved!.Order(StringComparer.Ordinal));
        Assert.Equal(["finish-limit", "laps", "racers"], knockout.Card(sonic, spicy: true, 3, 12, normal, 30).Moved!.Order(StringComparer.Ordinal));

        var stock = new RotationMode(normal.File, normal.Package, normal.Hash,
            [.. normal.Package.Params.Select(p => p.Name == "pack" ? p.Choices.ToList().IndexOf("stock") : p.Name == "mines_back" ? p.Most : p.Default)]);
        var other = stock.Card(sonic, spicy: false, 3, 30, normal, 30);
        Assert.Equal(("", 0), (other.Pack, other.Terms!["mine-regen"]));
        Assert.Equal(["mine-regen", VoteCard.PackKey], other.Moved!.Order(StringComparer.Ordinal));
        Assert.Null(normal.Card(sonic, spicy: false, 3, 30, null, 30).Moved);

        var text = ControlProtocol.Encode(new CourseVote("m1", [sonic], 10_000, [spicy]));
        Assert.Contains("\"terms\":{", text, StringComparison.Ordinal);
        Assert.Contains("\"moved\":[", text, StringComparison.Ordinal);
        var back = Assert.IsType<CourseVote>(ControlProtocol.DecodeServer(text)).Cards![0];
        Assert.Equal((spicy.Pack, spicy.Terms!.Count, spicy.Moved!.Count), (back.Pack, back.Terms!.Count, back.Moved!.Count));
        var older = Assert.IsType<CourseVote>(ControlProtocol.DecodeServer(
            "{\"type\":\"courseVote\",\"matchId\":\"m1\",\"options\":[8],\"durationMs\":1,\"cards\":[{\"mode\":\"Quick Play\",\"laps\":3}]}")).Cards![0];
        Assert.Equal(((IReadOnlyDictionary<string, int>?)null, (string?)null, (IReadOnlyList<string>?)null), (older.Terms, older.Pack, older.Moved));
    }

    /// <summary>A race's CPUs (<see cref="ModeTerms.CpuFillOn"/>): a mode's never or always stands; where its players
    /// vote, the lobby's own rule decides, and the card and Quick Play's named mode say so, a normal card with nothing
    /// moved on any rule of the server's.</summary>
    [Fact]
    public void TheCpusAreTheModesUnlessItLetsPlayersVoteThenTheLobbys()
    {
        var rotation = Official();
        var normal = rotation.Normal;
        Assert.Equal(CpuFillMode.Vote, normal.Terms.CpuFill);
        foreach (var lobby in Enum.GetValues<CpuFillMode>())
        {
            Assert.Equal(lobby, normal.Terms.CpuFillOn(lobby));
            Assert.Equal((int)lobby, normal.NamedOn(lobby).Terms!["cpu-fill"]);
            var card = normal.Card(8, spicy: false, 3, 30, normal, 30, lobby, lobby);
            Assert.Equal(((int)lobby, 0), (card.Terms!["cpu-fill"], card.Moved!.Count));
        }
        var never = new ModeTerms { CpusAllowed = false };
        var always = new ModeTerms { CpusAllowed = true, CpusAlways = true };
        Assert.All(Enum.GetValues<CpuFillMode>(), lobby =>
            Assert.Equal((CpuFillMode.Never, CpuFillMode.Always), (never.CpuFillOn(lobby), always.CpuFillOn(lobby))));
        // a custom lobby of the normal mode (its own rule the mode's vote) against a server whose rule is always
        Assert.Equal(["cpu-fill"], normal.Card(8, spicy: false, 3, 30, normal, 30, CpuFillMode.Vote, CpuFillMode.Always).Moved);
    }

    [Fact]
    public void AModeTravelsInTheMessagesAndAnOlderEndReadsNone()
    {
        var spicy = Rotation().Spicy[0].Mode;
        var setup = new RaceSetup(8, 0, [], 1, 2, Mode: spicy.Start());
        var start = ControlProtocol.Encode(new MatchStart("m1", new RelayEndpoint("r", "h", 1), "t", 0, setup));
        Assert.Contains("\"mode\":{\"package\":", start, StringComparison.Ordinal);
        var back = Assert.IsType<MatchStart>(ControlProtocol.DecodeServer(start));
        Assert.Equal(spicy.Hash, back.Setup.Mode!.Hash);
        Assert.DoesNotContain("\"mode\"", ControlProtocol.Encode(new MatchStart("m1", new RelayEndpoint("r", "h", 1), "t", 0,
            new RaceSetup(8, 3, [], 1, 2))), StringComparison.Ordinal);

        var vote = ControlProtocol.Encode(new CourseVote("m1", [8, CourseVote.RandomCourse], 10_000,
            [spicy.Card(8, spicy: true), new VoteCard("Quick Play", null)]));
        Assert.Contains("\"cards\":[{\"mode\":\"Overdrive\",\"laps\":0,\"badge\":\"OVERDRIVE\"", vote, StringComparison.Ordinal);
        Assert.Equal("OVERDRIVE", Assert.IsType<CourseVote>(ControlProtocol.DecodeServer(vote)).Cards![0].Badge);
        Assert.DoesNotContain("cards", ControlProtocol.Encode(new CourseVote("m1", [8], 10_000)), StringComparison.Ordinal);

        Assert.Contains("\"modes\":1", ControlProtocol.Encode(new Hello("p", ControlProtocol.Version, Modes: 1)), StringComparison.Ordinal);
        Assert.DoesNotContain("modes", ControlProtocol.Encode(new Hello("p", ControlProtocol.Version)), StringComparison.Ordinal);
        Assert.Equal(0, Assert.IsType<Hello>(ControlProtocol.DecodeClient($$"""{"type":"hello","name":"p","version":{{ControlProtocol.Version}}}""")).Modes);
    }
    /// <summary>A custom lobby's official modes, in the host's order: Quick Play's normal mode, then the others; no solo
    /// mode. The lobby's names carry each one's settings on their defaults.</summary>
    [Fact]
    public void TheOfficialLobbyModesComeInTheHostsOrder()
    {
        var modes = Official().LobbyModes;
        Assert.Equal(["Quick Play", "Knockout", "Ghost race", "Overdrive", "Death Race", "Crown", "Timed race", "Fast lap"],
            modes.Select(m => m.Package.Name));
        Assert.All(modes, m => Assert.Equal("GX Unleashed", m.Terms.Pack));
        Assert.Equal(Official().Normal.Hash, modes[0].Hash);   // (the rotation's own file)
        Assert.All(modes, m => Assert.False(m.Terms.Solo));
        var ghost = modes[2].Named();
        Assert.Equal(modes[2].Hash, ghost.Hash);
        Assert.Equal(ghost.Params!.Select(p => p.Default), ghost.Values!);
        Assert.Null(modes[3].Terms.Courses);                  // Overdrive: any course of the pool
        Assert.Equal(DeathRaceCourses, modes[4].Terms.Courses);   // Death Race: Drift Highway alone
        Assert.Null(modes[5].Terms.Courses);                  // Crown: any course of the pool
        Assert.All(modes.Skip(6), m => Assert.Equal(3, m.Package.Api));   // the circuit's: the race's values as properties
    }

    /// <summary>Every official lobby mode's stat pack is its parameter, never locked (the owner, 2026-12-11: "All the
    /// stats should be parameters of course and not locked. Quick Play should just set the setting in the parameter for
    /// it to be GX Unleashed"): Stats, a choice of Quick Play's own four, GX Unleashed unless changed, the parameter that
    /// states the pack; on the defaults each races Quick Play's pack, machine setting and mines.</summary>
    [Fact]
    public void EveryLobbyModeHasQuickPlaysStatsParameter()
    {
        var rotation = Official();
        var quickPlays = rotation.Normal.Package.Params.Single(p => p.Label == "Stats");
        Assert.Equal(["GX Unleashed", "F-Zero GX+", "stock", "file"], quickPlays.Choices);
        Assert.Equal(8, rotation.LobbyModes.Count);
        foreach (var m in rotation.LobbyModes)
        {
            var at = m.Package.Params.Select((p, i) => (p, i)).Single(x => x.p.Label == "Stats");
            Assert.Equal((ModeParamKind.Choice, "pack"), (at.p.Kind, at.p.Name));
            Assert.Equal(quickPlays.Choices, at.p.Choices);
            Assert.Equal("GX Unleashed", at.p.Choices[at.p.Default]);
            Assert.Equal(at.i, m.Terms.PackParam);
            Assert.Equal(at.i, m.Named().PackParam);
            Assert.Equal(("GX Unleashed", false), (m.Terms.Pack, m.Terms.PackFromFile));
            var rules = m.Terms.Rules();
            Assert.Equal((200, 100, 100), (rules["mine-regen"], rules["machine-setting"], rules[LobbyRules.SettingHighKey]));
        }
    }

    /// <summary>Quick Play's normal mode declares what a host may change, and on its defaults it is Quick Play's race of
    /// before: the laps by course, CPU level Master, no boost on the first lap, mines back in 200 ms, 90 s to finish, top
    /// speed fixed, GX Unleashed; and three lives, every wreck one. A host's values change it: a number of laps on every
    /// course, stock stats, mines that stay gone.</summary>
    [Fact]
    public void QuickPlaysModeHasItsSettingsAndTheirDefaultsAreQuickPlays()
    {
        var normal = Official().Normal;
        Assert.Equal(["Laps", "CPU level", "Boost from the start", "Mines respawn", "Finish limit", "Machine setting from", "Machine setting to", "Stats", "CPU racers", "Lives", "Side attacks"],
            normal.Package.Params.Select(p => p.Label));
        Assert.Equal((1, 9, 3), (normal.Package.Params[9].Least, normal.Package.Params[9].Most, normal.Package.Params[9].Default));
        var laps = normal.Package.Params[0];
        Assert.Equal(("By course", 100, 100, 99), (laps.Or, laps.Default, laps.Most, laps.Top));
        var sonic = CourseTable.Courses.First(c => c.Track == "Sonic Oval").Course;
        var rules = normal.Terms.Rules();
        Assert.Equal((8, 3, ModeTerms.LapsByCourse), (normal.Laps(sonic), normal.Laps(8), rules["laps"]));
        Assert.Equal((3, 0, 200, 90, 100, 100), (rules["cpu-level"], rules["boost-start"], rules["mine-regen"], rules["finish-limit"],
            rules["machine-setting"], rules[LobbyRules.SettingHighKey]));
        Assert.Equal(("GX Unleashed", (int)CpuFillMode.Vote), (normal.Terms.Pack, rules["cpu-fill"]));
        Assert.Equal(7, normal.Named().PackParam);

        var values = normal.Package.Params.Select(p => p.Default).ToArray();
        values[0] = 5;                                                       // 5 laps everywhere
        values[3] = normal.Package.Params[3].Unset!.Value;                  // mines never respawn
        values[7] = normal.Package.Params[7].Choices.ToList().IndexOf(ModeTerms.StockChoice);
        var hosted = new RotationMode(normal.File, normal.Package, normal.Hash, values);
        Assert.Equal((5, 5), (hosted.Laps(sonic), hosted.Laps(8)));
        Assert.Equal((0, ""), (hosted.Terms.Rules()["mine-regen"], hosted.Terms.Pack));
        values[7] = normal.Package.Params[7].Choices.ToList().IndexOf(ModeTerms.FileChoice);
        Assert.Equal((null, true), (new RotationMode(normal.File, normal.Package, normal.Hash, values).Terms.Pack,
            new RotationMode(normal.File, normal.Package, normal.Hash, values).Terms.PackFromFile));
    }

    /// <summary>The "CPU racers" row is a choice of three, Off, Vote, Always, at the values the switch before it kept
    /// (off 0, on 1): Quick Play's own race is the vote, and a host's Always fills the seats with no vote.</summary>
    [Fact]
    public void QuickPlaysCpuRacersAreOffVoteOrAlways()
    {
        var normal = Official().Normal;
        var row = normal.Package.Params[8];
        Assert.Equal(("CPU racers", ModeParamKind.Choice, 1), (row.Label, row.Kind, row.Default));
        Assert.Equal(["Off", "Vote", "Always"], row.Choices);
        Assert.True(normal.CpuVote);
        var values = normal.Package.Params.Select(p => p.Default).ToArray();
        (CpuFillMode Fill, bool Vote, bool Allowed) With(int value)
        {
            values[8] = value;
            var hosted = new RotationMode(normal.File, normal.Package, normal.Hash, [.. values]);
            return ((CpuFillMode)hosted.Terms.Rules()["cpu-fill"], hosted.CpuVote, hosted.CpusAllowed);
        }
        Assert.Equal((CpuFillMode.Never, false, false), With(0));
        Assert.Equal((CpuFillMode.Vote, true, true), With(1));
        Assert.Equal((CpuFillMode.Always, false, true), With(2));
    }

    [Theory]
    [InlineData("lobby_modes = \"competitive.fzmode\"\nspicy_cards = 0\n[normal]\nmode = \"competitive.fzmode\"", "lobby_modes is a list of mode files")]
    [InlineData("lobby_modes = [\"competitive.fzmode\", \"competitive.fzmode\"]\nspicy_cards = 0\n[normal]\nmode = \"competitive.fzmode\"", "names competitive.fzmode twice")]
    [InlineData("lobby_modes = [\"solo.fzmode\"]\nspicy_cards = 0\n[normal]\nmode = \"competitive.fzmode\"", "no lobby holds it")]
    public void ALobbyListThatDoesNotLoadSaysWhy(string toml, string says)
    {
        var folder = WithFile(toml);
        File.WriteAllText(Path.Combine(folder, "solo.fzmode"), "mode \"Alone\" { api 1; }\nsolo on;\n");
        var error = Assert.Throws<InvalidDataException>(() => QuickPlayRotation.Read(folder));
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    /// <summary>A rotation of eleven cards, <paramref name="spicyCards"/> of them spicy: an option always on the cards for
    /// each of <paramref name="alwaysWords"/> (a0.fzmode, a1.fzmode, ..., whose words they are) and
    /// <paramref name="drawn"/> drawn options at weight 1 (d0.fzmode, ...), mode files of the test's own on the pool.
    /// <paramref name="alwaysKey"/>: what the drawn options say of always (empty: nothing).</summary>
    private QuickPlayRotation WithAlways(int spicyCards, string[] alwaysWords, int drawn, string alwaysKey = "")
    {
        var options = string.Concat(alwaysWords.Select((_, i) => $"[[spicy]]\nmode = \"a{i}.fzmode\"\nalways = true\n"))
            + string.Concat(Enumerable.Range(0, drawn).Select(i => $"[[spicy]]\nmode = \"d{i}.fzmode\"\nweight = 1\n{alwaysKey}"));
        var folder = WithFile($"cards = 11\nspicy_cards = {spicyCards}\nrandom_spicy_chance = 0.5\n[normal]\nmode = \"n.fzmode\"\n{options}");
        WriteAlwaysModes(folder, alwaysWords, drawn);
        return QuickPlayRotation.Read(folder);
    }

    private static void WriteAlwaysModes(string folder, string[] alwaysWords, int drawn)
    {
        File.WriteAllText(Path.Combine(folder, "n.fzmode"), "mode \"N\" { api 1; }\n");
        for (var i = 0; i < alwaysWords.Length; i++)
        {
            File.WriteAllText(Path.Combine(folder, $"a{i}.fzmode"), $"mode \"A{i}\" {{ api 1; badge \"A{i}\"; }}\n{alwaysWords[i]}\n");
        }
        for (var i = 0; i < drawn; i++)
        {
            File.WriteAllText(Path.Combine(folder, $"d{i}.fzmode"), $"mode \"D{i}\" {{ api 1; badge \"D{i}\"; }}\n");
        }
    }

    /// <summary>Two options always on the cards among four spicy cards: over many votes of a lobby's kept bags, every vote
    /// has both, once each, and two more drawn from the other options' bag, which differ from them and from each other;
    /// eleven cards on eleven courses and Random. Each always option goes through its own bag of courses (every course
    /// about as often) and takes every place; the drawn ones take turns. Random's spicy draw never lands on an always
    /// option (it is on the cards anyway), only on the drawn ones.</summary>
    [Fact]
    public void TwoAlwaysOptionsAreOnEveryVoteAndTheOtherTwoAreDrawn()
    {
        var rotation = WithAlways(4, ["", ""], 5);
        Assert.Equal([(true, 0), (true, 0), (false, 1), (false, 1), (false, 1), (false, 1), (false, 1)], rotation.Spicy.Select(s => (s.Always, s.Weight)));
        var (bags, random) = (new RotationBags(), new Random(41));
        var alwaysCourses = new Dictionary<string, List<int>> { ["a0.fzmode"] = [], ["a1.fzmode"] = [] };
        var places = new HashSet<int>();
        var drawnTimes = new Dictionary<string, int>();
        const int votes = 1000;
        for (var round = 0; round < votes; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next, bags).ToList();
            Assert.Equal(12, vote.Count);
            Assert.Equal(CourseVote.RandomCourse, vote[^1].Course);
            Assert.Equal(11, vote.Take(11).Select(o => o.Course).Distinct().Count());
            var spicy = vote.Where(o => o.Spicy).ToList();
            Assert.Equal(4, spicy.Count);
            Assert.All(spicy, o => Assert.Equal(o.Mode.Package.Badge, o.Card.Badge));
            Assert.All(vote.Where(o => !o.Spicy), o => Assert.Null(o.Card.Badge));
            foreach (var file in alwaysCourses.Keys)
            {
                var card = Assert.Single(spicy, o => o.Mode.File == file);
                alwaysCourses[file].Add(card.Course);
                if (file == "a0.fzmode")
                {
                    places.Add(vote.IndexOf(card));
                }
            }
            var others = spicy.Where(o => !alwaysCourses.ContainsKey(o.Mode.File)).ToList();
            Assert.Equal(2, others.Count);
            Assert.All(others, o => Assert.StartsWith("d", o.Mode.File, StringComparison.Ordinal));
            Assert.NotEqual(others[0].Mode.File, others[1].Mode.File);
            foreach (var o in others)
            {
                drawnTimes[o.Mode.File] = drawnTimes.GetValueOrDefault(o.Mode.File) + 1;
            }
        }
        Assert.Equal(Enumerable.Range(0, 11), places.Order());
        // the first takes its bag's next course every vote: every course once a pass; the second passes over a course the
        // first holds that vote, which keeps its place in its bag, so its passes are every course about as often
        foreach (var pass in alwaysCourses["a0.fzmode"].Chunk(CoursePool.Default.Count).Where(c => c.Length == CoursePool.Default.Count))
        {
            Assert.Equal(CoursePool.Default.Order(), pass.Order());
        }
        var second = alwaysCourses["a1.fzmode"].CountBy(c => c).ToDictionary();
        Assert.Equal(CoursePool.Default.Order(), second.Keys.Order());
        Assert.InRange(second.Values.Max() - second.Values.Min(), 0, 2);
        Assert.Equal(["d0.fzmode", "d1.fzmode", "d2.fzmode", "d3.fzmode", "d4.fzmode"], drawnTimes.Keys.Order(StringComparer.Ordinal));
        Assert.All(drawnTimes.Values, n => Assert.InRange(n, 2 * votes / 5 - 10, 2 * votes / 5 + 10));   // the bag: turns
        var draws = Enumerable.Range(0, 4000).Select(_ => rotation.Random(CoursePool.Default, random.Next, bags)).ToList();
        Assert.DoesNotContain(draws, d => d.Mode.File.StartsWith('a'));
        Assert.Equal(["d0.fzmode", "d1.fzmode", "d2.fzmode", "d3.fzmode", "d4.fzmode"], draws.Where(d => d.Spicy).Select(d => d.Mode.File).Distinct().Order(StringComparer.Ordinal));
        Assert.InRange(draws.Count(d => d.Spicy) / (double)draws.Count, 0.45, 0.55);
    }

    /// <summary>An always option with no course left to it (none of its list in the pool, or every one refused by the
    /// vote's holder) is no card that vote, as a drawn spicy option with none: a normal card takes its place, and the
    /// drawn spicy cards stay as many as before (spicy_cards less the always options).</summary>
    [Fact]
    public void AnAlwaysOptionWithNoCourseLeftIsANormalCard()
    {
        var rotation = WithAlways(4, ["courses [\"Lightning: Loop Cross\"];", ""], 5);
        var random = new Random(42);
        var bags = new RotationBags();
        var pool = CoursePool.Default.Where(c => c != 8).ToList();
        static bool NoA1(int course, RotationMode mode) => mode.File != "a1.fzmode";
        for (var round = 0; round < 200; round++)
        {
            foreach (var (vote, missing) in new[] { (rotation.Vote(pool, random.Next, bags), "a0.fzmode"), (rotation.Vote(CoursePool.Default, random.Next, bags, NoA1), "a1.fzmode") })
            {
                Assert.Equal(12, vote.Count);
                Assert.Equal(11, vote.Take(11).Select(o => o.Course).Distinct().Count());
                var spicy = vote.Where(o => o.Spicy).ToList();
                Assert.Equal(3, spicy.Count);
                Assert.DoesNotContain(spicy, o => o.Mode.File == missing);
                Assert.Single(spicy, o => o.Mode.File.StartsWith('a'));
                Assert.Equal(2, spicy.Count(o => o.Mode.File.StartsWith('d')));
            }
            var withIt = rotation.Vote(CoursePool.Default, random.Next, bags);
            Assert.Equal(8, Assert.Single(withIt, o => o.Mode.File == "a0.fzmode").Course);
            Assert.Equal(4, withIt.Count(o => o.Spicy));
        }
    }

    /// <summary><c>always = false</c> is the same as leaving it out: the same draws make the same votes and the same
    /// Random, so a rotation without always options votes as it did before the key.</summary>
    [Fact]
    public void AlwaysFalseIsTheSameAsLeavingItOut()
    {
        var plain = WithAlways(2, [], 3);
        var said = WithAlways(2, [], 3, "always = false\n");
        Assert.All(said.Spicy, s => Assert.False(s.Always));
        var (plainBags, saidBags, a, b) = (new RotationBags(), new RotationBags(), new Random(43), new Random(43));
        for (var round = 0; round < 300; round++)
        {
            Assert.Equal(plain.Vote(CoursePool.Default, a.Next, plainBags), said.Vote(CoursePool.Default, b.Next, saidBags), Same);
            Assert.Equal(plain.Random(CoursePool.Default, a.Next, plainBags), said.Random(CoursePool.Default, b.Next, saidBags), Same);
        }
        static bool Same(QuickPlayOption x, QuickPlayOption y) => (x.Course, x.Mode.File, x.Spicy) == (y.Course, y.Mode.File, y.Spicy);
    }

    [Theory]
    [InlineData(2, "[[spicy]]\nmode = \"a0.fzmode\"\nalways = true\nweight = 2", "[[spicy]] 1 (a0.fzmode): an option always on the cards is in no draw: always = true, or a weight, not both")]
    [InlineData(2, "[[spicy]]\nmode = \"a0.fzmode\"\nalways = \"yes\"", "[[spicy]] 1: always is true or false")]
    [InlineData(2, "[[spicy]]\nmode = \"d0.fzmode\"\nweight = 1\n[[spicy]]\nmode = \"a0.fzmode\"\nalways = true\n[[spicy]]\nmode = \"a1.fzmode\"\nalways = true\n[[spicy]]\nmode = \"a2.fzmode\"\nalways = true",
        "3 [[spicy]] options are always on the cards, more than spicy_cards = 2: [[spicy]] 2 (a0.fzmode), [[spicy]] 3 (a1.fzmode), [[spicy]] 4 (a2.fzmode)")]
    [InlineData(3, "[[spicy]]\nmode = \"a0.fzmode\"\nalways = true\n[[spicy]]\nmode = \"a1.fzmode\"\nalways = true", "spicy_cards is 3, 2 of them always, and no [[spicy]] option without always")]
    [InlineData(3, "[[spicy]]\nmode = \"a0.fzmode\"\nalways = true\n[[spicy]]\nmode = \"a0.fzmode\"\nweight = 1", "[[spicy]] 1: a0.fzmode is always on the cards, and another [[spicy]] option names it too")]
    public void AnAlwaysOptionThatDoesNotLoadSaysWhy(int spicyCards, string options, string says)
    {
        var folder = WithFile($"spicy_cards = {spicyCards}\n[normal]\nmode = \"n.fzmode\"\n{options}");
        WriteAlwaysModes(folder, ["", "", ""], 1);
        var error = Assert.Throws<InvalidDataException>(() => QuickPlayRotation.Read(folder));
        Assert.StartsWith(QuickPlayRotation.FileName, error.Message, StringComparison.Ordinal);
        Assert.Contains(says, error.Message, StringComparison.Ordinal);
    }

    /// <summary>The official modes with Timed race and Fast lap always on the cards (the owner, 2026-12-11: "make them
    /// show on every single vote for spicy ... 2 are fast lap and timed race, and 2 are whatever else"): the official
    /// file with spicy_cards = 4 and the two as always options loads, and every vote of a lobby's kept bags has both
    /// (their badges), two more of the five drawn options, different, eleven courses and Random, also while the last
    /// race's Death Race is refused. Random never lands on the two.</summary>
    [Fact]
    public void TheOfficialModesTakeTimedRaceAndFastLapOnEveryVote()
    {
        var official = RepositoryFolder.Protocol("protocol", "quickplay");
        foreach (var file in Directory.GetFiles(official, "*.fzmode"))
        {
            File.Copy(file, Path.Combine(_folder, Path.GetFileName(file)), overwrite: true);
        }
        var toml = File.ReadAllText(Path.Combine(official, QuickPlayRotation.FileName));
        Assert.Contains("spicy_cards = 1 ", toml, StringComparison.Ordinal);
        File.WriteAllText(Path.Combine(_folder, QuickPlayRotation.FileName), toml.Replace("spicy_cards = 1 ", "spicy_cards = 4 ", StringComparison.Ordinal)
            + "\n[[spicy]]\nmode = \"timed_race.fzmode\"\nalways = true\n\n[[spicy]]\nmode = \"fast_lap.fzmode\"\nalways = true\n");
        var rotation = QuickPlayRotation.Read(_folder);
        Assert.Equal(4, rotation.SpicyCards);
        Assert.Equal(["fast_lap.fzmode", "timed_race.fzmode"], rotation.Spicy.Where(s => s.Always).Select(s => s.Mode.File).Order(StringComparer.Ordinal));
        string[] drawnFiles = ["crown.fzmode", "death_race.fzmode", "ghost_race.fzmode", "knockout.fzmode", "overdrive.fzmode"];
        static bool NotTheLastRace(int course, RotationMode mode) => !(course == 14 && mode.File == "death_race.fzmode");
        var (bags, random, seen) = (new RotationBags(), new Random(44), new HashSet<string>());
        for (var round = 0; round < 2000; round++)
        {
            var vote = rotation.Vote(CoursePool.Default, random.Next, bags, round % 2 == 0 ? null : NotTheLastRace);
            Assert.Equal(12, vote.Count);
            Assert.Equal(11, vote.Take(11).Select(o => o.Course).Distinct().Count());
            var spicy = vote.Where(o => o.Spicy).ToList();
            Assert.Equal(4, spicy.Count);
            Assert.Equal("TIMED", Assert.Single(spicy, o => o.Mode.File == "timed_race.fzmode").Card.Badge);
            Assert.Equal("FAST LAP", Assert.Single(spicy, o => o.Mode.File == "fast_lap.fzmode").Card.Badge);
            var others = spicy.Where(o => drawnFiles.Contains(o.Mode.File)).ToList();
            Assert.Equal(2, others.Count);
            Assert.NotEqual(others[0].Mode.File, others[1].Mode.File);
            seen.UnionWith(others.Select(o => o.Mode.File));
            var drawn = rotation.Random(CoursePool.Default, random.Next, bags);
            Assert.False(drawn.Mode.File is "timed_race.fzmode" or "fast_lap.fzmode");
        }
        Assert.Equal(drawnFiles, seen.Order(StringComparer.Ordinal));
    }
}
