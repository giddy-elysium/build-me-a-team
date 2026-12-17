using Clubhouse.Core.Domain;
using Clubhouse.Core.Random;

namespace Clubhouse.Core.Match;

/// <summary>
/// Minute-level possession/chance model. Run() yields events one at a time so the UI can show live
/// commentary and feed substitutions/tactic changes back in; instant results consume the same iterator.
/// The engine reads player attributes but never mutates world state — callers apply results afterwards.
/// </summary>
public sealed class MatchEngine
{
    private sealed class OnPitch(Player p, Position slot)
    {
        public readonly Player Player = p;
        public readonly Position Slot = slot;
        public double Fitness = p.Fitness;
        public bool Booked;
        public double Eff(byte attr) => attr * (0.65 + 0.35 * Fitness / 100.0) * (Slot == Player.Position ? 1.0 : 0.8);
    }

    private sealed class Side(TeamSheet sheet, bool autoSubs)
    {
        public Tactic Tactic = sheet.Tactic;
        public readonly List<OnPitch> Pitch = [];
        public readonly List<Player> Bench = sheet.Bench.ToList();
        public readonly bool AutoSubs = autoSubs;
        public int SubsUsed, WindowsUsed;
        public int LastWindowMinute = -1;
        public double Att, Mid, Def, Gk, Aggression, AvgFitness, ForwardPace, DefenderPace;
    }

    private readonly TeamSheet _homeSheet, _awaySheet;
    /// <summary>The home side's edge in winning possession (the crowd; louder grounds give more).</summary>
    private readonly double _homeEdge;
    /// <summary>Each side's injury risk as a multiple of the usual (training facilities and sports science lower it).</summary>
    private readonly double[] _injuryRisk;
    private readonly Side[] _sides;
    private readonly Rng _rng;
    private readonly int _maxSubs;
    // Orders waiting for their tick, in the order they were given (orders for the same tick apply in that order).
    private readonly List<(int Tick, Action<List<MatchEvent>> Apply)> _scheduled = [];
    private readonly Dictionary<PersonId, double> _finalFitness = [];
    private int _minute, _added;
    private int _tick, _firstAdded, _secondAdded;

    // Calibration constants (tuned so an even match averages ~2.6 goals, ~12 shots and ~11 fouls per team).
    private const double ChanceBase = 0.27, FoulBase = 0.24, InjuryBase = 0.0012, FatigueBase = 0.20;

    public MatchEngine(TeamSheet home, TeamSheet away, Rng rng, bool homeAutoSubs = true, bool awayAutoSubs = true, int maxSubs = 5, double homeEdge = 0.02,
                       double homeInjuryRisk = 1, double awayInjuryRisk = 1)
    {
        _homeSheet = home; _awaySheet = away; _rng = rng; _maxSubs = maxSubs; _homeEdge = homeEdge;
        _injuryRisk = [homeInjuryRisk, awayInjuryRisk];
        _sides = [new Side(home, homeAutoSubs), new Side(away, awayAutoSubs)];
        Fill(_sides[0], home); Fill(_sides[1], away);
    }

    private static void Fill(Side side, TeamSheet sheet)
    {
        var (df, mf, _) = sheet.Tactic.Shape;
        for (int i = 0; i < sheet.Starters.Count; i++)
        {
            var slot = i == 0 ? Position.GK : i <= df ? Position.DF : i <= df + mf ? Position.MF : Position.FW;
            side.Pitch.Add(new OnPitch(sheet.Starters[i], slot));
        }
    }

    public int Minute => _minute;
    /// <summary>Minutes of added time shown at the end of the current minute (0 in normal time).</summary>
    public int Added => _added;

    /// <summary>
    /// Steps played so far. Step 0 is the kick-off; each later step is one minute of play, added time included, so
    /// a match has 91 + the added minutes of both halves steps. An order given now applies at the start of step
    /// <see cref="Tick"/>, the next one; a replay schedules it at that same step and gets the same match.
    /// </summary>
    public int Tick => _tick;
    public bool IsFinished { get; private set; }

    // ---------------------------------------------------------------- what the live screen shows

    public TeamSheet Sheet(int side) => side == 0 ? _homeSheet : _awaySheet;
    public Tactic TacticOf(int side) => _sides[side].Tactic;
    public int SubsUsed(int side) => _sides[side].SubsUsed;
    public int MaxSubs => _maxSubs;
    /// <summary>Who is on the pitch now, in the slot they play, with their fitness.</summary>
    public IReadOnlyList<(Player Player, Position Slot, double Fitness)> Players(int side)
        => [.. _sides[side].Pitch.Select(p => (p.Player, p.Slot, p.Fitness))];
    public IReadOnlyList<Player> Bench(int side) => [.. _sides[side].Bench];
    /// <summary>The side may bring someone on now: substitutes and windows left, and somebody on the bench.</summary>
    public bool CanSubstitute(int side) => !IsFinished && CanSub(_sides[side]) && _sides[side].Bench.Count > 0;

    // ---------------------------------------------------------------- orders

    /// <summary>Queue a substitution (applied at the start of the next minute). Returns false if clearly invalid.</summary>
    public bool Substitute(int side, PersonId off, PersonId on)
    {
        var s = _sides[side];
        if (IsFinished || !CanSub(s) || s.Pitch.All(p => p.Player.Id != off) || s.Bench.All(p => p.Id != on)) return false;
        Schedule(side, MatchOrder.Sub(_tick, off.Value, on.Value));
        return true;
    }

    public void ChangeTactic(int side, Tactic tactic) => Schedule(side, MatchOrder.Change(_tick, tactic));

    /// <summary>
    /// Schedule an order at its step. Nothing is checked until the step comes: a substitution that is no longer
    /// possible then (the player was sent off, no windows left) is skipped, the same way live and in a replay.
    /// </summary>
    public void Schedule(int side, MatchOrder order)
    {
        if (order.Tactic is { } t)
            _scheduled.Add((order.Tick, ev =>
            {
                _sides[side].Tactic = t;
                ev.Add(new MatchEvent((byte)_minute, (byte)_added, MatchEventKind.TacticChange, (sbyte)side, null, null, 0,
                    $"{t.Formation}, {t.Pressing} press, {t.Tempo} tempo, {t.Line} line"));
            }
            ));
        if (order is { Off: { } off, On: { } on })
            _scheduled.Add((order.Tick, ev => DoSub(side, new PersonId(off), new PersonId(on), ev, "manager's decision")));
    }

    public MatchResult SimulateInstant()
    {
        var events = Run().ToList();
        return BuildResult(events);
    }

    public MatchResult BuildResult(IReadOnlyList<MatchEvent> events) => new()
    {
        Home = _homeSheet.Club, Away = _awaySheet.Club, Events = events,
        HomeSheet = _homeSheet, AwaySheet = _awaySheet, FinalFitness = _finalFitness,
    };

    /// <summary>Every event to the final whistle (or from where <see cref="Step"/> left off).</summary>
    public IEnumerable<MatchEvent> Run()
    {
        var buf = new List<MatchEvent>(8);
        while (!IsFinished)
        {
            buf.Clear();
            Step(buf);
            foreach (var e in buf) yield return e;
        }
    }

    /// <summary>Play one step (the kick-off, or one minute) and add its events to <paramref name="events"/>.</summary>
    public void Step(List<MatchEvent> events)
    {
        if (IsFinished) throw new InvalidOperationException("The match is over.");
        int step = _tick++;
        if (step == 0)
        {
            events.Add(new MatchEvent(0, 0, MatchEventKind.KickOff, -1, null, null, 0, null));
            _firstAdded = 1 + _rng.Next(0, 3); _secondAdded = 2 + _rng.Next(0, 5);
            return;
        }

        int firstHalf = 45 + _firstAdded, last = firstHalf + 45 + _secondAdded;
        int m = step <= firstHalf ? step : step - firstHalf + 45;
        int end = step <= firstHalf ? 45 : 90;
        _minute = Math.Min(m, end); _added = m > end ? m - end : 0;

        for (int i = 0; i < _scheduled.Count;)
        {
            if (_scheduled[i].Tick > step) { i++; continue; }
            var apply = _scheduled[i].Apply;
            _scheduled.RemoveAt(i);
            apply(events);
        }
        SimulateMinute(events);

        if (step == firstHalf)
        {
            foreach (var s in _sides) foreach (var p in s.Pitch) p.Fitness = Math.Min(100, p.Fitness + 4); // half-time recovery
            events.Add(new MatchEvent(45, (byte)_firstAdded, MatchEventKind.HalfTime, -1, null, null, 0, null));
        }
        else if (step == last)
        {
            foreach (var s in _sides) foreach (var p in s.Pitch) _finalFitness[p.Player.Id] = p.Fitness;
            events.Add(new MatchEvent(90, (byte)_secondAdded, MatchEventKind.FullTime, -1, null, null, 0, null));
            IsFinished = true;
        }
    }

    private void SimulateMinute(List<MatchEvent> ev)
    {
        Rate(_sides[0]); Rate(_sides[1]);
        byte min = (byte)_minute, add = (byte)_added;

        // Possession
        double hm = Math.Pow(_sides[0].Mid, 1.5), am = Math.Pow(_sides[1].Mid, 1.5);
        double pHome = hm / (hm + am) + _homeEdge + TempoPossession(_sides[0].Tactic) - TempoPossession(_sides[1].Tactic)
                       + PressPossession(_sides[0].Tactic) - PressPossession(_sides[1].Tactic);
        int att = _rng.Chance(Math.Clamp(pHome, 0.15, 0.85)) ? 0 : 1, def = 1 - att;
        var A = _sides[att]; var D = _sides[def];
        ev.Add(new MatchEvent(min, add, MatchEventKind.Possession, (sbyte)att, null, null, 0, null));

        // Chance creation: attack vs opposing defence, modified by tactics.
        double ratio = A.Att / Math.Max(1, D.Def);
        double pChance = ChanceBase * Math.Pow(ratio, 1.5) * (att == 0 ? 1.06 : 0.97);
        pChance *= A.Tactic.Tempo switch { Tempo.Fast => 1.15, Tempo.Slow => 0.88, _ => 1.0 };
        pChance *= A.Tactic.Pressing switch { Pressing.High => 1.12, Pressing.Low => 0.92, _ => 1.0 };
        double xgMult = 1.0;
        switch (D.Tactic.Line)
        {
            case DefensiveLine.High:
                pChance *= 0.9;
                xgMult = 1.08 + Math.Max(0, A.ForwardPace - D.DefenderPace) * 0.06; // runs in behind a slow high line
                break;
            case DefensiveLine.Deep:
                pChance *= 1.08; xgMult = 0.88; break;
        }

        if (_rng.Chance(Math.Clamp(pChance, 0.02, 0.6)))
            Shot(att, A, D, xgMult, ev);

        // Fouls by the defending side (pressing and aggression raise tackle volume).
        double pFoul = FoulBase * (D.Tactic.Pressing switch { Pressing.High => 1.35, Pressing.Low => 0.8, _ => 1.0 }) * (D.Aggression / 10.0);
        if (D.Pitch.Count > 0 && _rng.Chance(Math.Clamp(pFoul, 0, 0.6)))
            Foul(def, D, A, ev);

        // Injuries: more likely when tired and against a high press.
        for (int s = 0; s < 2; s++)
        {
            var side = _sides[s];
            if (side.Pitch.Count == 0) continue;
            double pInj = InjuryBase * (1 + (100 - side.AvgFitness) / 30.0) * (_sides[1 - s].Tactic.Pressing == Pressing.High ? 1.15 : 1.0) * _injuryRisk[s];
            if (_rng.Chance(pInj)) Injure(s, side, ev);
        }

        // Fatigue
        foreach (var side in _sides)
        {
            double f = FatigueBase * side.Tactic.Pressing switch { Pressing.High => 1.3, Pressing.Low => 0.8, _ => 1.0 }
                                   * side.Tactic.Tempo switch { Tempo.Fast => 1.1, Tempo.Slow => 0.92, _ => 1.0 };
            foreach (var p in side.Pitch)
                p.Fitness = Math.Max(0, p.Fitness - f * (1.45 - p.Player.Stamina / 20.0 * 0.9));
        }

        // AI substitutions
        for (int s = 0; s < 2; s++) if (_sides[s].AutoSubs) AutoSubs(s, ev);
    }

    private static double TempoPossession(Tactic t) => t.Tempo switch { Tempo.Slow => 0.03, Tempo.Fast => -0.02, _ => 0 };
    private static double PressPossession(Tactic t) => t.Pressing switch { Pressing.High => 0.02, Pressing.Low => -0.01, _ => 0 };

    private void Shot(int att, Side A, Side D, double xgMult, List<MatchEvent> ev)
    {
        var shooters = A.Pitch;
        if (shooters.Count == 0) return;
        Span<double> w = stackalloc double[shooters.Count];
        for (int i = 0; i < shooters.Count; i++)
        {
            var p = shooters[i];
            w[i] = (p.Slot switch { Position.FW => 3.0, Position.MF => 1.4, Position.DF => 0.35, _ => 0.01 }) * (p.Player.Finishing + 2);
        }
        var shooter = shooters[_rng.PickWeighted(w)];
        double fin = shooter.Eff(shooter.Player.Finishing);
        double xg = (0.015 + Math.Pow(_rng.NextDouble(), 2.6) * 0.29) * Math.Pow(fin / 10.0, 0.3) * xgMult;
        if (A.Tactic.Tempo == Tempo.Fast) xg *= 0.93;
        xg = Math.Clamp(xg, 0.01, 0.8);
        double gkFactor = Math.Clamp(1.25 - D.Gk / 40.0, 0.7, 1.25);
        double pGoal = xg * gkFactor * (0.8 + fin / 50.0);
        byte min = (byte)_minute, add = (byte)_added;
        var keeper = D.Pitch.FirstOrDefault(p => p.Slot == Position.GK)?.Player.Id;

        if (_rng.Chance(pGoal))
        {
            PersonId? assist = null;
            var others = A.Pitch.Where(p => p != shooter && p.Slot != Position.GK).ToList();
            if (others.Count > 0 && _rng.Chance(0.75))
            {
                Span<double> aw = stackalloc double[others.Count];
                for (int i = 0; i < others.Count; i++) aw[i] = others[i].Player.Passing + (others[i].Slot == Position.MF ? 6 : 0);
                assist = others[_rng.PickWeighted(aw)].Player.Id;
            }
            ev.Add(new MatchEvent(min, add, MatchEventKind.Goal, (sbyte)att, shooter.Player.Id, assist, (float)xg, null));
        }
        else if (_rng.Chance(0.36))
            ev.Add(new MatchEvent(min, add, MatchEventKind.ShotSaved, (sbyte)att, shooter.Player.Id, keeper, (float)xg, null));
        else
            ev.Add(new MatchEvent(min, add, MatchEventKind.ShotWide, (sbyte)att, shooter.Player.Id, null, (float)xg, null));
    }

    private void Foul(int def, Side D, Side A, List<MatchEvent> ev)
    {
        Span<double> w = stackalloc double[D.Pitch.Count];
        for (int i = 0; i < D.Pitch.Count; i++)
        {
            var p = D.Pitch[i];
            w[i] = (p.Slot switch { Position.DF => 1.2, Position.MF => 1.0, Position.FW => 0.5, _ => 0.05 }) * (p.Player.Aggression + 3);
        }
        var fouler = D.Pitch[_rng.PickWeighted(w)];
        var victim = A.Pitch.Count > 0 ? A.Pitch[_rng.Next(0, A.Pitch.Count)].Player.Id : (PersonId?)null;
        byte min = (byte)_minute, add = (byte)_added;
        ev.Add(new MatchEvent(min, add, MatchEventKind.Foul, (sbyte)def, fouler.Player.Id, victim, 0, null));

        double aggr = fouler.Player.Aggression / 10.0;
        if (_rng.Chance(0.005 * aggr))
        {
            bool violent = _rng.Chance(0.3);
            ev.Add(new MatchEvent(min, add, MatchEventKind.RedCard, (sbyte)def, fouler.Player.Id, victim, 0, violent ? "violent conduct" : "serious foul play"));
            SendOff(D, fouler);
        }
        else if (_rng.Chance(0.13 * aggr))
        {
            if (fouler.Booked)
            {
                ev.Add(new MatchEvent(min, add, MatchEventKind.SecondYellow, (sbyte)def, fouler.Player.Id, victim, 0, null));
                SendOff(D, fouler);
            }
            else
            {
                fouler.Booked = true;
                ev.Add(new MatchEvent(min, add, MatchEventKind.YellowCard, (sbyte)def, fouler.Player.Id, victim, 0, null));
            }
        }
    }

    private void SendOff(Side side, OnPitch p)
    {
        side.Pitch.Remove(p);
        _finalFitness[p.Player.Id] = p.Fitness;
    }

    private void Injure(int s, Side side, List<MatchEvent> ev)
    {
        Span<double> w = stackalloc double[side.Pitch.Count];
        for (int i = 0; i < side.Pitch.Count; i++) w[i] = 110 - side.Pitch[i].Fitness;
        var victim = side.Pitch[_rng.PickWeighted(w)];
        int days = 3 + (int)(Math.Pow(_rng.NextDouble(), 3) * 80);
        string detail = days switch { < 8 => "knock", < 22 => "strain", < 45 => "sprain", _ => "ligament damage" };
        ev.Add(new MatchEvent((byte)_minute, (byte)_added, MatchEventKind.Injury, (sbyte)s, victim.Player.Id, null, 0, $"{days}|{detail}"));
        // Replace if possible (counts as a window); otherwise the side plays a man short.
        var replacement = BestBench(side, victim.Slot);
        if (replacement is not null && CanSub(side)) DoSub(s, victim.Player.Id, replacement.Id, ev, "injury");
        else SendOff(side, victim);
    }

    private bool CanSub(Side side)
        => side.SubsUsed < _maxSubs && (side.WindowsUsed < 3 || side.LastWindowMinute == _minute);

    private void AutoSubs(int s, List<MatchEvent> ev)
    {
        var side = _sides[s];
        if (_added > 0 || _minute < 58 || !CanSub(side) || side.Bench.Count == 0) return;
        if (_minute % 10 != 0 && _minute != 58) return; // decision points 58', 60', 70', 80', 90'
        double threshold = _minute >= 70 ? 86 : 80;
        var tired = side.Pitch.Where(p => p.Slot != Position.GK && p.Fitness < threshold).OrderBy(p => p.Fitness).Take(2).ToList();
        foreach (var t in tired)
        {
            if (!CanSub(side)) break;
            var on = BestBench(side, t.Slot);
            if (on is null) continue;
            DoSub(s, t.Player.Id, on.Id, ev, "tactical");
        }
    }

    private static Player? BestBench(Side side, Position slot)
        => side.Bench.Where(p => p.Position == slot).OrderByDescending(p => p.Ability).FirstOrDefault()
           ?? (slot == Position.GK ? null : side.Bench.Where(p => p.Position != Position.GK).OrderByDescending(p => p.Ability).FirstOrDefault());

    private void DoSub(int s, PersonId offId, PersonId onId, List<MatchEvent> ev, string reason)
    {
        var side = _sides[s];
        if (!CanSub(side)) return;
        var off = side.Pitch.FirstOrDefault(p => p.Player.Id == offId);
        var on = side.Bench.FirstOrDefault(p => p.Id == onId);
        if (off is null || on is null) return;
        if (side.LastWindowMinute != _minute) { side.WindowsUsed++; side.LastWindowMinute = _minute; }
        side.SubsUsed++;
        side.Pitch.Remove(off);
        _finalFitness[off.Player.Id] = off.Fitness;
        side.Bench.Remove(on);
        side.Pitch.Add(new OnPitch(on, off.Slot));
        ev.Add(new MatchEvent((byte)_minute, (byte)_added, MatchEventKind.Substitution, (sbyte)s, onId, offId, 0, reason));
    }

    private static void Rate(Side s)
    {
        double att = 0, mid = 0, def = 0, aggr = 0, fit = 0, fwPace = 0, dfPace = 0, gk = 0;
        int nFw = 0, nDf = 0;
        foreach (var p in s.Pitch)
        {
            var pl = p.Player;
            switch (p.Slot)
            {
                case Position.GK: gk = p.Eff(pl.Goalkeeping); break;
                case Position.DF:
                    def += p.Eff(pl.Tackling) * 0.45 + p.Eff(pl.Positioning) * 0.4 + p.Eff(pl.Pace) * 0.15;
                    mid += 0.3 * p.Eff(pl.Passing); att += 0.1 * p.Eff(pl.Passing);
                    dfPace += p.Eff(pl.Pace); nDf++;
                    break;
                case Position.MF:
                    mid += p.Eff(pl.Passing) * 0.5 + p.Eff(pl.Stamina) * 0.25 + p.Eff(pl.Tackling) * 0.25;
                    att += 0.45 * (p.Eff(pl.Passing) * 0.6 + p.Eff(pl.Finishing) * 0.4);
                    def += 0.35 * p.Eff(pl.Tackling);
                    break;
                case Position.FW:
                    att += p.Eff(pl.Finishing) * 0.4 + p.Eff(pl.Pace) * 0.3 + p.Eff(pl.Positioning) * 0.3;
                    mid += 0.3 * p.Eff(pl.Passing); def += 0.1 * p.Eff(pl.Tackling);
                    fwPace += p.Eff(pl.Pace); nFw++;
                    break;
            }
            aggr += pl.Aggression; fit += p.Fitness;
        }
        int n = Math.Max(1, s.Pitch.Count);
        // Normalise by a reference 4-4-2 so indices sit on the 1..20 attribute scale; extra bodies in a line still count.
        s.Att = att / 4.2; s.Mid = mid / 5.8; s.Def = def / 5.6;
        s.Gk = gk > 0 ? gk : 3; s.Aggression = aggr / n; s.AvgFitness = fit / n;
        s.ForwardPace = nFw > 0 ? fwPace / nFw : 8; s.DefenderPace = nDf > 0 ? dfPace / nDf : 8;
    }
}
