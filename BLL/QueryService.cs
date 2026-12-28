using DomainModel;
using Interfaces;

namespace BLL;

public sealed class QueryService(IUnitFactory factory, IClock clock) : IQueryService
{
    internal static string Method(PaymentMethod method)
    {
        if (method == PaymentMethod.Card)
        {
            return "Карта";
        }

        return "Наличные";
    }

    static string Status(GameStatus s) => s switch
    {
        GameStatus.Active => "Идёт игра",
        GameStatus.Booked => "Бронь",
        GameStatus.Interrupted => "Прерван",
        _ => "Завершён"
    };

    public void SynchronizeSessions()
    {
        SynchronizeSessions(clock.Now);
    }

    private void SynchronizeSessions(DateTime now)
    {
        using var db = factory.Open();

        var due = db.Repo<GameSession>().All.Where(game =>
            (game.Status == GameStatus.Booked && game.StartTime <= now) ||
            (game.Status == GameStatus.Active && game.PlannedEndTime <= now));

        if (!due.Any())
        {
            return;
        }

        db.BeginWrite();

        foreach (var game in due.ToList())
        {
            game.UpdateStatus(now);
        }

        db.Commit();
    }

    public Board Dashboard()
    {
        var now = clock.Now;
        SynchronizeSessions(now);

        using var db = factory.Open();
        db.BeginRead();

        return Read(db, now);
    }

    internal static Board Read(IUnitOfWork db, DateTime now)
    {
        var zones = db.Repo<Zone>().All.OrderBy(zone => zone.Id).ToList();
        var places = db.Repo<GamingPlace>().All.OrderBy(place => place.ZoneId).ThenBy(place => place.RowNumber)
            .ThenBy(place => place.PositionNumber).ToList();
        var codes = places.ToDictionary(place => place.Id);
        var zoneNames = zones.ToDictionary(zone => zone.Id, zone => zone.Name);
        var payments = db.Repo<Payment>().All.ToDictionary(payment => payment.Id);
        var extras = payments.Values.Where(payment => payment.ForSessionId != null).ToLookup(payment => payment.ForSessionId!.Value);
        var refunds = db.Repo<Refund>().All.ToDictionary(refund => refund.SessionId, refund => refund.Amount);
        var history = db.Repo<SessionPlacement>().All.OrderBy(candidatePlacement => candidatePlacement.Id).ToList();
        var bySession = history.ToLookup(candidatePlacement => candidatePlacement.SessionId);
        var prices = db.Repo<SessionTariff>().All.ToLookup(sessionTariff => sessionTariff.SessionId);
        var games = db.Repo<GameSession>().All.OrderByDescending(game => game.Id).ToList();
        var sessions = new List<SessionRow>();

        foreach (var game in games)
        {
            // Расчёт может выполняться между обновлениями зала.
            game.UpdateStatus(now);

            var list = bySession[game.Id];
            var place = codes[list.Last().GamingPlaceId];
            string path = string.Join(" → ", list.Select(candidatePlacement => codes[candidatePlacement.GamingPlaceId].Code));
            string lines = string.Join(" + ", prices[game.Id].Select(sessionTariff =>
                $"{sessionTariff.Quantity} × {sessionTariff.DurationMinutesAtBooking} мин по {sessionTariff.UnitPriceAtBooking:0.##} ₽"));

            foreach (var payment in extras[game.Id])
            {
                lines += $"   /   Чек №{payment.Id} · {Method(payment.Method)} · {payment.Breakdown} · {payment.Amount:0.##} ₽";
            }

            var status = Status(game.Status);
            sessions.Add(new SessionRow(game.Id, game.GroupId, game.PaymentId, place.Code, zoneNames[place.ZoneId], game.StartTime,
                game.PlannedEndTime, game.ActualStartTime, game.ActualEndTime, status, game.TotalCost,
                Method(payments[game.PaymentId].Method), path, lines, refunds.GetValueOrDefault(game.Id), place.Id, game.Status, game.ClientName, game.ClientPhone)
            {
                PlaceHistoryIds = list.Select(placement => placement.GamingPlaceId).Distinct().ToArray()
            });
        }

        // Сохраняем приоритет ранее оформленных броней при переходе со старых правил.
        var upcoming = sessions.Where(session => session.State is GameStatus.Booked or GameStatus.Active || session.ActualStart != null).ToLookup(session => session.PlaceId);
        sessions = sessions.Select(session => session with
        {
            NextStart = upcoming[session.PlaceId]
                .Where(nextSession => nextSession.Start >= session.End)
                .Min(nextSession => (DateTime?)nextSession.Start)
        }).ToList();
        var pending = sessions.Where(session => session.State is GameStatus.Active or GameStatus.Booked).ToLookup(session => session.PlaceId);
        var rows = places.Select(place =>
        {
            var live = pending[place.Id].FirstOrDefault(session => session.State == GameStatus.Active);

            if (live == null)
            {
                live = pending[place.Id].FirstOrDefault(session => session.Start <= now && now < session.End);
            }

            var previous = sessions.Where(session => session.PlaceId == place.Id && session.ActualEnd != null &&
                            session.ActualStart != null && session.Timing.ReadyAt > now).MaxBy(session => session.ActualEnd);
            var current = live;

            if (current == null)
            {
                current = previous;
            }

            var next = pending[place.Id].Where(session => session.Start > now).OrderBy(session => session.Start).FirstOrDefault();
            string state = "Свободно";
            string tone = "free";

            if (!place.IsOperational)
            {
                state = "Ремонт";
                tone = "fault";
            }
            else if (live != null)
            {
                state = live.Status;
                tone = "busy";

                if (live.State == GameStatus.Booked)
                {
                    tone = "held";
                }
            }
            else if (previous != null)
            {
                state = "Занято";
                tone = "busy";
            }

            return new PlaceRow(place, zoneNames[place.ZoneId], state, current?.Timing.ReadyAt, next?.Start, current?.Id, tone);
        }).ToList();
        var incidents = db.Repo<Incident>().All.OrderByDescending(incident => incident.Id).ToList().Select(incident =>
        {
            string result = "Без сеанса";

            if (incident.SessionId is int sessionId)
            {
                var replacement = bySession[sessionId].FirstOrDefault(placement =>
                    placement.GamingPlaceId != incident.GamingPlaceId && placement.StartTime >= incident.OccurredAt);

                if (replacement != null)
                {
                    result = "Пересадка: " + codes[replacement.GamingPlaceId].Code;
                }
                else
                {
                    result = $"Возврат {refunds.GetValueOrDefault(sessionId):N2} ₽";
                }
            }

            return new IncidentRow(incident.GamingPlaceId, codes[incident.GamingPlaceId].Code, incident.SessionId,
                incident.OccurredAt, incident.Description, incident.ResolvedAt, result);
        }).ToList();

        return new Board(zones, rows, db.Repo<Tariff>().All.OrderBy(tariff => tariff.ZoneId).ThenBy(tariff => tariff.DurationMinutes).ToList(),
            sessions, incidents);
    }

    public Report BuildReport(DateTime from, DateTime until)
    {
        if (from >= until)
        {
            throw new ClubException("Проверьте границы периода.");
        }

        var now = clock.Now;
        SynchronizeSessions(now);

        using var db = factory.Open();
        db.BeginRead();

        return ReportBuilder.Build(db, from, until, now);
    }
}
