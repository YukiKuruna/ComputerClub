using DomainModel;

namespace Desktop.ViewModels;

internal static class SessionText
{
    // Оформление «Сейчас» сохраняет секунды, будущие брони вводятся с точностью до минуты.
    public static string Time(DateTime value)
    {
        if (value.Ticks % TimeSpan.TicksPerMinute == 0)
        {
            return value.ToString("dd.MM HH:mm");
        }

        return value.ToString("dd.MM HH:mm:ss");
    }

    public static string Schedule(SessionTiming timing, string separator = "   ·   ")
    {
        string text = "Оплачено до " + Time(timing.PaidUntil);

        if (timing.GraceUntil > timing.PaidUntil)
        {
            text += separator + "Доиграть до " + Time(timing.GraceUntil);
        }

        return text + separator + "Место доступно с " + Time(timing.ReadyAt);
    }
}
