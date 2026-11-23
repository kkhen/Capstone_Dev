using System;
using System.Collections.Generic;
using System.Linq;

/// <summary>Exact room lookup that preserves ambiguous names instead of guessing a floor.</summary>
public static class RoomSearch
{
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
