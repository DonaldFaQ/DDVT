using System.Collections;
using System.Collections.Concurrent;
using System.Reflection;

namespace DDVT.Toolset.Core.Analysis;

/// <summary>Estimates retained managed data for analysis cache entries.</summary>
internal static class AnalysisCacheSize
{
    private static readonly ConcurrentDictionary<Type, FieldInfo[]> Fields = new();

    public static long Estimate(object? value)
    {
        var seen = new HashSet<object>(ReferenceEqualityComparer.Instance);
        long Visit(object? item)
        {
            if (item is null) return 0;
            Type type = item.GetType();
            if (type.IsPrimitive || type.IsEnum || item is decimal or DateTime or TimeSpan) return 16;
            if (!type.IsValueType && !seen.Add(item)) return 0;
            if (item is string text) return (24L + 2L * text.Length + 7) & ~7L;
            if (item is IDictionary dictionary)
            {
                long size = 64 + 40L * dictionary.Count;
                foreach (DictionaryEntry entry in dictionary) size += Visit(entry.Key) + Visit(entry.Value);
                return size;
            }
            if (item is IEnumerable sequence)
            {
                long size = 32;
                foreach (object? entry in sequence) size += 8 + Visit(entry);
                return size;
            }
            var fields = Fields.GetOrAdd(type, t => t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic));
            long total = 24;
            foreach (var field in fields) total += 8 + Visit(field.GetValue(item));
            return total;
        }
        return Visit(value);
    }
}
