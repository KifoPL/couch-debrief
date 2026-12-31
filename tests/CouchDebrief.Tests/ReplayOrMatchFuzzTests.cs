using CouchDebrief.RocketLeague;
using Kind = CouchDebrief.RocketLeague.StatsApiEventKind;

namespace CouchDebrief.Tests;

/// <summary>A small model of the game sends events in the orders measured on 2026-12-29, evening after evening, and compares what
/// the tracker and the reminder say with what is really on screen.</summary>
public sealed class ReplayOrMatchFuzzTests
{
    enum On { Menu, Match, Score, Replay }

    sealed class Game
    {
        readonly Random _rnd;
        readonly List<string> _log = [];
        readonly List<(TimeSpan At, Action Act)> _timers = [];
        readonly bool _createdOnSave;
        public readonly MatchTracker Tracker;
        public readonly SaveReminder Reminder;
        TimeSpan _now = TimeSpan.FromHours(1);
        On _on;
        string _guid = "";
        bool _loading;
        bool _unsure; // the last match ended without ever naming itself: it may be the next one loading, so it stays a match
        bool _blind; // connected during a match, and nothing named it yet
        bool _saved, _connected = true, _seenStart, _knownReplay;
        TimeSpan _endedAt;
        int _next;
        readonly List<string> _files = ["old1", "old2"];
        public int Reminders;

        public Game(int seed, bool createdOnSave)
        {
            _rnd = new(seed);
            _createdOnSave = createdOnSave;
            Tracker = new(() => _now);
            Reminder = new((act, wait) => _timers.Add((_now + wait, act)), Tracker, () => DateTime.UnixEpoch + _now);
        }

        void Pass(double seconds)
        {
            var to = _now + TimeSpan.FromSeconds(seconds);
            while (_timers.Where(t => t.At <= to).OrderBy(t => t.At).Select(t => ((TimeSpan, Action)?)t).FirstOrDefault() is { } next)
            {
                _timers.Remove(next);
                _now = next.Item1;
                next.Item2();
            }
            _now = to;
        }

        void Send(Kind kind, string guid, int? winner = null, string? file = null)
        {
            if (_connected && kind is Kind.MatchCreated or Kind.MatchInitialized or Kind.MatchEnded or Kind.PodiumStart) _blind = false;
            _log.Add($"{_now.TotalSeconds:0.0} {kind} '{guid}'{(_connected ? "" : " (not heard)")}");
            if (!_connected) return;
            Reminder.On(new(kind, guid, winner, file));
            // Also between two events of one step: may a command go out while a match, its score screen or the load of the next one is on?
            // Not told apart: one offline match after another. They share the empty guid, so its end looks like leaving.
            if (_on is On.Match or On.Score || _loading && _guid.Length > 0)
                Assert.True(Tracker.MayBeInMatch, "a command could go out in a match\n" + string.Join("\n", _log.TakeLast(14)));
        }

        void Check(string after)
        {
            _log.Add($"{_now.TotalSeconds:0.0} -- {after}: {_on} '{_guid}' saved={_saved} shows={Reminder.Shows}");
            if (!_connected) return;
            string Story() => string.Join("\n", _log.TakeLast(40));
            if (_on is On.Match or On.Score) Assert.True(Tracker.Viewing is null, "a match taken for a replay\n" + Story());
            if (_on == On.Replay && _knownReplay) Assert.True(Tracker.Viewing == _guid, "a replay taken for a match\n" + Story());
            var due = _on == On.Score && _seenStart && !_saved && _guid.Length > 0 && _now - _endedAt >= SaveReminder.Grace;
            Assert.True((Reminder.Shows == ReminderShows.SaveIt) == due, $"reminder {(due ? "missed" : "wrong")}\n" + Story());
            if (due) Reminders++;
            if (_on is On.Match or On.Score) Assert.True(Tracker.MayBeInMatch, "a command could go out in a match\n" + Story());
            if (_on == On.Menu && _seenStart) Assert.False(Tracker.MayBeInMatch, "a match stays running for ever\n" + Story());
            if (_on == On.Replay && _knownReplay && _seenStart) Assert.False(Tracker.MayBeInMatch, "a replay blocks the links\n" + Story());
        }

        void Begin(string guid, bool chained)
        {
            (_on, _guid, _saved, _seenStart, _unsure) = (On.Match, guid, false, _connected, false);
            if (chained) { Send(Kind.MatchCreated, ""); Pass(_rnd.NextDouble()); Send(Kind.MatchInitialized, guid); }
            else
            {
                var order = _rnd.Next(2) == 0;
                Send(order ? Kind.MatchInitialized : Kind.MatchCreated, guid);
                Pass(_rnd.NextDouble() * 0.2);
                Send(order ? Kind.MatchCreated : Kind.MatchInitialized, guid);
            }
        }

        void Leave() { _on = On.Menu; Send(Kind.MatchDestroyed, _guid); _guid = ""; _unsure = false; if (_connected && !_blind) _seenStart = true; }

        void Save()
        {
            _saved = true;
            if (_guid.Length > 0) _files.Add(_guid);
            if (_createdOnSave) Send(Kind.ReplayCreated, "", file: "x");
            if (_connected) Reminder.FileLanded(DateTime.UnixEpoch + _now);
            Pass(_rnd.NextDouble() * 2); // he may leave at once
        }

        public void Step()
        {
            var what = "";
            switch (_on, _rnd.Next(10))
            {
                case (On.Menu, 0):
                    what = "a match left before it had a name";
                    (_on, _saved) = (On.Match, false);
                    Send(Kind.MatchCreated, "");
                    Pass(_rnd.NextDouble() * 30);
                    Check(what);
                    _guid = $"m{_next++}";
                    Leave();
                    (_unsure, _seenStart) = (_connected, false);
                    if (_unsure) Assert.True(Tracker.MayBeInMatch);
                    break;
                case (On.Menu, < 4): what = "new match"; Begin(_rnd.Next(5) == 0 ? "" : $"m{_next++}", false); break;
                case (On.Menu or On.Replay, < 8):
                    what = "open replay";
                    if (_on == On.Replay) Leave();
                    Pass(_on == On.Menu ? 5.1 : 1);
                    Send(Kind.ReplayCreated, "", file: "f");
                    Pass(0.4 + _rnd.NextDouble());
                    (_on, _guid, _knownReplay) = (On.Replay, _files[_rnd.Next(2) == 0 ? ^1 : _rnd.Next(_files.Count)], _connected && !_unsure);
                    Send(Kind.MatchInitialized, _guid); Send(Kind.MatchCreated, _guid);
                    break;
                case (On.Replay, 8):
                    what = "seek";
                    for (var i = _rnd.Next(1, 5); i > 0; i--) { Send(Kind.MatchDestroyed, _guid); Pass(_rnd.NextDouble()); Send(Kind.MatchCreated, _guid); if (_connected) _seenStart = true; Pass(_rnd.NextDouble()); }
                    break;
                case (On.Replay, _):
                    if (_rnd.Next(2) == 0) { what = "leave replay"; Leave(); }
                    else { what = "a match found while watching"; var g = $"m{_next++}"; Send(Kind.MatchDestroyed, _rnd.Next(2) == 0 ? _guid : g); Pass(_rnd.NextDouble()); Begin(g, _rnd.Next(2) == 0); }
                    break;
                case (On.Match, < 5): what = "end"; Pass(11); // no match is over, or saved, within ten seconds of leaving the last one
                    (_on, _endedAt) = (On.Score, _now); Send(Kind.MatchEnded, _guid, _rnd.Next(2)); Send(Kind.PodiumStart, _guid); break;
                case (On.Match, < 7): what = "save in match"; Pass(11); Save(); break;
                case (On.Match, 7): what = "leave early"; Leave(); break;
                case (On.Match, 8): what = "a late event of another match"; Send(Kind.MatchDestroyed, "gone"); break;
                case (On.Score, < 4) when !_saved: what = "save"; Save(); break;
                case (On.Score, < 7): what = "leave"; Leave(); break;
                case (On.Score, < 9): what = "next one by itself"; { var g = _guid.Length == 0 ? "" : $"m{_next++}"; (_on, _loading) = (On.Menu, true); Send(Kind.MatchDestroyed, g); Pass(_rnd.NextDouble()); Begin(g, true); _loading = false; } break;
                case (On.Score, 9) when _saved && _guid.Length > 0:
                    what = "view now";
                    (_on, _knownReplay) = (On.Menu, _connected && !_blind);
                    Send(Kind.MatchDestroyed, _guid);
                    Pass(0.94);
                    Send(Kind.ReplayCreated, "", file: "f");
                    Pass(0.4);
                    _on = On.Replay;
                    Send(Kind.MatchInitialized, _guid); Send(Kind.MatchCreated, _guid);
                    break;
            }
            if (_rnd.Next(25) == 0)
            {
                _connected = !_connected;
                what += _connected ? " + connected" : " + lost";
                Tracker.Lost(); Reminder.Reset();
                _seenStart = _knownReplay = _unsure = false;
                _blind = _connected;
            }
            Pass(_rnd.NextDouble() * 3);
            Check(what);
            if (_rnd.Next(2) == 0) { Pass(_rnd.Next(1, 40)); Check("later"); }
        }
    }

    [Theory, InlineData(false), InlineData(true)]
    public void Many_evenings(bool createdOnSave)
    {
        var reminders = 0;
        for (var seed = 0; seed < 150; seed++)
        {
            var game = new Game(seed, createdOnSave);
            for (var i = 0; i < 80; i++) game.Step();
            reminders += game.Reminders;
        }
        Assert.True(reminders > 200, $"only {reminders} reminders"); // it did test something
    }
}
