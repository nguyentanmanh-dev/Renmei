namespace Renmei.Integration.Tests.Infrastructure;

public sealed class AdjustableTimeProvider(DateTimeOffset initialUtcNow) : TimeProvider
{
    private long _utcTicks = initialUtcNow.UtcDateTime.Ticks;

    public override DateTimeOffset GetUtcNow()
        => new(Interlocked.Read(ref _utcTicks), TimeSpan.Zero);

    public void SetUtcNow(DateTimeOffset value)
        => Interlocked.Exchange(ref _utcTicks, value.UtcDateTime.Ticks);

    public void Advance(TimeSpan delta)
    {
        while (true)
        {
            var current = Interlocked.Read(ref _utcTicks);
            var updated = current + delta.Ticks;
            if (Interlocked.CompareExchange(ref _utcTicks, updated, current) == current)
            {
                return;
            }
        }
    }
}
