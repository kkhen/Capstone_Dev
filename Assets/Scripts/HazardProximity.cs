using System;

/// <summary>Horizontal distances in metres, independent of camera height or physical steps.</summary>
internal static class HazardProximity
{
    public static float DistanceSquared(float ax, float az, float bx, float bz)
    {
        float x = ax - bx, z = az - bz;
        return x * x + z * z;
    }

    public static float SegmentDistanceSquared(float px, float pz, float ax, float az, float bx, float bz)
    {
        float dx = bx - ax, dz = bz - az;
        float length = dx * dx + dz * dz;
        float t = length > 0.000001f ? Math.Max(0, Math.Min(1, ((px - ax) * dx + (pz - az) * dz) / length)) : 0;
        return DistanceSquared(px, pz, ax + t * dx, az + t * dz);
    }

    public static bool WithinRange(float distanceSquared, float warningDistance, float exitBuffer, bool alreadyShowing)
    {
        float radius = Math.Max(0, warningDistance) + (alreadyShowing ? Math.Max(0, exitBuffer) : 0);
        return distanceSquared <= radius * radius;
    }
}
