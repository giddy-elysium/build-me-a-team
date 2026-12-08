using Clubhouse.Core.Domain;
using Clubhouse.Core.Match;

namespace Clubhouse.Data;

/// <summary>
/// A match result as one compact binary value (the <c>fixture.events</c> column): team sheets, the event stream
/// and final fitness. A row per event would be ~220k rows a season; nothing queries single events, and a match
/// is always read whole. The first byte is the format version.
/// </summary>
internal static class MatchCodec
{
    const byte FormatVersion = 1;

    public static byte[] Encode(MatchResult r)
    {
        using var ms = new MemoryStream(4096);
        using (var w = new BinaryWriter(ms))
        {
            w.Write(FormatVersion);
            w.Write(r.Home.Value); w.Write(r.Away.Value);
            WriteSheet(w, r.HomeSheet); WriteSheet(w, r.AwaySheet);
            w.Write(r.Events.Count);
            foreach (var e in r.Events)
            {
                w.Write(e.Minute); w.Write(e.Added); w.Write((byte)e.Kind); w.Write(e.Side);
                w.Write(e.Player?.Value ?? -1); w.Write(e.Other?.Value ?? -1); w.Write(e.Xg);
                w.Write(e.Detail is not null);
                if (e.Detail is not null) w.Write(e.Detail);
            }
            w.Write(r.FinalFitness.Count);
            foreach (var (id, fit) in r.FinalFitness) { w.Write(id.Value); w.Write(fit); }
        }
        return ms.ToArray();
    }

    public static MatchResult Decode(byte[] data, World world)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        byte version = r.ReadByte();
        if (version != FormatVersion) throw new SaveFormatException($"Unknown match format {version}.");
        var home = new ClubId(r.ReadInt32());
        var away = new ClubId(r.ReadInt32());
        var homeSheet = ReadSheet(r, world);
        var awaySheet = ReadSheet(r, world);
        int n = r.ReadInt32();
        var events = new MatchEvent[n];
        for (int i = 0; i < n; i++)
        {
            byte minute = r.ReadByte(), added = r.ReadByte();
            var kind = (MatchEventKind)r.ReadByte();
            sbyte side = r.ReadSByte();
            int player = r.ReadInt32(), other = r.ReadInt32();
            float xg = r.ReadSingle();
            string? detail = r.ReadBoolean() ? r.ReadString() : null;
            events[i] = new MatchEvent(minute, added, kind, side, Id(player), Id(other), xg, detail);
        }
        int f = r.ReadInt32();
        var fitness = new Dictionary<PersonId, double>(f);
        for (int i = 0; i < f; i++) fitness.Add(new PersonId(r.ReadInt32()), r.ReadDouble());
        return new MatchResult { Home = home, Away = away, Events = events, HomeSheet = homeSheet, AwaySheet = awaySheet, FinalFitness = fitness };
    }

    static PersonId? Id(int v) => v < 0 ? null : new PersonId(v);

    static void WriteSheet(BinaryWriter w, TeamSheet s)
    {
        w.Write(s.Club.Value);
        w.Write((byte)s.Tactic.Formation); w.Write((byte)s.Tactic.Pressing); w.Write((byte)s.Tactic.Tempo); w.Write((byte)s.Tactic.Line);
        w.Write(s.Starters.Count);
        foreach (var p in s.Starters) w.Write(p.Id.Value);
        w.Write(s.Bench.Count);
        foreach (var p in s.Bench) w.Write(p.Id.Value);
    }

    static TeamSheet ReadSheet(BinaryReader r, World world)
    {
        var club = new ClubId(r.ReadInt32());
        var tactic = new Tactic((Formation)r.ReadByte(), (Pressing)r.ReadByte(), (Tempo)r.ReadByte(), (DefensiveLine)r.ReadByte());
        var starters = ReadPlayers(r, world);
        var bench = ReadPlayers(r, world);
        return new TeamSheet(club, tactic, starters, bench);
    }

    static Player[] ReadPlayers(BinaryReader r, World world)
    {
        var list = new Player[r.ReadInt32()];
        for (int i = 0; i < list.Length; i++) list[i] = world.Player(new PersonId(r.ReadInt32()));
        return list;
    }
}
