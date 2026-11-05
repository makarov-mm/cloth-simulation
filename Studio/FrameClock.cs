namespace Cloth.Studio;

/// <summary>
/// Turns wall-clock time into fixed 60 Hz simulation ticks, so physics neither speeds up with the
/// frame rate nor takes an oversized step after a stall: catch-up is capped, and time beyond the
/// cap is dropped rather than simulated.
/// </summary>
internal sealed class FrameClock
{
    public const double TickSeconds = 1.0 / 60;
    const double MaxFrameSeconds = 0.1;
    const int MaxTicksPerFrame = 6;

    double backlog;

    /// <summary>Ticks to simulate for a frame that took <paramref name="elapsed"/> seconds at the given speed.</summary>
    public int Advance(double elapsed, double speed)
    {
        if (speed <= 0)
        {
            Clear();
            return 0;
        }
        backlog += Math.Clamp(elapsed, 0, MaxFrameSeconds) * speed;
        int ticks = Math.Min(MaxTicksPerFrame, (int)Math.Floor(backlog / TickSeconds + 1e-9));
        backlog -= ticks * TickSeconds;
        if (backlog > TickSeconds)
            backlog = 0; // overloaded: fall behind wall time instead of bursting later
        return ticks;
    }

    public void Clear() => backlog = 0;
}
