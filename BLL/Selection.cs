using DomainModel;
using Interfaces;

namespace BLL;

public static class Selection
{
    public static List<PriceLine> Cheapest(List<Tariff> tariffs, int minutes)
    {
        var result = TryCheapest(tariffs, minutes, out string error);

        if (result == null)
        {
            throw new ClubException(error);
        }

        return result;
    }

    // Стоимости в масштабе ×60: остаток по часовой ставке округляется один раз.
    public static List<PriceLine>? TryCheapest(List<Tariff> tariffs, int minutes, out string error,
        DateTime? start = null, int? packageId = null)
    {
        error = "";

        if (minutes is < 1 or > 1440)
        {
            error = "Укажите 1–1440 минут.";

            return null;
        }

        var active = tariffs.Where(candidateTariff => candidateTariff.IsActive && candidateTariff.DurationMinutes > 0).OrderBy(candidateTariff => candidateTariff.Id).ToList();
        bool Allowed(Tariff currentTariff, int offset) => !currentTariff.NightOnly ||
            start?.AddMinutes(offset).TimeOfDay == TimeSpan.FromHours(23);

        if (packageId != null)
        {
            var currentTariff = active.FirstOrDefault(candidateTariff => candidateTariff.Id == packageId && candidateTariff.DurationMinutes == minutes);

            if (currentTariff == null)
            {
                error = "Пакет недоступен. Выберите другой тариф.";

                return null;
            }

            if (!Allowed(currentTariff, 0))
            {
                error = "Ночной пакет действует с 23:00 до 08:00.";

                return null;
            }

            return [new PriceLine(currentTariff.Id, currentTariff.Name, minutes, currentTariff.Price, 1)];
        }

        // Для каждой длительности запоминаем минимальную цену и последний выбранный тариф.
        var minimumCost = new decimal?[minutes + 1];
        var lastTariff = new Tariff?[minutes + 1];
        minimumCost[0] = 0;

        for (int duration = 1; duration <= minutes; duration++)
        {
            foreach (var tariff in active)
            {
                // Часовой тариф можно купить по одной минуте. Пакет покупается целиком.
                bool hourly = tariff.DurationMinutes == 60;
                int addedMinutes = tariff.DurationMinutes;
                decimal addedCost = tariff.Price * 60;

                if (hourly)
                {
                    addedMinutes = 1;
                    addedCost = tariff.Price;
                }

                int previousDuration = duration - addedMinutes;

                if (previousDuration < 0 || !minimumCost[previousDuration].HasValue)
                {
                    continue;
                }

                if (!Allowed(tariff, previousDuration))
                {
                    continue;
                }

                decimal candidateCost = minimumCost[previousDuration].GetValueOrDefault() + addedCost;
                bool firstOption = !minimumCost[duration].HasValue;
                bool cheaper = candidateCost < minimumCost[duration];
                bool packageAtSamePrice = candidateCost == minimumCost[duration] && !hourly;

                if (firstOption || cheaper || packageAtSamePrice)
                {
                    minimumCost[duration] = candidateCost;
                    lastTariff[duration] = tariff;
                }
            }
        }

        if (lastTariff[minutes] == null)
        {
            error = "Нет подходящего тарифа. Проверьте часовую ставку зоны.";

            return null;
        }

        // Идём от запрошенного времени к нулю, восстанавливая состав покупки.
        var usedTariffs = new List<Tariff>();
        int remainingMinutes = minutes;

        while (remainingMinutes > 0)
        {
            var tariff = lastTariff[remainingMinutes]!;
            usedTariffs.Add(tariff);

            if (tariff.DurationMinutes == 60)
            {
                remainingMinutes--;
            }
            else
            {
                remainingMinutes -= tariff.DurationMinutes;
            }
        }

        var priceLines = new List<PriceLine>();
        var groups = usedTariffs.GroupBy(tariff => tariff.Id)
            .OrderByDescending(group => group.First().DurationMinutes);

        foreach (var group in groups)
        {
            var tariff = group.First();
            int quantity = group.Count();

            if (tariff.DurationMinutes == 60)
            {
                decimal price = PerMinute(tariff.Price, quantity);
                priceLines.Add(new PriceLine(tariff.Id, "По часовой ставке", quantity, price, 1));
            }
            else
            {
                priceLines.Add(new PriceLine(tariff.Id, tariff.Name, tariff.DurationMinutes, tariff.Price, quantity));
            }
        }

        return priceLines;
    }

    public static decimal PerMinute(decimal rate, int minutes) =>
        Math.Round(rate * minutes / 60m, 2, MidpointRounding.AwayFromZero);

    public static List<int> Neighbours(List<GamingPlace> free, int count)
    {
        if (count < 1 || count > free.Count)
        {
            throw new ClubException("Свободных мест на весь период недостаточно.");
        }

        var ordered = free.OrderBy(place => place.RowNumber).ThenBy(place => place.PositionNumber).ToList();

        for (int firstIndex = 0; firstIndex <= ordered.Count - count; firstIndex++)
        {
            var firstPlace = ordered[firstIndex];
            var lastPlace = ordered[firstIndex + count - 1];

            bool sameRow = firstPlace.RowNumber == lastPlace.RowNumber;
            bool noGaps = lastPlace.PositionNumber - firstPlace.PositionNumber == count - 1;

            if (sameRow && noGaps)
            {
                return ordered.Skip(firstIndex).Take(count).Select(place => place.Id).ToList();
            }
        }

        // Если сплошного ряда нет, ищем место с минимальной суммой расстояний до соседей.
        var centre = ordered.MinBy(candidate => ordered
            .Select(neighbour => Distance(candidate, neighbour))
            .Order()
            .Take(count)
            .Sum())!;

        return ordered.OrderBy(place => Distance(centre, place))
            .Take(count)
            .Select(place => place.Id)
            .ToList();
    }

    private static int Distance(GamingPlace firstPlace, GamingPlace secondPlace)
    {
        int positionDifference = Math.Abs(firstPlace.PositionNumber - secondPlace.PositionNumber);
        int rowDifference = Math.Abs(firstPlace.RowNumber - secondPlace.RowNumber);

        return positionDifference + 2 * rowDifference;
    }

    // Сравниваем интервалы вместе со временем на доигровку и подготовку.
    // Ровно в ReadyAt уже можно начинать новую игру.
    public static Dictionary<int, SessionRow> Conflicts(Board board, DateTime start, DateTime readyAt, int? exceptId = null)
    {
        return board.Sessions.Where(session => session.Id != exceptId && session.Start < readyAt &&
                (session.State is GameStatus.Active or GameStatus.Booked || session.ActualStart != null) &&
                start < session.Timing.ReadyAt)
            .OrderBy(session => session.Start).GroupBy(session => session.PlaceId).ToDictionary(group => group.Key, group => group.First());
    }
}
