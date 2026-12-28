using DomainModel;
using Interfaces;

namespace BLL;

// Одна и та же выборка используется на экране и при выгрузке.
internal static class ReportBuilder
{
    static readonly string[] Names = ["Понедельник", "Вторник", "Среда", "Четверг", "Пятница", "Суббота", "Воскресенье"];
    static int Weekday(DateTime date) => ((int)date.DayOfWeek + 6) % 7;

    public static Report Build(IUnitOfWork db, DateTime from, DateTime until, DateTime now)
    {
        if ((until - from).TotalDays > 3660)
        {
            throw new ClubException("Выберите период не более 10 лет.");
        }

        bool InPeriod(DateTime date) => date >= from && date < until && date <= now;
        var end = until;

        if (end > now)
        {
            end = now;
        }

        var zones = db.Repo<Zone>().All.OrderBy(candidateZone => candidateZone.Id).ToList();
        var names = zones.ToDictionary(candidateZone => candidateZone.Id, candidateZone => candidateZone.Name);
        var seats = db.Repo<GamingPlace>().All.ToDictionary(place => place.Id);
        var games = db.Repo<GameSession>().All.ToDictionary(candidateGame => candidateGame.Id);
        var placements = db.Repo<SessionPlacement>().All.OrderBy(placement => placement.Id).ToList();
        var original = placements.GroupBy(placement => placement.SessionId)
            .ToDictionary(candidateGroup => candidateGroup.Key, candidateGroup => seats[candidateGroup.First().GamingPlaceId]);
        var payments = db.Repo<Payment>().All.ToDictionary(candidatePayment => candidatePayment.Id);
        var byPayment = games.Values.OrderBy(candidateGame => candidateGame.Id).ToLookup(candidateGame => candidateGame.PaymentId);
        var money = new List<MoneyRow>();

        // У группы один платёж в одной зоне. Бесплатная пересадка не переносит оплату.
        void Add(DateTime time, Payment payment, decimal amount, List<GameSession> sessions)
        {
            var zone = names[original[sessions.First().Id].ZoneId];
            string operation = "Оплата";

            if (amount < 0)
            {
                operation = "Возврат";
            }
            else if (payment.ForSessionId != null)
            {
                operation = "Продление";

                if (payment.Metered)
                {
                    operation = "Поминутно";
                }

                operation += $" · {payment.ExtraMinutes} мин";
            }

            money.Add(new MoneyRow(time, operation, QueryService.Method(payment.Method), payment.Id, amount, zone,
                string.Join(", ", sessions.Select(candidateGame => candidateGame.Id)),
                string.Join(", ", sessions.Select(candidateGame => original[candidateGame.Id].Code))));
        }

        foreach (var currentPayment in payments.Values.Where(candidatePayment => InPeriod(candidatePayment.PaidAt)))
        {
            if (currentPayment.ForSessionId is int sessionId)
            {
                Add(currentPayment.PaidAt, currentPayment, currentPayment.Amount, [games[sessionId]]);
            }
            else
            {
                Add(currentPayment.PaidAt, currentPayment, currentPayment.Amount, byPayment[currentPayment.Id].ToList());
            }
        }

        foreach (var refund in db.Repo<Refund>().All.Where(refund => refund.RefundedAt >= from && refund.RefundedAt < until && refund.RefundedAt <= now))
        {
            var game = games[refund.SessionId];
            Add(refund.RefundedAt, payments[game.PaymentId], -refund.Amount, [game]);
        }

        // Для загрузки важны фактические места. Делим игру на части в полночь.
        var zoneTime = new Dictionary<int, decimal>();
        var dayTime = new Dictionary<DateTime, decimal>();
        var starts = games.Values.Where(candidateGame => candidateGame.ActualStartTime is DateTime date && InPeriod(date)).ToList();

        foreach (var placement in placements)
        {
            var game = games[placement.SessionId];

            if (game.ActualStartTime is not DateTime start)
            {
                continue;
            }

            var left = new[] { from, placement.StartTime, start }.Max();
            var finish = placement.EndTime;
            var right = new[] { end, finish, game.ActualEndTime.GetValueOrDefault(end) }.Min();

            if (left >= right)
            {
                continue;
            }

            int zone = seats[placement.GamingPlaceId].ZoneId;
            zoneTime[zone] = zoneTime.GetValueOrDefault(zone) + Hours(left, right);

            while (left < right)
            {
                var boundary = left.Date.AddDays(1);
                var cut = boundary;

                if (cut > right)
                {
                    cut = right;
                }

                dayTime[left.Date] = dayTime.GetValueOrDefault(left.Date) + Hours(left, cut);
                left = cut;
            }
        }

        var load = new List<LoadRow>();
        var zoneMoney = money.ToLookup(candidateOperation => candidateOperation.Zone);

        foreach (var currentZone in zones)
        {
            int count = seats.Values.Count(place => place.ZoneId == currentZone.Id);
            decimal hours = zoneTime.GetValueOrDefault(currentZone.Id);
            decimal capacity = count * Hours(from, end);
            var totals = Totals(zoneMoney[currentZone.Name]);
            decimal loadPercent = 0;

            if (capacity > 0)
            {
                loadPercent = Math.Round(hours * 100 / capacity, 2);
            }

            load.Add(new LoadRow(currentZone.Name, count, Math.Round(hours, 2), loadPercent,
                starts.Count(candidateGame => original[candidateGame.Id].ZoneId == currentZone.Id), totals.Checks, totals.Paid, totals.Returned));
        }

        var days = new List<DayRow>();
        var dayMoney = money.ToLookup(candidateOperation => candidateOperation.Time.Date);
        var dayStarts = starts.ToLookup(candidateGame => candidateGame.ActualStartTime!.Value.Date);

        for (DateTime date = from.Date; date < until && date <= now; date = date.AddDays(1))
        {
            var totals = Totals(dayMoney[date]);
            days.Add(new DayRow(date, Names[Weekday(date)], dayStarts[date].Count(), Math.Round(dayTime.GetValueOrDefault(date), 2),
                totals.Checks, totals.Paid, totals.Returned));
        }

        var week = new List<WeekRow>();

        foreach (var name in Names)
        {
            var group = days.Where(dayRow => dayRow.Weekday == name).ToList();
            week.Add(new WeekRow(name, group.Count, group.Sum(dayRow => dayRow.Sessions),
                Math.Round(group.Sum(dayRow => dayTime.GetValueOrDefault(dayRow.Date)), 2),
                group.Sum(dayRow => dayRow.Checks), group.Sum(dayRow => dayRow.Paid), group.Sum(dayRow => dayRow.Returned)));
        }

        return new Report(from, until, now, starts.Count, load.OrderByDescending(zoneLoad => zoneLoad.Net).ToList(),
            money.OrderByDescending(candidateOperation => candidateOperation.Time).ToList(), days, week);
    }

    static decimal Hours(DateTime left, DateTime right) => (right - left).Ticks / (decimal)TimeSpan.TicksPerHour;
    static (int Checks, decimal Paid, decimal Returned) Totals(IEnumerable<MoneyRow> rows) =>
        (rows.Count(operation => operation.Amount > 0), rows.Where(operation => operation.Amount > 0).Sum(operation => operation.Amount),
            -rows.Where(operation => operation.Amount < 0).Sum(operation => operation.Amount));
}
