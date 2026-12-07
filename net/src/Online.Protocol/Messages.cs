// SPDX-License-Identifier: MPL-2.0
// This Source Code Form is subject to the terms of the Mozilla Public License, v. 2.0. If a copy of the MPL was not
// distributed with this file, You can obtain one at https://mozilla.org/MPL/2.0/.
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Online.Protocol;

/// <summary>The launcher-coordinator protocol: JSON messages over a WebSocket, each with a "type" field.</summary>
public static class ControlProtocol
{
    /// <summary>Bumped when a message changes incompatibly; the coordinator refuses other versions.</summary>
    public const int Version = 3;   // 2: server rules, machine settings, the course vote; 3: lasting lobbies, the live
                                    // race, stock colours, the machine choice

    /// <summary>The WebSocket path on the coordinator.</summary>
    public const string Path = "/ws";

    /// <summary>How often each side of a WebSocket pings, well inside a proxy's idle limit (Fly's is about 60 s).</summary>
    public static readonly TimeSpan KeepAlive = TimeSpan.FromSeconds(20);

    /// <summary>The channel every connected player reads.</summary>
    public const string GlobalChannel = "global";

    /// <summary>The channel of the lobby the sender is in.</summary>
    public const string LobbyChannel = "lobby";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    };

    public static string Encode(ClientMessage message) => JsonSerializer.Serialize(message, Json);

    public static string Encode(ServerMessage message) => JsonSerializer.Serialize(message, Json);

    public static ClientMessage? DecodeClient(string text) => JsonSerializer.Deserialize<ClientMessage>(text, Json);

    public static ServerMessage? DecodeServer(string text) => JsonSerializer.Deserialize<ServerMessage>(text, Json);
}

/// <summary>A machine colour, chosen freely by the player.</summary>
public sealed record Rgb(byte R, byte G, byte B)
{
    /// <summary>The colour as "#RRGGBB", the one text form the launcher and the server show and read.</summary>
    public static string Hex(Rgb color)
    {
        ArgumentNullException.ThrowIfNull(color);
        return string.Create(System.Globalization.CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
    }

    /// <summary>A colour typed as "#RRGGBB" or "RRGGBB" (spaces around allowed; also "#RGB"), or null: six
    /// hexadecimal digits and nothing between them.</summary>
    public static Rgb? Parse(string? text)
    {
        var h = (text ?? "").Trim().TrimStart('#');
        if (h.Length == 3)
        {
            h = string.Concat(h.Select(c => $"{c}{c}"));
        }
        if (h.Length != 6 || !h.All(char.IsAsciiHexDigit))
        {
            return null;
        }
        var rgb = Convert.FromHexString(h);   // every character is a digit, so this takes it
        return new Rgb(rgb[0], rgb[1], rgb[2]);
    }
}

/// <summary>A lobby member (Watching: they watch the lobby's races instead of racing, <see cref="WatchRace"/>; a
/// launcher from before it passes over it): StockColor as in <see cref="EnterQuickPlay"/>; Racing: in the lobby's race now (otherwise
/// waiting for the next); Chosen: while the lobby is choosing machines, this player has chosen theirs. Tag: the
/// player's tag (<see cref="PlayerTags"/>), shown after the name; a launcher from before tags passes over it.
/// Custom: the garage-built machine the player races in place of Machine (<see cref="CustomMachine"/>, as their
/// <see cref="SeatSetup.Custom"/> will carry it), so the other members see it; null: Machine. A launcher from before
/// it passes over it. Team: the team the player chose or the host gave them (0 to 29; shown as "Team 1" on); null:
/// none yet, or a lobby without teams (<see cref="LobbyRules.TeamsKey"/>): the race gives them one. NextRace: while
/// the lobby's match is starting or choosing machines, this member is not of it (they joined meanwhile, measured too
/// slow for its relay, or their launcher does not run its rules): they have no vote and no machine to choose and race
/// the lobby's next race. A launcher from before it passes over it. Avatar: the picture the player stands for
/// themselves with (<see cref="Hello.Avatar"/>), by name; the game fetches it as an emblem's picture
/// (<see cref="AskEmblems"/>). Null: none chosen, or a server from before it; a launcher from before it passes over it.</summary>
public sealed record PlayerInfo(string Id, string Name, int Machine, Rgb Color, int? StockColor = null, bool Racing = false,
    bool Chosen = false, string? Tag = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Watching = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pack = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CustomMachine? Custom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Team = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NextRace = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EmblemSlot>? Emblems = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Avatar = null);

/// <summary>A relay the players measure. An empty host means the coordinator's own host.</summary>
public sealed record RelayEndpoint(string Id, string Host, int Port);

/// <summary>A player's measured round trip to one relay; null when it did not answer.</summary>
public sealed record RelayRtt(string RelayId, double? RttMs);

/// <summary>One seat of the race. Player seats have a player id; the others are CPU racers. Setting: the machine's
/// acceleration / top speed setting, 0 (acceleration) to 100 (top speed); 50 is the machine as it comes (CPUs).
/// StockColor 0-3: the machine in that stock colour (the game's own textures); otherwise Color painted on it; CPUs
/// neither (as the game loads them).
/// Custom: a garage-built machine the seat races in place of Machine (<see cref="CustomMachine"/>); null: Machine.
/// Pack: a pack of the seat's own (handbook/stat-pack-constants.md, "A pack a seat"): 0 the disc's own stats and
/// constants, k the race's <see cref="RaceSetup.Packs"/>[k - 1]; null: the race's <see cref="RaceSetup.Stats"/>.
/// Trail: the seat's boost trail colours (<see cref="BoostTrail"/>); null: the machine's own.
/// Emblem: the player's emblem (<see cref="Emblems"/>), the base64 of the game's 64 x 64 RGB5A3 picture; null: none.</summary>
public sealed record SeatSetup(int Seat, string? PlayerId, string Name, int Machine, Rgb? Color, int Setting = 50,
    int? StockColor = null, CustomMachine? Custom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Pack = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BoostTrail? Trail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Emblem = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EmblemSlot>? Emblems = null)
{
    public bool Cpu => PlayerId is null;
}

/// <summary>Everything every player's game needs to set up the same race. Stats: the race's stat pack (changed words
/// of the game's car data, handbook/stat-packs.md), which every game lays over its own before the race;
/// without one the race runs on the disc's car data. A game from before stat packs does not know the member.
/// Packs: the packs a seat may race in place of Stats (<see cref="SeatSetup.Pack"/>), at most
/// <see cref="MostSeatPacks"/>; null with no seat on a pack of its own, the race of before.
/// Grid: the start grid, the seats in their starting order, pole first: every seat of the race once (the coordinator's
/// rule, Online.Server StartGrid: the players ahead of the CPUs, in reverse of the lobby's last finish). Null: the
/// game's own grid (the CPUs ahead of seat 0, which starts last), every race before 0.4.0 and every replay of one.
/// Mode: the race's game mode (formats.md section 9: the package, its hash, its api and its parameters' values), which
/// every game runs and the replay's header keeps (version 9); sent only to games whose launcher said it runs that
/// api (<see cref="Hello.Modes"/>). Null: no mode, the race of before.
/// RollingLines: a mode's rolling start runs up to the grid on the racing lines (the game's race block +116: the pack
/// starts behind its grid spots, each seat on one of the course's four CPU lines by its grid place, and reaches them
/// at GO). A coordinator says it only when every racer's game said it has that start (<see cref="Hello.RollingLines"/>),
/// so every game of a race reads the same; a game from before it reads no such member and races the start of before,
/// as does a game given none. Written only when true.</summary>
public sealed record RaceSetup(
    int Course, int Laps, IReadOnlyList<SeatSetup> Seats, uint ShuffleSeed, uint CpuSeed, RaceRules? Rules = null,
    StatPackWire? Stats = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StatPackWire>? Packs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<int>? Grid = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ModeStart? Mode = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RollingLines = false)
{
    /// <summary>The most packs a race's seats may race beside its own (the game's MAX_SEAT_PACKS).</summary>
    public const int MostSeatPacks = 4;
}

// RaceRules, the race's rules the games apply, is generated from protocol/rules.toml (protocol/generated/
// HostRules.g.cs).

[JsonConverter(typeof(JsonStringEnumConverter<CpuFillMode>))]
public enum CpuFillMode
{
    /// <summary>The lobby votes (more than half: CPUs fill the empty seats). A mode's <c>cpus on</c>.</summary>
    Vote,

    /// <summary>CPUs fill the empty seats of every race, with no vote. A mode's <c>cpus always</c>.</summary>
    Always,

    /// <summary>No CPUs and no vote. A mode's <c>cpus off</c>, or the word left out.</summary>
    Never,
}

[JsonConverter(typeof(JsonStringEnumConverter<CourseSelectMode>))]
public enum CourseSelectMode
{
    /// <summary>When the match forms: five random courses from the pool and "Random course"; a draw weighted by the
    /// votes picks the course.</summary>
    Vote,
    Random,

    /// <summary>The host's course.</summary>
    Fixed,
}

/// <summary>A server's rules, as the launcher shows them and keeps to (allowed machines, the machine setting).
/// MachineSetting: the range each racer's own setting is brought into (one value: fixed; 0-100: each player's own);
/// AllowedMachines: the machine ids racers may take. LatencyLimitMs: the lobby's latency limit
/// (<see cref="HostRules.LatencyLimit"/>), the round trip to the race's relay above which a player watches the race
/// instead of racing it; the coordinator applies it, the launcher only shows it. A server from before the member
/// sends none: Quick Play's 250 (it applied its own, 150 unless its operator set another).</summary>
public sealed record ServerRules(
    int Laps, int Racers, CpuFillMode CpuFill, CourseSelectMode CourseSelect, int? FixedCourse,
    IReadOnlyList<int> AllowedMachines, SettingRange MachineSetting, RaceRules Race,
    int LatencyLimitMs = ServerRules.QuickPlayLatencyLimitMs)
{
    /// <summary>Quick Play's latency limit (<see cref="HostRules.LatencyLimit"/>'s default; a constant for the
    /// member's default).</summary>
    public const int QuickPlayLatencyLimitMs = 250;
}

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Hello), "hello")]
[JsonDerivedType(typeof(EnterQuickPlay), "queue")]
[JsonDerivedType(typeof(LeaveQuickPlay), "leaveQueue")]
[JsonDerivedType(typeof(SendChat), "chat")]
[JsonDerivedType(typeof(VoteStart), "voteStart")]
[JsonDerivedType(typeof(VoteCpuFill), "voteCpuFill")]
[JsonDerivedType(typeof(RelayLatency), "relayLatency")]
[JsonDerivedType(typeof(VoteCourse), "voteCourse")]
[JsonDerivedType(typeof(MachineChoice), "machineChoice")]
[JsonDerivedType(typeof(RaceOver), "raceOver")]
[JsonDerivedType(typeof(RaceReport), "raceReport")]
[JsonDerivedType(typeof(SetName), "name")]
[JsonDerivedType(typeof(LinkPong), "pong")]
[JsonDerivedType(typeof(WatchRace), "watch")]
[JsonDerivedType(typeof(PreviewRace), "preview")]
[JsonDerivedType(typeof(BrowseLobbies), "browseLobbies")]
[JsonDerivedType(typeof(CreateLobby), "createLobby")]
[JsonDerivedType(typeof(JoinLobby), "joinLobby")]
[JsonDerivedType(typeof(SetLobbyRules), "setLobbyRules")]
[JsonDerivedType(typeof(KickPlayer), "kick")]
[JsonDerivedType(typeof(ChooseTeam), "chooseTeam")]
[JsonDerivedType(typeof(StartLobbyRace), "startLobbyRace")]
[JsonDerivedType(typeof(LeaveLobby), "leaveLobby")]
[JsonDerivedType(typeof(EmblemUpload), "emblemPicture")]
[JsonDerivedType(typeof(AskEmblems), "emblemAsk")]
[JsonDerivedType(typeof(EmblemReport), "emblemReport")]
[JsonDerivedType(typeof(SetAvatar), "avatar")]
public abstract record ClientMessage;

/// <summary>The first message: the player's display name and protocol version. A server has no password (a custom
/// lobby may: <see cref="JoinLobby"/>); a "password" field an older launcher sends is passed over as unknown. Build: what the player's game is made of, as its launcher names it (the recompiled game: the SHA-1 of
/// its online part's image, of its native module and of the game program that runs them, "image/module/runner");
/// the server only compares it. Players are put
/// in a lobby, and so matched, only with players of the same build: two games of different builds do not simulate
/// the same race for certain, and a race of them would desync. A server may be told that certain builds race together
/// (a list its operator fills in once a pair was shown to compute the same race): those share lobbies as one build.
/// Null: a launcher from before the check (the Dolphin fork's); those are matched among themselves. VoteCounts: this launcher shows the course vote's counts while the
/// vote runs, so the server sends them (<see cref="CourseVotes"/>); a launcher from before that message says nothing
/// and is sent none, and a server from before it ignores the field and sends none, which is why the version
/// stays. Debug: a test setting that reaches a race is on in this launcher (its launch file's "debug" part: the
/// game's AI drives, lag is added, a scripted visit and so on). A server refuses such a launcher unless it was
/// started to take them (the official service refuses a game that has a debug setting on; a
/// test server can allow it). It guards against an accident, a tester racing with simulated lag left on, not
/// against a changed program: the server cannot check what a launcher says. Written only when true: a player's
/// hello is the text it was, and a launcher from before the field says nothing, which reads as "none on".
/// StatPacks: this launcher hands a race's stat pack (<see cref="RaceSetup.Stats"/>) to its game. A launcher from
/// before stat packs says nothing and would drop the pack, and its game would race the original stats untold: so a
/// server with a pack sends it, and names it in the lobby, only where every member's launcher said this.
/// Pings: this launcher answers the server's ping and shows the lobby's pings (Pings.cs): a launcher from before
/// them is asked nothing and sent no list. Notices: this launcher keeps the server's notices
/// (<see cref="Online.Protocol.Notices"/>) and takes the last hour's again (<see cref="RecentNotices"/>): a launcher
/// from before them is sent only the notices that come while it is connected, as chat lines.
/// Key: the launcher's secret (<see cref="PlayerTags.NewKey"/>), from which the coordinator works out the player's
/// tag (<see cref="PlayerTags.Derived"/>); none (a launcher of 0.2.x): a random tag for this visit; a key that is
/// not one is refused (bad_message). The coordinator keeps it for the connection only and never logs or sends it.
/// A hello cannot choose a tag: a "tag" field (sent by no released launcher) is passed over as unknown. Players: this launcher keeps the live list of connected
/// players (<see cref="PlayersList"/>, <see cref="PlayersChanged"/>): a launcher from before it is sent neither.
/// Line: the launcher's release line, the first two numbers of its version ("0.5": <see cref="VersionLine"/>). Every
/// build of a line races together (the owner's rule): a server puts players who name a line into the lobbies of that
/// line, whatever their builds, and players who name none by their build as before (a server may know the line of a
/// released build that named none). A claim, as the build is. Written only when set: a launcher with no version
/// (built with none, or a pre-release) names none, and a launcher from before the field says nothing; a server from
/// before it passes over it, which is why the version stays. A text that is no line is refused (bad_line).
/// Modes: the newest game-mode rule set this launcher and its game run (<see cref="ModeWords.Api"/>: the number
/// alone, 1 for 0.6.0, 2 for 0.6.5; 0: none). A server matches a player into a race of a mode only when their
/// launcher said that mode's rule set or a newer one, and tells one that said less to update (the mode's own
/// version, <see cref="ModeLevels.Version"/>) before any match file is sent: a launcher from before modes says
/// nothing, reads as 0, and is never sent a mode it would drop. Written only when set.
/// Rejoins: this game takes a race of its player's back after its program ended (closed or crashed) during it: a
/// server sends such a hello, when its <see cref="Key"/> is the one a seat of a race still running was raced with, the
/// match start of that race again marked <see cref="MatchStart.Rejoin"/>, as an offer, and puts the player back in
/// that race's lobby when they enter Quick Play. A launcher or game from before it says nothing and is sent no such
/// match start (it would start the race as a new one); a server from before it passes over the field. Written only
/// when true.
/// Avatar: the picture the player chose to stand for them in the lobbies and the status (the Quick Play page's faces),
/// by its name, as an emblem slot names one (<see cref="EmblemSlot.Picture"/>: the SHA-256 of the game's 64 x 64
/// picture, 64 lower-case hex digits, <see cref="Emblems.ValidHash"/>). The picture travels as an emblem's does: the
/// server asks for it once when it lacks it (<see cref="EmblemsWanted"/>, answered by <see cref="EmblemUpload"/>) and
/// hands it to any game that asks by name (<see cref="AskEmblems"/>); an emblem report of the player names it too.
/// The server keeps the name for the connection and passes it on (<see cref="PlayerInfo.Avatar"/>,
/// <see cref="RacerView.Avatar"/>); a text that is no picture's name is dropped, as no avatar (the hello is not refused).
/// Null: none chosen (a launcher or game from before it says nothing); a server from before it passes over it.
/// Broadcast: the server's broadcaster key (Piconet TV): the connection asks for a broadcaster seat instead of a
/// player's place (<see cref="BroadcastSeat"/>). The seat is in no lobby's list, takes no place, has no vote and is
/// counted nowhere; the server puts it with the Quick Play lobby worth watching and sends it what a member's game is
/// sent to follow that lobby, and a <see cref="WatchStart"/> for each of its races. A key that is not the server's
/// (or a server that has none) is refused (<see cref="BadBroadcastKey"/>), as is one more seat than the server keeps
/// (<see cref="BroadcastFull"/>); the link is ended. A secret: never logged, never sent on. Written only when set.
/// RollingLines: this game races a mode's rolling start on the racing lines when its race says so
/// (<see cref="RaceSetup.RollingLines"/>). A server writes that word into a race's set-up only when every racer's hello
/// said this, and gives a race with it to no spectator or rejoiner whose hello did not; a launcher or game from before
/// it says nothing, and its races roll as before. Written only when true.</summary>
public sealed record Hello(string Name, int Version, string? Build = null, bool VoteCounts = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Debug = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool StatPacks = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Pings = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Notices = false,
    string? Key = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Players = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Line = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] int Modes = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Rejoins = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Avatar = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Broadcast = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool RollingLines = false) : ClientMessage
{
    /// <summary>The code of the error a hello with a <see cref="Broadcast"/> key is answered with when the key is
    /// not the server's, or the server has none.</summary>
    public const string BadBroadcastKey = "bad_broadcast_key";

    /// <summary>The code of the error a hello with the right <see cref="Broadcast"/> key is answered with when every
    /// broadcaster seat of the server is held.</summary>
    public const string BroadcastFull = "broadcast_full";

    /// <summary>The code of the error a broadcaster seat's message is answered with: the seat only watches (it
    /// queues, votes, chats and renames nothing).</summary>
    public const string BroadcastSeatOnly = "broadcast_seat";

    /// <summary>The longest broadcaster key a server reads.</summary>
    public const int MaxBroadcastKeyLength = 256;

    /// <summary>The longest build name a server takes.</summary>
    public const int MaxBuildLength = 128;

    /// <summary>The code of the error (<see cref="ErrorMessage"/>) a hello with <see cref="Debug"/> is answered with
    /// by a server that takes no such launcher.</summary>
    public const string DebugNotAllowed = "debug_not_allowed";

    /// <summary>The code of the error a hello is answered with when its <see cref="Line"/> is no line
    /// (<see cref="VersionLine.IsLine"/>).</summary>
    public const string BadLine = "bad_line";

    /// <summary>The code of the error a hello with a <see cref="Key"/> is answered with when every tag the server
    /// would work out from that secret for that name is held (a launcher's own connections, thousands of them): a
    /// secret is never given a tag other than its own derived ones.</summary>
    public const string TagsTaken = "tags_taken";
}

/// <summary>Quick Play with this machine and colour, and its setting when the server lets players choose (0-100).
/// StockColor 0-3: one of the machine's four stock colours (0 its default; <paramref name="Color"/> is then that
/// colour's swatch, for the lists); null: <paramref name="Color"/> painted on the machine. Trail: the racer's boost
/// trail colours (<see cref="BoostTrail"/>); null: the machine's own. Emblem: the racer's emblem (<see cref="Emblems"/>);
/// null: none.</summary>
public sealed record EnterQuickPlay(int Machine, Rgb Color, int? Setting = null, int? StockColor = null,
    CustomMachine? Custom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BoostTrail? Trail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Emblem = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EmblemSlot>? Emblems = null) : ClientMessage;

/// <summary>Leave Quick Play: the lobby one is in, as <see cref="LeaveLobby"/>.</summary>
public sealed record LeaveQuickPlay : ClientMessage;

public sealed record SendChat(string Channel, string Text) : ClientMessage;

/// <summary>The player's name, changed while connected (in the hello it goes once): the lobby is sent again with it,
/// and it is the name of their chat and of their seat from the next race on. Refused with bad_name, or
/// rename_too_soon for a second change within a second. Sent only to a server whose welcome says it takes it
/// (<see cref="Welcome.Renames"/>): an older server knows no such message.</summary>
public sealed record SetName(string Name) : ClientMessage;

/// <summary>The player's avatar, changed while connected (in the hello it goes first: <see cref="Hello.Avatar"/>), in a
/// lobby or not: a picture's name, checked as the hello's (a text that is no picture's name is none). Null or empty:
/// none from now on. The server asks for its picture once when it lacks it (<see cref="EmblemsWanted"/>), sends the
/// player's lobby again with it (<see cref="PlayerInfo.Avatar"/>) and shows it in the status from then on
/// (<see cref="RacerView.Avatar"/>; a race running keeps the racers it started with); the same name again changes
/// nothing. Sent only to a server whose welcome says it takes it (<see cref="Welcome.Avatars"/>): a server from before
/// answers a type it does not know with an error (bad_message) and keeps the connection.</summary>
public sealed record SetAvatar([property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Avatar = null) : ClientMessage;

/// <summary>In a lobby of at least the voting minimum: start now with whoever is there.</summary>
public sealed record VoteStart(bool Yes) : ClientMessage;

/// <summary>Fill the empty seats with CPU racers.</summary>
public sealed record VoteCpuFill(bool Yes) : ClientMessage;

/// <summary>The answer to <see cref="MeasureRelays"/>.</summary>
public sealed record RelayLatency(string MatchId, IReadOnlyList<RelayRtt> Results) : ClientMessage;

/// <summary>A vote in the forming match's course vote: the index of one of <see cref="CourseVote"/>'s options (it can
/// be changed until the vote ends).</summary>
public sealed record VoteCourse(string MatchId, int Option) : ClientMessage;

/// <summary>The answer to <see cref="ChooseMachine"/>: the machine to race and its look, as in
/// <see cref="EnterQuickPlay"/> (it can be changed until the choice ends). The player races it from then on. Pack:
/// in a lobby with <see cref="LobbyState.SeatPacks"/>, the fingerprint of the pack the racer's machine races, "" the
/// original stats; null: the lobby's own.</summary>
public sealed record MachineChoice(string MatchId, int Machine, Rgb Color, int? Setting = null, int? StockColor = null,
    CustomMachine? Custom = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pack = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] BoostTrail? Trail = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Emblem = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<EmblemSlot>? Emblems = null)
    : ClientMessage;

/// <summary>The player's game is done with the race (it quit after the results, or the player closed it): the player
/// is back in the lobby. Final: the race as the game last saw it (its last <see cref="RaceSnapshot"/>), from which the
/// coordinator takes the lobby's last finish for the next race's start grid; null: none seen (a launcher from before
/// 0.4.0 sends none).</summary>
public sealed record RaceOver(string MatchId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] RaceSnapshot? Final = null) : ClientMessage;

/// <summary>From a racer asked to (<see cref="MatchStart.ReportLive"/>): the race as its game sees it, a few times a
/// second, for the lobby's waiting players.</summary>
public sealed record RaceReport(string MatchId, RaceSnapshot Snapshot) : ClientMessage;

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type")]
[JsonDerivedType(typeof(Welcome), "welcome")]
[JsonDerivedType(typeof(ErrorMessage), "error")]
[JsonDerivedType(typeof(LobbyState), "lobby")]
[JsonDerivedType(typeof(LeftLobby), "leftLobby")]
[JsonDerivedType(typeof(ChatMessage), "chat")]
[JsonDerivedType(typeof(RecentNotices), "recentNotices")]
[JsonDerivedType(typeof(MeasureRelays), "measureRelays")]
[JsonDerivedType(typeof(MatchStart), "matchStart")]
[JsonDerivedType(typeof(Requeued), "requeued")]
[JsonDerivedType(typeof(QuickPlayEnded), "quickPlayEnded")]
[JsonDerivedType(typeof(CourseVote), "courseVote")]
[JsonDerivedType(typeof(CourseVotes), "courseVotes")]
[JsonDerivedType(typeof(CourseChosen), "courseChosen")]
[JsonDerivedType(typeof(ChooseMachine), "chooseMachine")]
[JsonDerivedType(typeof(LiveRace), "liveRace")]
[JsonDerivedType(typeof(RaceDesynced), "raceDesynced")]
[JsonDerivedType(typeof(LinkPing), "ping")]
[JsonDerivedType(typeof(LobbyPings), "pings")]
[JsonDerivedType(typeof(StatPackValues), "statPack")]
[JsonDerivedType(typeof(PlayersList), "players")]
[JsonDerivedType(typeof(PlayersChanged), "playersChanged")]
[JsonDerivedType(typeof(TagChanged), "tag")]
[JsonDerivedType(typeof(WatchStart), "watchStart")]
[JsonDerivedType(typeof(PreviewStart), "previewStart")]
[JsonDerivedType(typeof(RulesChanged), "rules")]
[JsonDerivedType(typeof(LobbyList), "lobbyList")]
[JsonDerivedType(typeof(EmblemsWanted), "emblemsWanted")]
[JsonDerivedType(typeof(EmblemPicture), "emblemPicture")]
[JsonDerivedType(typeof(EmblemReported), "emblemReported")]
[JsonDerivedType(typeof(BroadcastSeat), "broadcastSeat")]
public abstract record ServerMessage;

/// <summary>The server's stat pack, whole, once after the welcome, to a launcher whose hello said it knows stat
/// packs (<see cref="Hello.StatPacks"/>): for what the launcher shows before a race (its Garage, in a lobby whose
/// state names this pack by its fingerprint). Not what a race runs on: that is the match start's own
/// (<see cref="RaceSetup.Stats"/>). Sent again when the operator changes the pack; <see cref="None"/> when it is set
/// to none (no values: every launcher, released ones too, then shows no pack, as <c>StatPack.FromWire</c> refuses it).</summary>
public sealed record StatPackValues(StatPackWire Pack) : ServerMessage
{
    public static StatPackValues None { get; } = new(new StatPackWire("", "", ""));
}

/// <summary>The hello taken. Tag: the player's tag on this connection (<see cref="PlayerTags"/>): worked out from the
/// hello's <see cref="Hello.Key"/> (the player's own, or for this connection when that name and tag are another
/// connected player's), or random when the hello sent no key. The launcher saves nothing of it. A launcher from
/// before tags passes over it. EmblemReports: the server takes <see cref="EmblemReport"/> (a game sends none to one that
/// does not say so: a server from before answers a type it does not know with an error). Previews: the server takes
/// <see cref="PreviewRace"/> (the same rule). Avatars: the server takes <see cref="SetAvatar"/> (the same rule) and
/// <see cref="Hello.Avatar"/> (which a server from before passes over, silently). Broadcast: the server's Quick Play
/// races are shown live (Piconet TV), and where: the channel's address without its scheme ("twitch.tv/piconet_fz",
/// <see cref="BroadcastChannel"/>); null: no broadcast is set up. Written only when set.</summary>
public sealed record Welcome(string PlayerId, string ServerName, int Version, ServerRules? Rules = null, bool Renames = false,
    string? Tag = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Spectators = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool EmblemReports = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Previews = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Avatars = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Broadcast = null) : ServerMessage;

/// <summary>The server's rules changed while this player is connected (the operator's live rules): the whole rules,
/// as a welcome carries them, to every welcomed launcher, in a lobby or not. They are what the launcher shows and
/// keeps to from now on; a race already running keeps the set-up of its match start, and the next match start
/// carries the new rules. A launcher from before 0.3.0 drops it as an unknown type.</summary>
public sealed record RulesChanged(ServerRules Rules) : ServerMessage;

/// <summary>A refused request, with a short text a launcher can show as it is. Codes: bad_name, bad_version,
/// bad_build, not_ready, already_welcomed (a second hello), machine_not_allowed (queueing or choosing),
/// not_in_lobby, voting_closed, bad_channel, bad_text, rate_limited (the connection, before it is closed),
/// rename_too_soon, bad_message, mode_needs_update (<see cref="ModeLevels.UpdateCode"/>); a custom lobby's: <see cref="CustomLobby"/>'s codes; a chat line the filter refused: <see cref="Chat.ChatRefusal"/>'s codes. Seconds:
/// how long a chat mute lasts still (0: it is over); written only with a value, so a launcher from before it reads
/// the message as it did.</summary>
public sealed record ErrorMessage(string Code, string Message, int? Seconds = null) : ServerMessage;

/// <summary>The lobby the player is in, sent to its members whenever it changes. A lobby lasts from race to race and
/// holds up to <paramref name="Capacity"/> players, racing or waiting for the next race. Stage: forming (gathering,
/// voting to start), starting (a match forming: relays measured, the course vote), choosing (the course decided, the
/// racers choose their machines), racing (<paramref name="Race"/>; players who joined since wait and watch). Nobody
/// joins a lobby while it is starting or choosing. Waiting: what the lobby's race waits for once its machines are
/// chosen (<see cref="WaitingForRelay"/>: its race server is still being started); null: nothing.
/// OtherBuilds: the players in Quick Play with another build of the game (<see cref="Hello.Build"/>), by build: they
/// are in lobbies of their own and are never matched with this lobby's players; the launcher says which part of the
/// game differs. Null: there are none. The builds of one release line (<see cref="Hello.Line"/>) are one entry, which
/// names the line; they are not "other" to each other. The builds a server lets race together count as one build here: they are not
/// "other" to each other, and other lobbies are told of them as one entry, under the first build of the server's list. VotingOpen, StartVotes and CpuFillVotes are of the members present, those
/// whose <see cref="PlayerInfo"/> does not say racing: a member still out in a race the lobby moved on from has no
/// vote until they are back, and more than half of the present start the next race. StatPack: the stat pack every
/// race of this lobby runs on (its name, for a label; null: the original stats, which is also what a lobby of a
/// server with a pack gets while one of its members' launchers does not know stat packs). A launcher from before
/// the member passes over it. SeatPacks: with the server's rule mixed-packs on, the packs a racer may race in place of
/// StatPack, each by its name (a <see cref="MachineChoice.Pack"/> names one by its fingerprint, "" the original
/// stats); null: every racer races StatPack (Quick Play). Each racer's own is <see cref="PlayerInfo.Pack"/>.
/// Custom: a custom lobby (<see cref="CreateLobby"/>), whose host is <paramref name="HostId"/> (the member present
/// longest takes over when the host leaves) and whose rules are <paramref name="Rules"/>, whole; sent again when
/// the host or the rules change. Name: a custom lobby's name; Locked: joining it asks for a password; both sent
/// again when the host renames the lobby or sets or clears its password. Quick Play's lobbies have none of these,
/// and a launcher from before them passes over them. StartsInMs: a Quick Play lobby's start countdown
/// (<see cref="HostRules.StartCountdown"/>), the milliseconds left when the state was sent; the lobby's match begins
/// when it runs out, unless its start vote begins it first. Null: no countdown runs (too few players, a custom lobby,
/// the rule off, or the lobby is past forming); a launcher from before it passes over it. NoCpuVote: the lobby's
/// modes take no CPU vote (none says <c>cpus on</c>: each has no CPUs, or has them always), so there is none; a launcher from before it
/// passes over it. CannotRace: the members (player ids) whose launcher cannot run the lobby's mode
/// (<see cref="Hello.Modes"/>): they stay in the lobby and watch, and are never put in its races; null: none.
/// Number: the lobby's number as the server gives it, the same for every player and kept for the lobby's whole life
/// (<see cref="LobbyView.Number"/>, <see cref="LobbySummary.Number"/>); null: a server from before, and a launcher
/// then numbers the lobby itself. A launcher from before it passes over it.
/// Broadcast: a broadcaster seat (<see cref="BroadcastSeat"/>) is with this lobby now: its races are being shown
/// live (the lobby's recording light); sent again when the seat comes or goes. Written only when true.</summary>
public sealed record LobbyState(
    string LobbyId, IReadOnlyList<PlayerInfo> Players, int Capacity, int VotingMinimum, bool VotingOpen,
    int StartVotes, int CpuFillVotes, string Stage = LobbyState.Forming, LobbyRace? Race = null, string? Waiting = null,
    IReadOnlyList<OtherBuild>? OtherBuilds = null, StatPackName? StatPack = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<StatPackName>? SeatPacks = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Custom = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? HostId = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] LobbyRules? Rules = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Name = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Locked = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? StartsInMs = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NoCpuVote = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? CannotRace = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Number = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Broadcast = false)
    : ServerMessage
{
    /// <summary><see cref="Waiting"/>: the race server (relay) is being started.</summary>
    public const string WaitingForRelay = "relay";

    public const string Forming = "forming";
    public const string Starting = "starting";
    public const string Choosing = "choosing";
    public const string Racing = "racing";
}

/// <summary>Players in Quick Play whose game is another build than the lobby's (<see cref="LobbyState.OtherBuilds"/>):
/// their build as their launchers named it (null: launchers that name none) and how many they are. Line: those
/// players' release line (<see cref="Hello.Line"/>), when they are a line's lobbies: Build is then the build most of
/// them have, for a launcher from before lines, which compares builds only. Written only when set.</summary>
public sealed record OtherBuild(string? Build, int Players,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Line = null);

/// <summary>The player is out of the lobby: they left (Reason null), the host removed them
/// (<see cref="CustomLobby.Kicked"/>) or it closed (<see cref="CustomLobby.Closed"/>).</summary>
public sealed record LeftLobby(string LobbyId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Reason = null) : ServerMessage;

/// <summary>A chat line. From the server's operator (<see cref="Notices"/>), as it is sent: <see cref="FromId"/> is
/// <see cref="Notices.ServerId"/>, the channel global, and two optional fields that launchers before them ignore:
/// the tier (<see cref="Level"/>) and the notice's id. From a player: <see cref="FromTag"/>, their tag
/// (<see cref="PlayerTags"/>), which a launcher from before tags passes over; a notice has none.</summary>
public sealed record ChatMessage(string Channel, string FromId, string FromName, string Text, DateTimeOffset Time,
    string? Level = null, string? NoticeId = null, string? FromTag = null)
    : ServerMessage;

/// <summary>The server's notices of the last hour that were for this player, oldest first, each with its own time:
/// sent after the welcome (those to everyone) and on joining a lobby (that lobby's), only to a launcher whose hello
/// said <see cref="Hello.Notices"/>. Never a chat line: the launcher keeps them in its list, once each by id.</summary>
public sealed record RecentNotices(IReadOnlyList<RecentNotice> Notices) : ServerMessage;

/// <summary>One notice of <see cref="RecentNotices"/>: its id, tier, text (without the tier's word) and time.</summary>
public sealed record RecentNotice(string Id, string Level, string Text, DateTimeOffset Time);

/// <summary>A match is forming: measure the round trip to each relay and answer within the timeout. It can come again
/// for the same match, with the relay started for it (and once more for a player it did not answer).</summary>
public sealed record MeasureRelays(string MatchId, IReadOnlyList<RelayEndpoint> Relays, int TimeoutMs) : ServerMessage;

/// <summary>The race: join the relay with the token, as this seat. The relay's host is an address when the
/// coordinator started the relay itself (it changes from one start to the next); a name otherwise. ReportLive: send the race as the game sees it
/// (<see cref="RaceReport"/>) for the lobby's waiting players. NoRejoin: a game that leaves this race does not come
/// back and no Rejoin is offered: its mode does not say <c>cpus on</c>, and a CPU drives a seat meanwhile.
/// Rejoin: not a race to start: the race this player's seat is in still runs, and their program that raced it ended
/// (<see cref="Hello.Rejoins"/>); the game offers Rejoin (the same match start, the same seat and token: the relay
/// gives the seat back after its catch-up) and starts nothing until the player takes it. Sent only to a hello that
/// said Rejoins; written only when true.</summary>
public sealed record MatchStart(string MatchId, RelayEndpoint Relay, string Token, int Seat, RaceSetup Setup,
    bool ReportLive = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NoRejoin = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Rejoin = false) : ServerMessage;

/// <summary>Taken out of a forming match; the player stays in the lobby for the next one. Reasons: latency (too slow
/// to the chosen relay), no_relay (none connected), relay_failed (the race server could not be started, in any region).</summary>
public sealed record Requeued(string MatchId, string Reason) : ServerMessage;

/// <summary>Taken out of a forming match and out of Quick Play, not queued again (the launcher goes back to its home
/// screen). Reasons: at_capacity (every relay is at its race limit); or, from a coordinator that takes no players
/// any more (retired: a new build has its own servers), a few plain words, with <paramref name="Message"/> the
/// operator's whole text. A launcher that knows no Message shows the reason, in brackets, cut
/// to 40 characters.</summary>
public sealed record QuickPlayEnded(string MatchId, string Reason, string? Message = null) : ServerMessage;

/// <summary>The forming match's course vote (like Overwatch's map vote): the options (course numbers;
/// <see cref="RandomCourse"/> for "Random course") and how long it lasts. Cards: what each option races, in the
/// options' order, when the lobby races game modes (Quick Play's rotation, piconet-docs research/game-modes/ design
/// 6): a launcher from before them passes over them; null: the lobby's own laps and rules on every course.</summary>
public sealed record CourseVote(string MatchId, IReadOnlyList<int> Options, int DurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<VoteCard>? Cards = null) : ServerMessage
{
    public const int RandomCourse = -1;
}

/// <summary>What a vote's option races (<see cref="CourseVote.Cards"/>): its mode's name and its laps (0: unlimited;
/// null: not known before the draw, "Random course"); for a mode that changes the race (a spicy card) the mode's
/// one-word badge and the rules its setup words change, in plain lines (<see cref="ModeRuleLines"/>); a normal card has
/// neither. About: the mode's line of what it is (the header's <c>about</c>), on every card whose mode has one (a
/// launcher from before 2026-11-20 shows it only beside a badge, so a normal card looks as it did).
/// The card's rules for the vote panel (2026-11-20; each null from a server from before them, and a launcher from
/// before them passes over them):
/// Terms: the race's rules on this card, by the rule keys a lobby's rules use (<see cref="HostRules"/>' names, as
/// <see cref="LobbyRules.Values"/> and <see cref="LobbyMode.Terms"/> hold them): every rule the mode owns
/// (<see cref="ModeTerms.Rules"/>; a word the mode leaves out is the game's own way), with <c>laps</c> the card's laps on
/// its course (on "Random course": the mode's one number, or <see cref="ModeTerms.LapsByCourse"/> for a table) and
/// <c>racers</c> the race's seats (the lobby's, within the mode's <c>racers</c>), and <c>cpu-fill</c> the CPUs as the
/// race has them (<see cref="ModeTerms.CpuFillOn"/>: the mode's never or always; where its players vote, the lobby's own
/// rule, a Quick Play server's option). Keys: <c>laps</c>, <c>racers</c>,
/// <c>cpu-fill</c> (<see cref="CpuFillMode"/> as a number), <c>cpu-level</c>, <c>boost-start</c>, <c>mine-regen</c> (ms,
/// 0 none), <c>finish-limit</c> (s, 0 none), <c>machine-setting</c> and <see cref="LobbyRules.SettingHighKey"/>,
/// <c>mixed-packs</c>, and <c>course-select</c> with <see cref="LobbyRules.FixedCourseKey"/> only for a mode that pins
/// its course.
/// Pack: the stat pack the card races, by name; "" the disc's own stats.
/// Moved: the keys of Terms, and <c>stat-pack</c> for Pack, whose value is not Quick Play's own: its normal mode on its
/// defaults on the same course, with Quick Play's seats (the rules <see cref="LobbyList.QuickPlay"/> names). A key not
/// in it races as Quick Play does; empty: the card races Quick Play's own rules. Null: the server has no Quick Play
/// rotation to compare with.</summary>
public sealed record VoteCard(string Mode, int? Laps,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Badge = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? About = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Rules = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyDictionary<string, int>? Terms = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Pack = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] IReadOnlyList<string>? Moved = null)
{
    /// <summary>The key of <see cref="Moved"/> that names the card's stat pack (<see cref="Pack"/>), which is no number of Terms.</summary>
    public const string PackKey = "stat-pack";
}

/// <summary>The course vote as it stands (the counts are visible to everyone during the vote):
/// the votes per option, in the options' order, and who has voted (player ids), sent to everyone in the lobby who
/// asked (<see cref="Hello.VoteCounts"/>) each time a vote is cast or changed or a voter leaves.</summary>
public sealed record CourseVotes(string MatchId, IReadOnlyList<int> Votes, IReadOnlyList<string> Voted) : ServerMessage;

/// <summary>The vote's result: the votes per option, the option drawn (a draw weighted by the votes; every option
/// alike when nobody voted) and the course (drawn from the pool when "Random course" won). For the launcher's
/// animation; the match start follows. Card: what the race is, with the vote's cards (<see cref="CourseVote.Cards"/>):
/// "Random course" draws a mode as well as a course.</summary>
public sealed record CourseChosen(string MatchId, IReadOnlyList<int> Options, IReadOnlyList<int> Votes, int Winner, int Course,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VoteCard? Card = null)
    : ServerMessage;

/// <summary>The match's machine choice, its own step after the course is decided: the course,
/// the machines racers may take, and how long the choice lasts. It ends when every racer has chosen
/// (<see cref="MachineChoice"/>) or the time is up; a racer who has not chosen races the machine they last raced or
/// queued with. CustomsOff: the race's mode takes no custom machines (<c>customs off</c>): one sent back is refused, and
/// the racer races their stock machine; a reader from before passes over it. ModeSets: the race's mode sets this
/// racer's machine (<see cref="ModeMachines"/>), the one of Machines: a launcher races it and keeps the racer's own
/// pick for their next race (the owner, 2026-11-08); a reader from before passes over it.</summary>
public sealed record ChooseMachine(string MatchId, int Course, IReadOnlyList<int> Machines, int DurationMs,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool CustomsOff = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool ModeSets = false) : ServerMessage;

/// <summary>The lobby's race as a racer's game sees it, for the players waiting in the lobby.</summary>
public sealed record LiveRace(string MatchId, RaceSnapshot Snapshot) : ServerMessage;

/// <summary>The player's game went out of sync with the others in this race: the relay disconnected it (the AI drives
/// its machine for the others). The player is back in the lobby, waiting for the next race; the launcher stops the
/// game and says why.</summary>
public sealed record RaceDesynced(string MatchId) : ServerMessage;

/// <summary>A lobby member watches the lobby's races instead of racing (Yes), or races again from the next (a
/// spectator seat). A watcher is not in the next match and has no vote; while
/// the lobby races, and at every race's start, they are sent <see cref="WatchStart"/>. Sent only to a server whose
/// welcome says it takes it (<see cref="Welcome"/>'s Spectators): an older server knows no such message.</summary>
public sealed record WatchRace(bool Yes) : ClientMessage;

/// <summary>Watch the lobby's race: join the relay with this spectator's token (its game receives the race and sends
/// no input), watching the machine of <paramref name="Seat"/> at first, as <see cref="MatchStart"/> with no seat of
/// one's own. A race already running is caught up behind LOADING.</summary>
public sealed record WatchStart(string MatchId, RelayEndpoint Relay, string Token, int Seat, RaceSetup Setup) : ServerMessage;

/// <summary>A player in no lobby previews a lobby's race (Yes), or stops (the Quick Play page's live card): while the
/// lobby races, and at each of its race starts until stopped, they are sent <see cref="PreviewStart"/>. A previewer is
/// no member: not in the lobby's roster, counts, votes, grid or chat; the relay sees one more spectator. Refused with
/// no_such_lobby (no lobby of that id listed to the player: Quick Play's of their line or build, or a custom lobby
/// without a password), in_lobby (the player is in a lobby or Quick Play), rate_limited (more than one ask a
/// second; the connection stays), no_spectators (the race has its most previewers, or the player's game cannot run
/// its mode). The preview ends with Yes false, the player entering any lobby or Quick Play, or leaving. Sent only to a
/// server whose welcome says it takes it (<see cref="Welcome"/>'s Previews).</summary>
public sealed record PreviewRace(string LobbyId, bool Yes) : ClientMessage;

/// <summary>The previewed lobby's race: as <see cref="WatchStart"/>, with the lobby it is of. One token per player and
/// race, given again on a repeat ask.</summary>
public sealed record PreviewStart(string LobbyId, string MatchId, RelayEndpoint Relay, string Token, int Seat, RaceSetup Setup) : ServerMessage;

/// <summary>To a broadcaster seat only (<see cref="Hello.Broadcast"/>): the Quick Play lobby the seat is with from
/// now on (null: no lobby is worth watching; the seat waits), and the players online. Sent when the seat is taken,
/// each time the server moves it, and when the count changes (once a second at most). The lobby's own messages
/// follow as for a member: its state, its vote, draw and machine choice, the live race, and a
/// <see cref="WatchStart"/> for each race (at once for a race that runs already). A custom lobby is never given.</summary>
public sealed record BroadcastSeat(string? LobbyId, int PlayersOnline) : ServerMessage;

/// <summary>Where a server's broadcast is shown (<see cref="Welcome.Broadcast"/>): a Twitch channel's address
/// without its scheme. A game opens or names nothing else on a server's word.</summary>
public static class BroadcastChannel
{
    private const string Host = "twitch.tv/";
    private static readonly System.Buffers.SearchValues<char> NameLetters =
        System.Buffers.SearchValues.Create("abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789_");

    /// <summary>Whether the text is a channel's address as a server may name it: "twitch.tv/" and a Twitch name
    /// (4 to 25 letters, digits or underscores).</summary>
    public static bool IsValid(string? text) =>
        text is not null && text.StartsWith(Host, StringComparison.Ordinal)
        && text.Length - Host.Length is >= 4 and <= 25
        && text.AsSpan(Host.Length).IndexOfAnyExcept(NameLetters) < 0;

    /// <summary>The address a launcher opens for a valid channel.</summary>
    public static Uri Address(string channel) => new("https://" + channel);
}
