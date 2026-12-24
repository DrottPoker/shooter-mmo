namespace Mmorpg.GameService.Testing;

// The real clock, which a test can move forward.
internal sealed class SkippingClock : TimeProvider
{
    private long skipped;

    public override long GetTimestamp() => base.GetTimestamp() + Interlocked.Read(ref skipped);

    public void Skip(TimeSpan time)
    {
        Interlocked.Add(ref skipped, (long)(time.TotalSeconds * TimestampFrequency));
    }
}
