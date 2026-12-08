using System.Collections;
using System.Reflection;
using Clubhouse.Core.Domain;

namespace Clubhouse.Tests;

/// <summary>
/// Compares two worlds member by member through reflection: every public field and property of every object
/// reachable from <see cref="World"/>. It does not rely on the world hash, so it catches state that a save drops
/// and the hash forgets to cover. Returns the path of the first difference, or null.
/// </summary>
internal static class WorldComparer
{
    public static string? FirstDifference(World a, World b) => new Walker().Compare(a, b, "world");

    sealed class Walker
    {
        readonly HashSet<object> _seen = new(ReferenceEqualityComparer.Instance);

        public string? Compare(object? a, object? b, string path)
        {
            if (a is null || b is null) return a is null && b is null ? null : $"{path}: {Show(a)} vs {Show(b)}";
            var type = a.GetType();
            if (IsValue(type)) return Equals(a, b) ? null : $"{path}: {Show(a)} vs {Show(b)}";
            if (!type.IsValueType && !_seen.Add(a)) return null;

            // Collections compare by contents: an IReadOnlyList can come back as a different list type.
            if (a is IDictionary da)
            {
                if (b is not IDictionary db) return $"{path}: dictionary vs {b.GetType().Name}";
                if (da.Count != db.Count) return $"{path}: {da.Count} entries vs {db.Count}";
                var ka = da.Keys.Cast<object>().ToList();
                var kb = db.Keys.Cast<object>().ToList();
                for (int i = 0; i < ka.Count; i++)
                    if (Compare(ka[i], kb[i], $"{path}.key[{i}]") is { } d) return d;
                foreach (var k in ka)
                    if (Compare(da[k], db[k], $"{path}[{k}]") is { } d) return d;
                return null;
            }
            if (a is IEnumerable ea && a is not string)
            {
                if (b is not IEnumerable eb) return $"{path}: collection vs {b.GetType().Name}";
                var la = ea.Cast<object?>().ToList();
                var lb = eb.Cast<object?>().ToList();
                if (la.Count != lb.Count) return $"{path}: {la.Count} items vs {lb.Count}";
                for (int i = 0; i < la.Count; i++)
                    if (Compare(la[i], lb[i], $"{path}[{i}]") is { } d) return d;
                return null;
            }

            if (type != b.GetType()) return $"{path}: type {type.Name} vs {b.GetType().Name}";
            foreach (var f in type.GetFields(BindingFlags.Public | BindingFlags.Instance))
                if (Compare(f.GetValue(a), f.GetValue(b), $"{path}.{f.Name}") is { } d) return d;
            foreach (var p in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (!p.CanRead || p.GetIndexParameters().Length > 0) continue;
                if (Compare(p.GetValue(a), p.GetValue(b), $"{path}.{p.Name}") is { } d) return d;
            }
            return null;
        }

        static bool IsValue(Type t)
            => t.IsPrimitive || t.IsEnum || t == typeof(string) || t == typeof(decimal) || t == typeof(DateOnly) || t == typeof(DateTime)
               || (t.IsValueType && t.Namespace == typeof(ClubId).Namespace && t.GetFields(BindingFlags.Public | BindingFlags.Instance).Length == 0);

        static string Show(object? v) => v switch { null => "null", double d => d.ToString("R", System.Globalization.CultureInfo.InvariantCulture), _ => v.ToString() ?? "?" };
    }
}
