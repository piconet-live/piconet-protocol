// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Text.Json.Serialization;

namespace Online.Protocol;

/// <summary>
/// What a coordinator shows of itself (its status page and GET /api/status, JSON): the players online, the open
/// lobbies, the matches being set up, the races running (with the latest live report) and the relays. Player names, machines and colours only;
/// nothing that joins a race (no tokens). StatPack: the stat pack every race of the server runs on; null: none.
/// PackSetting: the stat pack's name as the server found it set where it runs, at its start (the environment's
/// FZGX_STAT_PACK), empty when none was set; null: a server from before that setting, which does not read it. The
/// deploy tooling asks it before it switches a stack's pack; nothing else reads it. Together: the builds whose players
/// share lobbies and matches on this server; null: none, a lobby holds one build. TogetherSetting: that group's name
/// as the server found it set where it runs, at its start (the environment's FZGX_BUILDS_TOGETHER), empty when none
/// was set; null: a server from before that setting. TogetherFault: why a setting that was found is not in force (the
/// server then runs with builds apart); null: nothing is wrong. TogetherFiles: the group files the server holds
/// beside its program, by name, each with its fingerprint (see <see cref="TogetherFileView"/>); null: a server from
/// before the setting. The deploy tooling reads the four; no launcher does. LineBuilds: the released builds whose
/// launchers name no line (<see cref="Hello.Line"/>), each with the line the server puts them in (the file the
/// server holds beside its program); null: a server from before lines, or one that holds none. LineBuildsFault: why
/// that file is not in force (those builds then race by their build alone); null: nothing is wrong. Motd: the message
/// of the day while the operator has one set, as the notice the coordinator sends at each welcome (the same id, tier,
/// text without the tier's word, and time), so that a launcher on its home screen, which says no hello, shows it
/// too; null: none, or a server from before it (written only when set).
/// PackNone: the server takes the setting FZGX_STAT_PACK=none as no pack, the one way to no pack where a deployment's
/// configuration names one; false: a server from before that word, which would refuse to start on it (the deploy tooling asks).
/// ModeStore: the server's official modes and where it loaded them from (<see cref="ModeStoreView"/>); null: a server
/// from before the mode store, or one with no rotation.
/// Timers: the server's Quick Play clocks (<see cref="StatusTimers"/>), so a screen can say how long a lobby's way to
/// its race takes; null: a server from before them.
/// Broadcast: where this server's Quick Play races are shown live ("twitch.tv/NAME", as <see cref="Welcome.Broadcast"/>):
/// the server is set up for a broadcaster seat; null (not written): it is not.
/// </summary>
public sealed record ServiceStatus(
    string Name, DateTimeOffset Time, int PlayersOnline, IReadOnlyList<LobbyView> Lobbies,
    IReadOnlyList<FormingMatchView> Starting, IReadOnlyList<RaceView> Races, IReadOnlyList<RelayView> Relays,
    StatPackName? StatPack = null, string? PackSetting = null, TogetherView? Together = null, string? TogetherSetting = null,
    string? TogetherFault = null, IReadOnlyList<TogetherFileView>? TogetherFiles = null,
    IReadOnlyList<LineBuildView>? LineBuilds = null, string? LineBuildsFault = null, RecentNotice? Motd = null, bool PackNone = false,
    ModeStoreView? ModeStore = null, StatusTimers? Timers = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Broadcast = null);

/// <summary>The server's Quick Play clocks in milliseconds (<see cref="ServiceStatus.Timers"/>): the course vote, the
/// vote's draw shown (the reveal), the machine choice, the wait for a race's stragglers once half are back (-1: until
/// all are back) and the start countdown at its longest (0: none; the vote alone starts a lobby).</summary>
public sealed record StatusTimers(int VoteMs, int RevealMs, int ChooseMs, int StragglerWaitMs, int StartCountdownMs);

/// <summary>Where a coordinator's official modes (Quick Play's rotation and the files it names) were loaded from, and
/// which it races (<see cref="ServiceStatus.ModeStore"/>). Source: "bucket" (the stack's mode store), "local copy" (the
/// store's last good copy on the coordinator's disk, while the bucket cannot be reached), "image seed" (the image's
/// quickplay folder, while the bucket cannot be reached and no copy is there) or "image" (a server with no store: the
/// folder alone). Fault: why the store is not the bucket's now, in a line (null: nothing is wrong). Modes: the
/// rotation's modes, the normal one first.</summary>
public sealed record ModeStoreView(string Source, string? Fault, IReadOnlyList<ModeView> Modes);

/// <summary>One official mode as the status page shows it: its file in the store, its name, its package's hash, and its
/// part: "normal" (every other card), "spicy" (with its weight in the draw) or "lobby" (a custom lobby's alone).</summary>
public sealed record ModeView(string File, string Name, string Hash, string Role, int? Weight = null);

/// <summary>A released build that names no line, and the line a server puts it in (<see cref="ServiceStatus.LineBuilds"/>):
/// the build with each hash cut to eight characters, its line ("0.5") and what the file calls it ("0.5.1").</summary>
public sealed record LineBuildView(string Build, string Line, string? Label = null);

/// <summary>A group file a server holds (the folder <c>together</c> beside its program): the name a setting would
/// say, and the fingerprint of the group it is. No fingerprint: the file is no group (it names fewer than two
/// builds, or something that is no build), and a setting that named it would not be in force.</summary>
public sealed record TogetherFileView(string Name, string? Fingerprint = null);

/// <summary>The builds that race together on a server: the group's name, its builds in its file's order (each hash
/// cut to eight characters; Label: what the file calls the build, "0.2.0"), and the fingerprint of the whole texts.</summary>
public sealed record TogetherView(string Name, IReadOnlyList<TogetherBuildView> Builds, string Fingerprint);

public sealed record TogetherBuildView(string Build, string? Label = null);

/// <summary>The players of one build in a lobby that holds several (<see cref="LobbyView.Builds"/>).</summary>
public sealed record LobbyBuildView(string Build, int Players);

/// <summary>A racer as shown: the name the game shows, the machine (the game's id) and colour ("#RRGGBB", null for a
/// CPU's stock colour); a lobby's player also their tag (<see cref="PlayerTags"/>; a reader from before passes over it)
/// and their garage-built machine (<see cref="PlayerInfo.Custom"/>; null: Machine; a reader from before passes over it).
/// Avatar: the picture the player chose to stand for them (<see cref="Hello.Avatar"/>), by name (64 hex digits): a game
/// connected to the lobby link fetches it as an emblem's picture (<see cref="AskEmblems"/>); null: none chosen (a race's
/// CPU never has one), or a server from before it.</summary>
public sealed record RacerView(string Name, int Machine, string? Color, string? Tag = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CustomMachine? Custom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Avatar = null);

/// <summary>A lobby: its players, racing or waiting. Stage: forming, starting, choosing or racing (RaceId: its race).
/// Build: the game build its players share (<see cref="Hello.Build"/>), each hash cut to eight characters; null: none
/// named. In a lobby of the builds that race together it is the group's first build, whoever is in the lobby, and
/// Builds says how many of its players have which build while they have more than one; null: they all have one.
/// Line: the release line the lobby is kept under (<see cref="Hello.Line"/>), whatever its players' builds; Build is
/// then null and Builds says the builds. Null: a lobby of one build (or group), as before lines.
/// StartsInMs: while the lobby's start countdown runs, the milliseconds until it runs out and the match begins (a
/// joiner can only bring it nearer, a start vote of more than half sooner); null: none runs (or a server from before).
/// VotingMinimum: the players the lobby needs before its start vote opens and its countdown runs; null: a server from
/// before.
/// Relay: the relay (<see cref="RelayView.Id"/>) of the lobby's race while it races, or of its match once that match's
/// relay is chosen (by its players' measures, at its vote's end); a game measures its own round trip to it at the
/// endpoint of that id in <see cref="LobbyList.Relays"/>, which only a welcomed game gets, over the lobby link. Null:
/// the lobby has none now (forming, its match still measuring), or a server from before. The next race's relay is
/// chosen again, by who is in it.
/// Number: the lobby's number, which the server gives it when it is made and it keeps for its whole life, the same
/// for every player (players say "lobby 3"): the lowest number no other open lobby of its kind holds, 1 first (Quick
/// Play's lobbies one series, custom lobbies another, <see cref="LobbySummary.Number"/>); free again only once the lobby
/// is removed. Null: a server from before, and a reader then numbers lobbies itself.</summary>
public sealed record LobbyView(string Id, IReadOnlyList<RacerView> Players, int Capacity, bool VotingOpen, int StartVotes,
    string Stage = "forming", string? RaceId = null, int Racing = 0, string? Build = null,
    IReadOnlyList<LobbyBuildView>? Builds = null, string? Line = null, int? StartsInMs = null, int? VotingMinimum = null,
    string? Relay = null, int? Number = null);

/// <summary>A match between its lobby and its race. Stage: "picking a relay" (the players measure the relays),
/// "vote" (the lobby's step named Vote), "vote's end" (its draw shown), "choosing machines". LobbyId: the lobby it is
/// of (<see cref="LobbyView.Id"/>); EndsInMs: the milliseconds until its stage's clock runs out (the vote, the draw
/// shown, the machine choice: an upper bound, a choice ends early once everyone has chosen); null: its stage has no
/// clock (picking a relay, starting the race server), or a server from before.</summary>
public sealed record FormingMatchView(string Id, int Players, string Stage, string? LobbyId = null, int? EndsInMs = null);

/// <summary>A race running. Mode: the mode it races (its name, "Knockout"); Badge: the mode's badge where it has one
/// (a spicy mode's, "KNOCKOUT"); Pack: the stat pack it races on, by name ("GX Unleashed"). Each null: none (the race
/// of before modes, no badge, no pack), or a server from before.
/// EndsInMs: about how long, in ms from the status's <see cref="ServiceStatus.Time"/>, until the race is over as the
/// game ends it (its last racer finished or out, or its finish limit run out after the first finish); the results
/// screens and the lobby's own waits come after it (<see cref="ServiceStatus.Timers"/>). An estimate from the race's
/// latest live report (<see cref="Live"/>, at most 10 s old) and the server's clock: each racer still racing finishes
/// after its laps left at its own mean lap so far (the current lap's time counted off), and the race ends at the last
/// of those, or, with a finish limit, no later than the limit after the first finish (once a racer has finished, the
/// limit counts from that finish's race time: the one exact part). 0: every racer is finished or out. Null when it
/// cannot be worked out honestly: no live report, a racer still racing without a whole lap and no finish yet to count
/// the limit from, laps unlimited, or a mode that ends its race otherwise (<c>end_race</c> in its code, a clock limit,
/// <c>race_waits everyone</c>: Knockout, Overdrive, Death Race and Crown today; Quick Play's normal mode and Ghost race
/// end by their laps); and from a server from before.
/// Progress: the race's progress as its mode says it (<see cref="ModeTerms.Progress"/>: <c>progress time_left</c>,
/// <c>progress players_left</c>, <c>progress score_leader</c>), worked out from the latest live report; null: its laps
/// (no mode, a mode that says laps or nothing), a value the report cannot give (no report, one too old, no racer
/// still racing to read the clock from, no leader placed and scored), or a server from before: a page then shows the
/// laps, the leader's lap of <see cref="Laps"/>.
/// CpuMachines: the machines of the race's CPU seats (the game's ids), in seat order, the seats after
/// <see cref="Players"/>' (a CPU racer's name is its machine's pilot's); null: none, or a server from before.
/// Leader: the display name of the player who leads the race by the live report's places (the racer not out placed
/// least, <see cref="RacerLive.Place"/> above 0), so a page names them where the public status lists no race's
/// <see cref="Players"/>; null: a CPU leads (named by its machine, <see cref="CpuMachines"/>), no live report or nobody
/// placed, or a server from before.</summary>
public sealed record RaceView(
    string Id, string Relay, string Region, int Course, string CourseName, int Laps, IReadOnlyList<RacerView> Players,
    int CpuRacers, DateTimeOffset Started, RaceSnapshot? Live = null, string? Mode = null, string? Badge = null,
    string? Pack = null, int? EndsInMs = null, RaceProgress? Progress = null, IReadOnlyList<int>? CpuMachines = null,
    string? Leader = null);

/// <summary>A race's progress as its mode says it (<see cref="RaceView.Progress"/>), each value from the race's latest
/// live report; a kind's values are all there, the others null. Kind <see cref="TimeLeft"/>: LeftMs, the time left at
/// the status's <see cref="ServiceStatus.Time"/> on the mode's clock of LengthMs from GO (the race's clock: the racers
/// still racing, their race time; the race may end sooner, by the mode's code). <see cref="PlayersLeft"/>: Left, the
/// racers still in (racing or finished), and Out, those out (knocked out, retired or cut). <see cref="ScoreLeader"/>:
/// LeaderSeat, the seat the mode places first (<see cref="RacerLive.Place"/> 1), Leader its player's name (null: a CPU,
/// named by its machine, <see cref="RaceView.CpuMachines"/>), Score its score, ScoreKind and ScoreLabel the report's
/// (<see cref="RaceSnapshot.ScoreKind"/>, <see cref="RaceSnapshot.ScoreLabel"/>). A kind a reader does not know: it
/// shows the laps.</summary>
public sealed record RaceProgress(string Kind, int? LeftMs = null, int? LengthMs = null, int? Left = null, int? Out = null,
    int? LeaderSeat = null, string? Leader = null, float? Score = null, string? ScoreKind = null, string? ScoreLabel = null)
{
    /// <summary>The time left on the mode's clock (<c>progress time_left</c>).</summary>
    public const string TimeLeft = "time_left";

    /// <summary>The racers still in and those out (<c>progress players_left</c>).</summary>
    public const string PlayersLeft = "players_left";

    /// <summary>The leader by the mode's places and their score (<c>progress score_leader</c>).</summary>
    public const string ScoreLeader = "score_leader";
}

/// <summary>A relay: its id, region, its load (null when it does not report one, or is not running) and the races it
/// takes at once (null: no limit). For a relay the coordinator starts and stops itself also: State
/// (stopped, starting, running, stopping; null for any other relay, which is listed while it is connected), its
/// public address (null: none allocated), its Machine size, IdleUntil (when it is stopped if nothing uses it),
/// AddressUntil (when its address is released if it stays stopped) and Error (set while its last start failed).
/// No relay's endpoint for a game's measure is here (an unmanaged relay may be someone's home connection): a welcomed
/// game has them over the lobby link, <see cref="LobbyList.Relays"/>.</summary>
public sealed record RelayView(string Id, string Region, int? Races, int? Players, int? MaxRaces = null, string? State = null,
    string? Address = null, string? Size = null, DateTimeOffset? IdleUntil = null, DateTimeOffset? AddressUntil = null,
    string? Error = null);
