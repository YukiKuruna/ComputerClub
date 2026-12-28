namespace DomainModel;

// Конец оплаты, предел бесплатной игры и первая доступная минута — разные границы.
public readonly record struct SessionTiming(DateTime PaidUntil, DateTime GraceUntil, DateTime ReadyAt)
{
    public const int Preparation = 10;

    public static int GraceMinutes(TimeSpan paid) => paid.TotalMinutes switch
    {
        < 30 => 5,
        < 60 => 10,
        < 120 => 15,
        _ => 30
    };

    public static SessionTiming For(DateTime start, DateTime end)
    {
        var graceEnd = end.AddMinutes(GraceMinutes(end - start));

        return new SessionTiming(end, graceEnd, graceEnd.AddMinutes(Preparation));
    }

    // В старой базе две уже оплаченные брони могут стоять ближе нового интервала.
    public SessionTiming Before(DateTime next)
    {
        if (next >= ReadyAt)
        {
            return this;
        }

        var graceEnd = next.AddMinutes(-Preparation);

        if (graceEnd < PaidUntil)
        {
            graceEnd = PaidUntil;
        }

        return new SessionTiming(PaidUntil, graceEnd, next);
    }

    public static int MaxExtension(DateTime start, DateTime end, DateTime next)
    {
        // При переходе через 30, 60 и 120 минут меняется и льгота.
        int max = Math.Min(1440, (int)Math.Floor((next - end).TotalMinutes));

        while (max > 0 && For(start, end.AddMinutes(max)).ReadyAt > next)
        {
            max--;
        }

        return Math.Max(0, max);
    }
}
