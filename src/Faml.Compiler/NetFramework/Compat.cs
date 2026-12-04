// .NET Framework 4.8 build of the FAML tools: the .NET (Core) APIs the sources use, as extension methods (an instance
// method of the same signature, where it exists, always wins) and helpers. Compiled only for net48.
using System.Collections.Generic;
using System.Text;

static class FamlNetFrameworkCompat
{
    public static string Replace(this string s, string oldValue, string? newValue, System.StringComparison comparison)
    {
        if (comparison != System.StringComparison.Ordinal) throw new System.NotSupportedException(comparison.ToString());
        return s.Replace(oldValue, newValue);
    }
    public static bool Contains(this string s, char c) => s.IndexOf(c) >= 0;
    public static bool Contains(this string s, string value, System.StringComparison comparison) => s.IndexOf(value, comparison) >= 0;
    public static bool StartsWith(this string s, char c) => s.Length > 0 && s[0] == c;
    public static bool EndsWith(this string s, char c) => s.Length > 0 && s[s.Length - 1] == c;
    public static string[] Split(this string s, char separator, System.StringSplitOptions options = System.StringSplitOptions.None) => s.Split(new[] { separator }, options);
    public static string[] Split(this string s, string separator, System.StringSplitOptions options = System.StringSplitOptions.None) => s.Split(new[] { separator }, options);
    public static bool TryAdd<TKey, TValue>(this Dictionary<TKey, TValue> d, TKey key, TValue value)
    {
        if (d.ContainsKey(key)) return false;
        d.Add(key, value);
        return true;
    }
    public static bool Remove<TKey, TValue>(this Dictionary<TKey, TValue> d, TKey key, out TValue value)
    {
        if (!d.TryGetValue(key, out value!)) return false;
        d.Remove(key);
        return true;
    }
    public static StringBuilder Append(this StringBuilder b, char c, int repeatCount, bool _) => b.Append(c, repeatCount);
}
