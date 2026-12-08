using Microsoft.Data.Sqlite;

namespace Clubhouse.Data;

/// <summary>Small helpers over Microsoft.Data.Sqlite: prepared bulk inserts and typed readers.</summary>
internal static class Sql
{
    /// <summary>
    /// Opens a connection without pooling: a pooled connection keeps the file open after Dispose, and the atomic
    /// swap (<see cref="File.Replace(string, string, string?)"/>) and recovery need the file closed.
    /// </summary>
    public static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var cs = new SqliteConnectionStringBuilder { DataSource = path, Mode = mode, Pooling = false }.ToString();
        var c = new SqliteConnection(cs);
        c.Open();
        return c;
    }

    public static void Exec(SqliteConnection c, string sql, SqliteTransaction? tx = null)
    {
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = sql;
        cmd.ExecuteNonQuery();
    }

    public static object? Scalar(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        return cmd.ExecuteScalar();
    }

    public static IEnumerable<SqliteDataReader> Rows(SqliteConnection c, string sql)
    {
        using var cmd = c.CreateCommand();
        cmd.CommandText = sql;
        using var r = cmd.ExecuteReader();
        while (r.Read()) yield return r;
    }

    public static int? NInt(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetInt32(i);
    public static string? NString(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
    public static bool Bool(this SqliteDataReader r, int i) => r.GetInt64(i) != 0;
    public static byte Byte(this SqliteDataReader r, int i) => checked((byte)r.GetInt64(i));
    public static DateOnly Date(this SqliteDataReader r, int i) => DateOnly.FromDayNumber(r.GetInt32(i));
    public static DateOnly? NDate(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : DateOnly.FromDayNumber(r.GetInt32(i));
    public static byte[]? Blob(this SqliteDataReader r, int i) => r.IsDBNull(i) ? null : (byte[])r.GetValue(i);
}

/// <summary>A prepared INSERT with positional parameters, reused for every row of one table.</summary>
internal sealed class Inserter : IDisposable
{
    readonly SqliteCommand _cmd;
    readonly SqliteParameter[] _p;

    public Inserter(SqliteConnection c, SqliteTransaction tx, string table, int columns)
    {
        _cmd = c.CreateCommand();
        _cmd.Transaction = tx;
        _p = new SqliteParameter[columns];
        var names = new string[columns];
        for (int i = 0; i < columns; i++)
        {
            names[i] = "$p" + i.ToString(System.Globalization.CultureInfo.InvariantCulture);
            _p[i] = _cmd.CreateParameter();
            _p[i].ParameterName = names[i];
            _cmd.Parameters.Add(_p[i]);
        }
        // The table name is one of the schema's constants, never user input.
#pragma warning disable CA2100
        _cmd.CommandText = $"INSERT INTO {table} VALUES ({string.Join(',', names)})";
#pragma warning restore CA2100
        _cmd.Prepare();
    }

    public void Row(params object?[] values)
    {
        if (values.Length != _p.Length) throw new ArgumentException($"Expected {_p.Length} values, got {values.Length}.", nameof(values));
        for (int i = 0; i < values.Length; i++) _p[i].Value = Convert(values[i]);
        _cmd.ExecuteNonQuery();
    }

    static object Convert(object? v) => v switch
    {
        null => DBNull.Value,
        bool b => b ? 1L : 0L,
        DateOnly d => (long)d.DayNumber,
        Enum e => System.Convert.ToInt64(e, System.Globalization.CultureInfo.InvariantCulture),
        _ => v,
    };

    public void Dispose() => _cmd.Dispose();
}
