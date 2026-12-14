namespace OpenBlock.World;

public sealed class WorldClock
{
    public const double SecondsPerDay = 900;
    public double Days { get; private set; } = 9.0 / 24;
    public int DayNumber => (int)Days + 1;
    public double Phase => Days - Math.Floor(Days);
    public int Minute => Math.Min(1439, (int)(Phase * 1440 + 1e-7));
    public float SunAngle => (float)((Phase - .25) * Math.Tau);

    public void Advance(double seconds) => Days += seconds / SecondsPerDay;

    public void Rest()
    {
        // Daytime rests end at sunset. Evening and night rests end at sunrise.
        double morning = Math.Floor(Days) + 7.0 / 24;
        double evening = morning + .5;
        Days = Days < morning ? morning : Days < evening ? evening : morning + 1;
    }

    internal void Restore(double days)
    {
        if (!double.IsFinite(days) || days < 0 || days > 100_000_000)
            throw new InvalidDataException("Invalid world clock.");
        Days = days;
    }
}
