using DomainModel;
using Interfaces;

namespace BLL;

public sealed class IncidentService(IUnitFactory factory, IClock clock) : IIncidentService
{
    private FailurePlan Find(IUnitOfWork db, int placeId, DateTime now)
    {
        var place = db.Repo<GamingPlace>().Get(placeId);
        var zone = db.Repo<Zone>().Get(place.ZoneId);
        var board = QueryService.Read(db, now);
        var current = db.Repo<SessionPlacement>().All.Where(placement => placement.GamingPlaceId == placeId &&
            placement.EndTime > now && placement.EndTime > placement.StartTime).OrderBy(placement => placement.StartTime).FirstOrDefault();

        if (current == null)
        {
            if (!place.IsOperational)
            {
                throw new ClubException("Поломка уже зарегистрирована.");
            }

            return new FailurePlan(placeId, null, [], 0);
        }

        var game = db.Repo<GameSession>().Get(current.SessionId);
        var start = now;

        if (current.StartTime > now)
        {
            start = current.StartTime;
        }

        // При пересадке сохраняется льгота по всей оплаченной игре, а не только по остатку.
        var readyAt = SessionTiming.For(game.StartTime, game.PlannedEndTime).ReadyAt;
        var busy = Selection.Conflicts(board, start, readyAt, game.Id);
        List<GamingPlace> Free(int zoneId) => board.Places.Select(placeRow => placeRow.Place)
            .Where(candidatePlace => candidatePlace.ZoneId == zoneId && candidatePlace.Id != placeId && candidatePlace.IsOperational && !busy.ContainsKey(candidatePlace.Id)).ToList();
        var options = Free(zone.Id);

        if (options.Count == 0 && zone.Kind == ZoneKind.Standard)
        {
            var vip = db.Repo<Zone>().All.Where(candidateZone => candidateZone.Kind == ZoneKind.Vip).ToList();

            foreach (var currentZone in vip)
            {
                options.AddRange(Free(currentZone.Id));
            }
        }

        decimal money = 0;

        if (options.Count == 0)
        {
            money = CalculateRefund(game, now);
        }

        return new FailurePlan(placeId, game.Id, options, money);
    }

    public static decimal CalculateRefund(GameSession game, DateTime now)
    {
        decimal total = (game.PlannedEndTime - game.StartTime).Ticks;
        decimal left = (game.PlannedEndTime - now).Ticks;

        return Math.Round(game.TotalCost * Math.Clamp(left / total, 0m, 1m), 2, MidpointRounding.AwayFromZero);
    }

    public FailurePlan Check(int placeId)
    {
        using var db = factory.Open();
        db.BeginRead();

        return Find(db, placeId, clock.Now);
    }

    public decimal Register(FailurePlan plan, int? targetId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
        {
            throw new ClubException("Укажите причину неисправности.");
        }

        using var db = factory.Open();
        db.BeginWrite();
        var now = clock.Now;
        var real = Find(db, plan.PlaceId, now);

        if (real.SessionId != plan.SessionId || real.Alternatives.Any() != targetId.HasValue ||
            (targetId.HasValue && !real.Alternatives.Any(candidatePlace => candidatePlace.Id == targetId)))
        {
            throw new ClubException("Доступность изменилась. Выполните подбор повторно.");
        }

        var place = db.Repo<GamingPlace>().Get(plan.PlaceId);
        place.IsOperational = false;
        db.Repo<Incident>().Add(new Incident
        {
            OccurredAt = now,
            Description = reason.Trim(),
            GamingPlaceId = plan.PlaceId,
            SessionId = real.SessionId
        });

        if (real.SessionId is int id)
        {
            var game = db.Repo<GameSession>().Get(id);
            var old = db.Repo<SessionPlacement>().All.Where(placement => placement.SessionId == id)
                .OrderByDescending(placement => placement.Id).First();
            var cut = now;

            if (now < old.StartTime)
            {
                cut = old.StartTime;
            }

            old.EndTime = cut;

            if (targetId.HasValue)
            {
                db.Repo<SessionPlacement>().Add(new SessionPlacement
                {
                    SessionId = id,
                    GamingPlaceId = targetId.Value,
                    StartTime = cut,
                    EndTime = game.PlannedEndTime
                });
            }
            else
            {
                if (game.Status == GameStatus.Booked)
                {
                    game.Status = GameStatus.Interrupted;
                    game.ActualEndTime = cut;
                }
                else
                {
                    game.Finish(now, true);
                }

                if (db.Repo<Refund>().All.Any(refund => refund.SessionId == id))
                {
                    throw new ClubException("Возврат уже оформлен.");
                }

                if (real.Refund > 0)
                {
                    db.Repo<Refund>().Add(new Refund
                    {
                        SessionId = id,
                        RefundedAt = now,
                        Amount = real.Refund,
                        Reason = reason.Trim()
                    });
                }
            }
        }

        db.Commit();

        return real.Refund;
    }

    public void Repair(int placeId)
    {
        using var db = factory.Open();
        db.BeginWrite();
        var place = db.Repo<GamingPlace>().Get(placeId);

        if (place.IsOperational)
        {
            throw new ClubException("Место уже исправно.");
        }

        place.IsOperational = true;

        foreach (var row in db.Repo<Incident>().All.Where(incident => incident.GamingPlaceId == placeId && incident.ResolvedAt == null))
        {
            row.ResolvedAt = clock.Now;
        }

        db.Commit();
    }
}
