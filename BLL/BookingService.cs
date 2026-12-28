using DomainModel;
using Interfaces;

namespace BLL;

public sealed class BookingService(IUnitFactory factory, IClock clock) : IBookingService
{
    // Предварительный расчёт по снимку зала. В Book проверяем всё заново в транзакции.
    public Preview Preview(Board board, Request request)
    {
        if (request.Start < clock.Now.AddMinutes(-1))
        {
            return new Preview(null, [], "Это время уже прошло. Выберите более позднее время или нажмите «Сейчас».");
        }

        if (request.Minutes is < 1 or > 1440 || request.Start > DateTime.MaxValue.AddMinutes(-request.Minutes - 180))
        {
            return new Preview(null, [], "Проверьте дату и длительность (1–1440 мин).");
        }

        var now = clock.Now;
        var end = request.Start.AddMinutes(request.Minutes);
        SessionRow? game = null;

        if (request.AfterSessionId is int id)
        {
            game = board.Sessions.FirstOrDefault(session => session.Id == id);

            if (game == null || game.State is not (GameStatus.Active or GameStatus.Booked) ||
                game.End != request.Start || game.End <= now || request.Count != 1)
            {
                return new Preview(null, [], "Сеанс уже завершён или изменился. Обновите журнал.");
            }
        }

        var sessionStart = request.Start;

        if (game != null)
        {
            sessionStart = game.Start;
        }

        var timing = SessionTiming.For(sessionStart, end);
        var conflicts = Selection.Conflicts(board, request.Start, timing.ReadyAt, game?.Id);

        if (game != null && conflicts.TryGetValue(game.PlaceId, out var next))
        {
            int max = SessionTiming.MaxExtension(game.Start, game.End, next.Start);
            string limit = "Продление невозможно.";

            if (max > 0)
            {
                limit = $"Можно продлить максимум на {max} мин.";
            }

            return new Preview(null, conflicts, $"{game.Code}: следующая бронь с {next.Start:dd.MM HH:mm}. {limit}");
        }

        int? fixedSeat = game?.PlaceId;
        var available = board.Places.Select(placeRow => placeRow.Place)
            .Where(place => place.ZoneId == request.ZoneId && place.IsOperational && !conflicts.ContainsKey(place.Id) &&
                (fixedSeat == null || fixedSeat == place.Id)).ToList();

        if (request.Count < 1 || request.Count > available.Count)
        {
            if (fixedSeat != null)
            {
                return new Preview(null, conflicts, "До следующей брони недостаточно времени.");
            }

            return new Preview(null, conflicts,
                $"Свободно на весь период: {available.Count}. Измените зону, время или число игроков.");
        }

        var prices = board.Tariffs.Where(tariff => tariff.ZoneId == request.ZoneId).ToList();
        var lines = Selection.TryCheapest(prices, request.Minutes, out var error, request.Start, request.PackageId);

        if (lines == null)
        {
            return new Preview(null, conflicts, error);
        }

        return new Preview(new Offer(request, available, Selection.Neighbours(available, request.Count), lines), conflicts, "");
    }

    private Offer Calculate(IUnitOfWork db, Request request)
    {
        var preview = Preview(QueryService.Read(db, clock.Now), request);

        if (preview.Offer == null)
        {
            throw new ClubException(preview.Error);
        }

        return preview.Offer;
    }

    public Offer Calculate(Request request)
    {
        using var db = factory.Open();
        db.BeginRead();

        return Calculate(db, request);
    }

    public Receipt Book(Offer quote, int[] selected, PaymentMethod method, bool confirmed)
    {
        if (!confirmed)
        {
            throw new ClubException("Платёж не подтверждён.");
        }

        var request = quote.Request;

        using var db = factory.Open();
        db.BeginWrite();
        var current = Calculate(db, request);

        if (!current.Lines.SequenceEqual(quote.Lines))
        {
            throw new ClubException("Изменились тарифы. Выполните расчёт заново.");
        }

        if (selected.Length != request.Count || selected.Distinct().Count() != request.Count ||
                    selected.Except(current.Available.Select(candidatePlace => candidatePlace.Id)).Any())
        {
            throw new ClubException("Проверьте количество мест и их доступность. Обновите расчёт.");
        }

        var now = clock.Now;
        var contact = request.Contact;

        if (contact == null)
        {
            contact = new BookingContact();
        }

        if (request.AfterSessionId == null && contact.Validate(request.Start > now) is string issue)
        {
            throw new ClubException(issue);
        }

        var payment = new Payment { PaidAt = now, Method = method, Amount = current.Total };
        db.Repo<Payment>().Add(payment);

        if (request.AfterSessionId is int existing)
        {
            var game = db.Repo<GameSession>().Get(existing);
            var place = Last(db, existing);
            game.TotalCost += payment.Amount;
            game.PlannedEndTime = request.Start.AddMinutes(request.Minutes);
            place.EndTime = game.PlannedEndTime;
            payment.ForSessionId = existing;
            payment.ExtraMinutes = request.Minutes;
            payment.Breakdown = "Продление: " + string.Join(" + ", current.Lines.Select(priceLine =>
                $"{priceLine.Quantity} × {priceLine.Minutes} мин по {priceLine.Price:0.##} ₽"));
            db.Commit();

            return new Receipt(payment.Id, [existing], payment.Amount);
        }

        ClientGroup? group = null;

        if (request.Count > 1)
        {
            group = new ClientGroup { MemberCount = request.Count, RegisteredAt = now };
            db.Repo<ClientGroup>().Add(group);
        }

        db.Save(); // получаем идентификаторы, транзакция остаётся открытой
        string? clientName = null;

        if (!string.IsNullOrWhiteSpace(contact.Name))
        {
            clientName = contact.Name.Trim();
        }

        var ids = new List<int>();

        foreach (int place in selected)
        {
            var game = new GameSession
            {
                StartTime = request.Start,
                PlannedEndTime = request.Start.AddMinutes(request.Minutes),
                ClientName = clientName,
                ClientPhone = contact.NormalizedPhone,
                PaymentId = payment.Id,
                GroupId = group?.Id,
                TotalCost = current.PerPerson
            };

            if (request.Start <= now)
            {
                game.Start(now);
            }

            db.Repo<GameSession>().Add(game);
            db.Save();
            ids.Add(game.Id);
            db.Repo<SessionPlacement>().Add(new SessionPlacement
            {
                SessionId = game.Id,
                GamingPlaceId = place,
                StartTime = request.Start,
                EndTime = game.PlannedEndTime
            });

            foreach (var line in current.Lines)
            {
                db.Repo<SessionTariff>().Add(new SessionTariff
                {
                    SessionId = game.Id,
                    TariffId = line.Id,
                    Quantity = line.Quantity,
                    UnitPriceAtBooking = line.Price,
                    DurationMinutesAtBooking = line.Minutes
                });
            }
        }

        db.Commit();

        return new Receipt(payment.Id, ids, current.Total);
    }

    static SessionPlacement Last(IUnitOfWork db, int id) => db.Repo<SessionPlacement>().All
        .Where(placement => placement.SessionId == id).OrderByDescending(placement => placement.Id).First();

    public void Finish(int id)
    {
        using var db = factory.Open();
        db.BeginWrite();
        var game = db.Repo<GameSession>().Get(id);

        var now = clock.Now;
        game.UpdateStatus(now);

        if (game.Status != GameStatus.Active)
        {
            throw new ClubException("Игра уже завершена или не началась.");
        }

        game.Finish(now);
        Last(db, id).EndTime = game.ActualEndTime!.Value;
        db.Commit();
    }
}
