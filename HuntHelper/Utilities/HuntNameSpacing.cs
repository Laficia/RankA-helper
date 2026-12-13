using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace HuntHelper.Utilities;

// Only format the game's short place and hunt names. Never process an entire chat message,
// a player/world name, or a native payload. A null mask means the client isn't ready yet.
internal sealed class HuntNameSpacing(Func<string, string?> mask)
{
    private readonly Dictionary<string, string> names = new(StringComparer.Ordinal);

    internal string Format(string name)
    {
        if (string.IsNullOrEmpty(name) || name.Length > 96 || name.AsSpan().IndexOfAny('<', '>', '*') >= 0)
            return name;
        if (names.TryGetValue(name, out var cached)) return cached;
        if (name.Any(char.IsControl)) return name;
        var filtered = mask(name);
        if (filtered == null) return name;
        var shown = filtered == name || !filtered.Contains('*') ? name : Separate(name, filtered);
        if (names.Count >= 512) names.Clear();
        return names[name] = shown;
    }

    // Mask lengths can differ from the original. Find the matching clear text after each
    // run of stars. Work in Unicode scalars so a dot can never split a surrogate pair.
    private static string Separate(string original, string masked)
    {
        var source = original.EnumerateRunes().ToArray();
        var result = masked.EnumerateRunes().ToArray();
        var output = new StringBuilder(original.Length);
        int i = 0, j = 0;
        while (j < result.Length)
        {
            if (i >= source.Length) return original;
            if (result[j].Value != '*')
            {
                if (source[i] != result[j]) return original;
                output.Append(source[i++]);
                j++;
                continue;
            }
            var start = j;
            while (j < result.Length && result[j].Value == '*') j++;
            var end = i + j - start;
            if (j == result.Length) end = source.Length;
            else if (end >= source.Length || source[end] != result[j])
            {
                var after = j;
                while (after < result.Length && result[after].Value != '*') after++;
                var anchor = source.AsSpan(i + 1).IndexOf(result.AsSpan(j, after - j));
                if (anchor < 0) return original;
                end = i + 1 + anchor;
            }
            for (var k = i; k < end; k++)
            {
                if (k > i && source[k - 1].Value != '.' && source[k].Value != '.') output.Append('.');
                output.Append(source[k]);
            }
            i = end;
        }
        return i == source.Length ? output.ToString() : original;
    }
}
