using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Exact and prefix room lookup that preserves separate floors instead of guessing.</summary>
public static class RoomSearch
{
    /// <summary>Fills a reused list with name/word-prefix matches, retaining separate floors.</summary>
    public static void FindPrefixMatches<T>(IReadOnlyList<T> rooms, string text,
        Func<T, string> normalizedName, List<T> results)
    {
        results.Clear();
        string prefix = Normalize(text);
        if (string.IsNullOrWhiteSpace(prefix)) return;
        for (int i = 0; i < rooms.Count; i++)
            if (HasPrefix(normalizedName(rooms[i]), prefix)) results.Add(rooms[i]);
    }

    private static bool HasPrefix(string value, string prefix)
    {
        if (string.IsNullOrEmpty(value)) return false;
        if (value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) return true;
        // CR also finds "Faculty CR"; 22 still means a room-number prefix, not 122.
        for (int i = 1; i <= value.Length - prefix.Length; i++)
            if (char.IsWhiteSpace(value[i - 1]) &&
                string.Compare(value, i, prefix, 0, prefix.Length, StringComparison.OrdinalIgnoreCase) == 0)
                return true;
        return false;
    }

    public static List<T> FindMatches<T>(IEnumerable<T> rooms, string text,
        Func<T, string> name, Func<T, string> label)
    {
        string requested = Normalize(text);
        if (string.IsNullOrWhiteSpace(requested)) return new List<T>();
        return rooms.Where(room =>
            string.Equals(Normalize(name(room)), requested, StringComparison.OrdinalIgnoreCase) ||
            string.Equals(label(room), text.Trim(), StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public static string Normalize(string value)
    {
        value = (value ?? "").Trim();
        return value.StartsWith("Room ", StringComparison.OrdinalIgnoreCase) ? value.Substring(5).Trim() : value;
    }
}
