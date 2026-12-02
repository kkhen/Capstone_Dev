using System;
using System.Collections.Generic;
using System.Linq;

public struct MinimapWallRect
{
    public string Name;
    public float X, Z, Width, Depth;
    public MinimapWallRect(string name, float x, float z, float width, float depth)
    { Name = name; X = x; Z = z; Width = width; Depth = depth; }
}

public struct MinimapRoomPoint
{
    public float X, Z;
    public MinimapRoomPoint(float x, float z) { X = x; Z = z; }
}

public sealed class MinimapWallResult
{
    public MinimapWallRect Floor, Hallway;
    public readonly List<MinimapWallRect> Walls = new List<MinimapWallRect>();
}

/// <summary>Straightens visual walls without moving or remapping destination coordinates.</summary>
public static class MinimapWallLayout
{
    private sealed class Partition
    {
        public MinimapWallRect Source;
        public float Z;
        public int Side; // -1 left rooms, +1 right rooms, 0 cross-corridor wall.
    }

    private struct Interval
    {
        public float Min, Max;
        public Interval(float min, float max) { Min = min; Max = max; }
    }

    public static MinimapWallResult Align(IReadOnlyList<MinimapWallRect> source, IReadOnlyList<MinimapRoomPoint> rooms,
        MinimapWallRect floor, float thickness = 0.3f, float corridorLeft = 0.5f, float corridorRight = 5)
    {
        if (thickness <= 0 || float.IsNaN(thickness) || float.IsInfinity(thickness) ||
            float.IsNaN(corridorLeft) || float.IsInfinity(corridorLeft) || float.IsNaN(corridorRight) || float.IsInfinity(corridorRight) ||
            corridorRight - corridorLeft <= thickness)
            throw new ArgumentException("Wall thickness and corridor edges must leave an open corridor.");
        float middle = (corridorLeft + corridorRight) * 0.5f;
        var outer = source.Where(s => s.Name.StartsWith("LongWall", StringComparison.OrdinalIgnoreCase) && s.Depth > s.Width).ToList();
        float outerLeft = outer.Where(s => s.X < corridorLeft).Select(s => s.X).DefaultIfEmpty(floor.X - floor.Width * 0.5f).Max();
        float outerRight = outer.Where(s => s.X > corridorRight).Select(s => s.X).DefaultIfEmpty(floor.X + floor.Width * 0.5f).Min();
        outerLeft = Quarter(outerLeft);
        outerRight = Quarter(outerRight);
        if (rooms.Count > 0)
        {
            outerLeft = Math.Min(outerLeft, (float)Math.Floor((rooms.Min(p => p.X) - 1) * 4) / 4);
            outerRight = Math.Max(outerRight, (float)Math.Ceiling((rooms.Max(p => p.X) + 1) * 4) / 4);
        }
        if (outerLeft >= corridorLeft - thickness || outerRight <= corridorRight + thickness)
            throw new ArgumentException("Corridor edges must fit between the outside walls.");
        float minZ = (float)Math.Floor((floor.Z - floor.Depth * 0.5f + 0.0001f) * 4) / 4;
        float maxZ = (float)Math.Ceiling((floor.Z + floor.Depth * 0.5f - 0.0001f) * 4) / 4;
        var partitions = source.Where(s => s.Name.StartsWith("Wall_H", StringComparison.OrdinalIgnoreCase))
            .OrderBy(s => s.Z).Select(s => new Partition { Source = s, Z = s.Z,
                Side = s.X - s.Width * 0.5f < corridorLeft && s.X + s.Width * 0.5f > corridorRight ? 0 : s.X < middle ? -1 : 1 }).ToList();
        for (int i = 0; i < partitions.Count;)
        {
            int end = i + 1;
            while (end < partitions.Count && partitions[end].Source.Z - partitions[i].Source.Z <= 0.5f) end++;
            float common = Quarter(partitions.Skip(i).Take(end - i).Average(p => p.Source.Z));
            for (int j = i; j < end; j++)
            {
                Partition p = partitions[j];
                // A tidier boundary must not put a label on a wall or move it to a different room cell.
                bool safe = !rooms.Any(room => (p.Side == 0 || (room.X < middle ? -1 : 1) == p.Side) &&
                    ((room.Z - p.Source.Z) * (room.Z - common) < 0 || Math.Abs(room.Z - common) < thickness * 0.5f + 0.1f));
                p.Z = safe ? common : p.Source.Z;
            }
            i = end;
        }
        // Trim empty space past an existing terminal cross-wall, never past a destination.
        foreach (Partition p in partitions.Where(p => p.Side == 0))
        {
            if (rooms.Count == 0 || p.Z > rooms.Max(room => room.Z) + thickness)
                maxZ = Math.Min(maxZ, p.Z + thickness * 0.5f);
            if (rooms.Count > 0 && p.Z < rooms.Min(room => room.Z) - thickness)
                minZ = Math.Max(minZ, p.Z - thickness * 0.5f);
        }
        var result = new MinimapWallResult();
        result.Floor = new MinimapWallRect("Floor", (outerLeft + outerRight) * 0.5f, (minZ + maxZ) * 0.5f,
            outerRight - outerLeft + thickness, maxZ - minZ);
        result.Hallway = new MinimapWallRect("Hallway Surface", middle, result.Floor.Z,
            corridorRight - corridorLeft - thickness, result.Floor.Depth);
        result.Walls.Add(new MinimapWallRect("LongWall Left", outerLeft, result.Floor.Z, thickness, result.Floor.Depth));
        result.Walls.Add(new MinimapWallRect("LongWall Right", outerRight, result.Floor.Z, thickness, result.Floor.Depth));
        var emitted = new List<Partition>();
        foreach (Partition p in partitions)
        {
            if (p.Z < minZ || p.Z > maxZ || emitted.Any(e => e.Side == p.Side && Math.Abs(e.Z - p.Z) < 0.001f)) continue;
            float left = p.Side <= 0 ? outerLeft : corridorRight;
            float right = p.Side >= 0 ? outerRight : corridorLeft;
            result.Walls.Add(new MinimapWallRect(p.Source.Name, (left + right) * 0.5f, p.Z, right - left, thickness));
            emitted.Add(p);
        }
        foreach (int side in new[] { -1, 1 })
        {
            var intervals = new List<Interval>();
            foreach (MinimapWallRect wall in source.Where(s => s.Name.StartsWith("Wall_V", StringComparison.OrdinalIgnoreCase) && (s.X < middle ? -1 : 1) == side))
            {
                float low = SnapJoint(wall.Z - wall.Depth * 0.5f, side, partitions);
                float high = SnapJoint(wall.Z + wall.Depth * 0.5f, side, partitions);
                low = Math.Max(low, minZ); high = Math.Min(high, maxZ);
                if (high - low > 0.05f) intervals.Add(new Interval(low, high));
            }
            intervals.Sort((a, b) => a.Min.CompareTo(b.Min));
            var merged = new List<Interval>();
            foreach (Interval current in intervals)
            {
                if (merged.Count == 0 || current.Min > merged[merged.Count - 1].Max + 0.05f) merged.Add(current);
                else
                {
                    Interval previous = merged[merged.Count - 1];
                    previous.Max = Math.Max(previous.Max, current.Max);
                    merged[merged.Count - 1] = previous;
                }
            }
            int number = 0;
            foreach (Interval interval in merged)
                result.Walls.Add(new MinimapWallRect("Wall_V " + (side < 0 ? "Left" : "Right") + " " + (++number).ToString("00"),
                    side < 0 ? corridorLeft : corridorRight, (interval.Min + interval.Max) * 0.5f, thickness, interval.Max - interval.Min));
        }
        return result;
    }

    private static float SnapJoint(float endpoint, int side, IEnumerable<Partition> partitions)
    {
        Partition closest = partitions.Where(p => (p.Side == 0 || p.Side == side) &&
            Math.Abs(endpoint - p.Source.Z) <= p.Source.Depth * 0.5f + 0.2f)
            .OrderBy(p => Math.Abs(endpoint - p.Source.Z)).FirstOrDefault();
        return closest != null ? closest.Z : endpoint;
    }

    private static float Quarter(float value) => (float)Math.Round(value * 4, MidpointRounding.AwayFromZero) / 4;
}
