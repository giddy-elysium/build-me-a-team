using Clubhouse.Core.Domain;

namespace Clubhouse.Data;

/// <summary>
/// The finance ledger as compact chunks, one per calendar year (<c>finance_chunk</c>). The ledger is append-only
/// history, about 6,500 transactions a season, and is read a year at a time (finance screens filter one decoded
/// chunk). As rows it was 80% of a 20-season save and most of the save time. The first byte is the format version.
/// </summary>
internal static class FinanceCodec
{
    const byte FormatVersion = 1;

    /// <summary>Consecutive runs of transactions in the same calendar year, in ledger order.</summary>
    public static IEnumerable<(int FirstOrd, int Year, int Count, byte[] Data)> Chunks(IReadOnlyList<FinanceTxn> ledger)
    {
        int start = 0;
        while (start < ledger.Count)
        {
            int year = ledger[start].Date.Year, end = start;
            while (end < ledger.Count && ledger[end].Date.Year == year) end++;
            yield return (start, year, end - start, Encode(ledger, start, end));
            start = end;
        }
    }

    static byte[] Encode(IReadOnlyList<FinanceTxn> ledger, int start, int end)
    {
        using var ms = new MemoryStream((end - start) * 24);
        using (var w = new BinaryWriter(ms))
        {
            w.Write(FormatVersion);
            w.Write(end - start);
            for (int i = start; i < end; i++)
            {
                var t = ledger[i];
                w.Write(t.Date.DayNumber); w.Write(t.Club.Value); w.Write((byte)t.Category); w.Write(t.Amount);
                w.Write(t.OpKey is not null);
                if (t.OpKey is not null) w.Write(t.OpKey);
            }
        }
        return ms.ToArray();
    }

    public static void Decode(byte[] data, List<FinanceTxn> into)
    {
        using var r = new BinaryReader(new MemoryStream(data));
        byte version = r.ReadByte();
        if (version != FormatVersion) throw new SaveFormatException($"Unknown finance format {version}.");
        int n = r.ReadInt32();
        for (int i = 0; i < n; i++)
        {
            var date = DateOnly.FromDayNumber(r.ReadInt32());
            var club = new ClubId(r.ReadInt32());
            var cat = (FinanceCategory)r.ReadByte();
            long amount = r.ReadInt64();
            string? key = r.ReadBoolean() ? r.ReadString() : null;
            into.Add(new FinanceTxn(date, club, cat, amount, key));
        }
    }
}
