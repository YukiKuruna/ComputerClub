using Bootstrapper;
using DomainModel;
using Interfaces;
using Microsoft.Extensions.DependencyInjection;
using NUnit.Framework;

namespace Tests;

public class DatabaseTests
{
    private class Clock : IClock
    {
        public DateTime Now { get; set; } = new DateTime(2026, 12, 26, 14, 0, 0);
    }

    [Test]
    public void FullScenario()
    {
        string? text = Environment.GetEnvironmentVariable("CLUB_TEST_CONNECTION");

        if (text == null)
        {
            Assert.Ignore("Нужна отдельная пустая PostgreSQL БД. См. README.");
        }

        if (!text.Contains("Database=club_test_", StringComparison.OrdinalIgnoreCase))
        {
            Assert.Fail("Имя тестовой БД должно начинаться с club_test_");
        }

        var clock = new Clock();

        using var root = Composition.Create(text, true, clock);
        var book = root.GetRequiredService<IBookingService>();
        var incidents = root.GetRequiredService<IIncidentService>();
        var query = root.GetRequiredService<IQueryService>();
        var catalog = root.GetRequiredService<ICatalogService>();
        var board = query.Dashboard();
        Assert.That(board.Places.Count, Is.EqualTo(39));
        var zone = board.Zones.Single(candidateZone => candidateZone.Kind == ZoneKind.Standard);
        int Seat(string code) => board.Places.Single(placeRow => placeRow.Code == code).Id;
        var user = new Desktop.ViewModels.Workspace(query, Moq.Mock.Of<Desktop.ViewModels.IDialogService>(), Composition.Error);
        var bookingModel = new Desktop.ViewModels.BookingViewModel(user, book);
        user.Reload().GetAwaiter().GetResult();
        bookingModel.Day = new[] { clock.Now.Date, DateTime.Today }.Max().AddDays(10);
        bookingModel.Time = "12:00";
        bookingModel.Choose.Execute(bookingModel.Packages.Single(p => p.Package!.NightOnly));
        Assert.That(bookingModel.Time, Is.EqualTo("23:00"));
        Assert.That(bookingModel.Packages.Single(p => p.Active).HasDiscount, Is.True);
        Assert.That(bookingModel.Ready, Is.True);
        bookingModel.Choose.Execute(bookingModel.Hours.First());
        Assert.That(bookingModel.Packages.Any(x => x.Active), Is.False);
        bookingModel.Minutes = "210";
        Assert.That(bookingModel.Packages.Single(p => p.Active).Minutes, Is.EqualTo(180));
        Assert.That(bookingModel.Breakdown.Select(x => x.Amount), Is.EqualTo(new[] { 500m, 100m }));
        Assert.That(bookingModel.CanPay, Is.False);
        bookingModel.ClientName = "Егор";
        bookingModel.ClientPhone = "+7 (900) 000-00-01";
        Assert.That(bookingModel.CanPay, Is.True);
        var request = new Request(zone.Id, clock.Now, 360, 3);
        var preview = book.Preview(board, request);
        Assert.That(preview.Conflicts[Seat("PC-10")].State, Is.EqualTo(GameStatus.Booked));
        var shortGame = book.Preview(board, request with
        {
            Minutes = 60
        });
        Assert.That(shortGame.Conflicts.ContainsKey(Seat("PC-10")), Is.False);
        Assert.That(book.Preview(board, request with
        {
            Minutes = 210
        }).Offer!.PerPerson, Is.EqualTo(600m));
        var quote = book.Calculate(request);
        Assert.That(preview.Offer!.Suggested, Is.EqualTo(quote.Suggested));
        Assert.That(preview.Offer.Total, Is.EqualTo(quote.Total));
        Assert.That(quote.Total, Is.EqualTo(2700));
        Assert.That(quote.Suggested, Is.EqualTo(new[] { Seat("PC-03"), Seat("PC-04"), Seat("PC-05") }));
        Assert.Throws<ClubException>(() => book.Book(quote, quote.Suggested.ToArray(), PaymentMethod.Card, false));
        var before = query.BuildReport(clock.Now.Date, clock.Now.Date.AddDays(1));
        var receipt = book.Book(quote, quote.Suggested.ToArray(), PaymentMethod.Card, true);
        Assert.That(receipt.Sessions.Count, Is.EqualTo(3));
        Assert.Throws<ClubException>(() => book.Book(quote, quote.Suggested.ToArray(), PaymentMethod.Card, true));
        var after = query.BuildReport(clock.Now.Date, clock.Now.Date.AddDays(1));
        Assert.That(after.Paid - before.Paid, Is.EqualTo(quote.Total));
        Assert.That(after.Sessions - before.Sessions, Is.EqualTo(3));

        clock.Now = clock.Now.AddMinutes(15);
        var plan = incidents.Check(Seat("PC-03"));
        incidents.Register(plan, plan.Alternatives.First().Id, "Экран");
        var moved = query.Dashboard().Sessions.Single(session => session.Id == plan.SessionId);
        Assert.That(moved.Payment, Is.EqualTo(receipt.PaymentId));
        Assert.That(moved.History, Does.Contain("→"));
        Assert.That(moved.PlaceHistoryIds, Is.EqualTo(new[] { Seat("PC-03"), moved.PlaceId }));
        incidents.Repair(Seat("PC-03"));
        var ps = incidents.Check(Seat("PS-01"));
        Assert.That(ps.Alternatives, Is.Empty);
        var returned = incidents.Register(ps, null, "Нет сигнала");
        Assert.That(returned, Is.EqualTo(935m));
        Assert.Throws<ClubException>(() => incidents.Register(ps, null, "Повтор"));
        Assert.That(query.BuildReport(clock.Now.Date, clock.Now.Date.AddDays(1)).Net, Is.EqualTo(after.Net - returned));
        Assert.Throws<ClubException>(() => catalog.SavePlace(new GamingPlace
        {
            ZoneId = zone.Id,
            RowNumber = 9,
            PositionNumber = 9,
            Code = "pc-02"
        }));

        var organizer = new BookingContact("Егор", "8 (900) 000-00-01");
        var race = book.Calculate(new Request(zone.Id, clock.Now.AddDays(1), 60, 1));
        Assert.Throws<ClubException>(() => book.Book(race, race.Suggested.ToArray(), PaymentMethod.Cash, true));
        race = race with
        {
            Request = race.Request with
            {
                Contact = organizer
            }
        };
        int wins = 0;
        Parallel.For(0, 2, _ =>
        {
            try
            {
                book.Book(race, race.Suggested.ToArray(), PaymentMethod.Cash, true);
                Interlocked.Increment(ref wins);
            }
            catch (ClubException) { }
        });
        Assert.That(wins, Is.EqualTo(1));
        var next = book.Calculate(new Request(zone.Id, race.Request.Start.AddMinutes(90), 60, 1));
        Assert.That(next.Available.Select(place => place.Id), Does.Contain(race.Suggested[0]));
        var price = board.Tariffs.Single(tariff => tariff.ZoneId == zone.Id && tariff.DurationMinutes == 60);
        price.Price += 10;
        catalog.SaveTariff(price);
        Assert.Throws<ClubException>(() => book.Book(next, next.Suggested.ToArray(), PaymentMethod.Cash, true));

        var full = book.Calculate(new Request(zone.Id, clock.Now, 30, 1));
        var all = book.Calculate(full.Request with
        {
            Count = full.Available.Count
        });
        book.Book(all, all.Suggested.ToArray(), PaymentMethod.Cash, true);
        var upgrade = incidents.Check(Seat("PC-02"));
        int vip = board.Zones.Single(candidateZone => candidateZone.Kind == ZoneKind.Vip).Id;
        Assert.That(upgrade.Alternatives, Is.Not.Empty);
        Assert.That(upgrade.Alternatives.All(place => place.ZoneId == vip), Is.True);
        incidents.Register(upgrade, upgrade.Alternatives.First().Id, "Питание");
        Assert.That(query.Dashboard().Sessions.Single(session => session.Id == upgrade.SessionId).Zone, Is.EqualTo("VIP"));

        var future = query.Dashboard().Sessions.Single(session => session.Start == race.Request.Start);
        clock.Now = future.Start.AddSeconds(-1);
        Assert.That(query.Dashboard().Sessions.Single(session => session.Id == future.Id).State, Is.EqualTo(GameStatus.Booked));
        clock.Now = future.Start;
        var started = query.Dashboard();
        Assert.That(started.Sessions.Single(session => session.Id == future.Id).ActualStart, Is.EqualTo(future.Start));
        Assert.That(started.Places.Single(placeRow => placeRow.Id == future.PlaceId).State, Is.EqualTo("Идёт игра"));
        Assert.That(started.Sessions.Count(session => session.State == GameStatus.Active), Is.EqualTo(1),
            "После перерыва старые игры закрываются автоматически.");
        clock.Now = future.Start.AddMinutes(25);
        book.Finish(future.Id);
        Assert.That(query.Dashboard().Sessions.Single(session => session.Id == future.Id).State, Is.EqualTo(GameStatus.Finished));
        var early = query.Dashboard().Sessions.Single(session => session.Id == future.Id);
        Assert.That(early.Timing.ReadyAt, Is.EqualTo(clock.Now.AddMinutes(10)));
        var stats = query.BuildReport(future.Start.Date, future.Start.Date.AddDays(1));
        Assert.That(stats.Load.Single(zoneLoad => zoneLoad.Zone == zone.Name).Hours, Is.EqualTo(0.42m));

        int bc = board.Zones.Single(candidateZone => candidateZone.Kind == ZoneKind.Bootcamp).Id;
        var camp = book.Calculate(new Request(bc, clock.Now, 60, 5));
        book.Book(camp, camp.Suggested.ToArray(), PaymentMethod.Cash, true);
        var broken = incidents.Check(Seat("BC-02"));
        Assert.That(broken.Alternatives, Is.Empty, "Bootcamp не пересаживаем в другие зоны");
        var newPlace = book.Calculate(new Request(zone.Id, clock.Now.AddHours(3), 60, 1, Contact: organizer));
        var paid = book.Book(newPlace, newPlace.Suggested.ToArray(), PaymentMethod.Cash, true);
        var relocate = incidents.Check(newPlace.Suggested[0]);
        incidents.Register(relocate, relocate.Alternatives.First().Id, "Зависает");
        clock.Now = newPlace.Request.Start.AddMinutes(2);
        var active = query.Dashboard().Sessions.Single(session => session.Id == paid.Sessions.Single());
        Assert.That(active.PlaceId, Is.EqualTo(relocate.Alternatives.First().Id));
        Assert.That(active.State, Is.EqualTo(GameStatus.Active));
        Assert.That(active.ActualStart, Is.EqualTo(newPlace.Request.Start));
        var extension = book.Calculate(new Request(zone.Id, active.End, 30, 1, active.Id));
        int wrong = board.Places.First(placeRow => placeRow.Id != active.PlaceId).Id;
        Assert.Throws<ClubException>(() => book.Book(extension, [wrong], PaymentMethod.Cash, true));
        var extra = book.Book(extension, [active.PlaceId], PaymentMethod.Cash, true);
        var added = query.Dashboard().Sessions.Single(session => session.Id == extra.Sessions.Single());
        Assert.That(added.ClientName, Is.EqualTo(organizer.Name));
        Assert.That(added.ClientPhone, Is.EqualTo("+79000000001"));
        Assert.That(added.Start, Is.EqualTo(active.Start));
        Assert.That(added.Id, Is.EqualTo(active.Id));
        Assert.That(added.Cost, Is.EqualTo(active.Cost + extension.Total));
        Assert.That(added.End, Is.EqualTo(active.End.AddMinutes(30)));
        Assert.That(added.PlaceId, Is.EqualTo(active.PlaceId));
        Assert.That(added.State, Is.EqualTo(GameStatus.Active));
        Assert.Throws<ClubException>(() => book.Book(extension, [active.PlaceId], PaymentMethod.Cash, true));

        // 90 минут оплаты: 15 на завершение и 10 на подготовку.
        var tight = book.Calculate(new Request(zone.Id, added.End.AddMinutes(24), 60, 1));
        Assert.That(tight.Available.Select(place => place.Id), Does.Not.Contain(active.PlaceId));
        var pending = book.Calculate(new Request(zone.Id, added.End, 30, 1, active.Id));
        var following = book.Calculate(new Request(zone.Id, added.End.AddMinutes(25), 60, 1, Contact: organizer));
        var follow = book.Book(following, [active.PlaceId], PaymentMethod.Card, true);

        // Между расчётом и приёмом денег другой администратор успел поставить бронь.
        Assert.Throws<ClubException>(() => book.Book(pending, [active.PlaceId], PaymentMethod.Card, true));
        var beforeGrace = query.BuildReport(clock.Now.Date, clock.Now.Date.AddDays(1));
        clock.Now = added.End;
        var ended = query.Dashboard();
        var finished = ended.Sessions.Single(session => session.Id == active.Id);
        Assert.That(finished.State, Is.EqualTo(GameStatus.Finished));
        Assert.That(finished.ActualEnd, Is.EqualTo(added.End));
        Assert.That(finished.Timing.GraceUntil, Is.EqualTo(added.End.AddMinutes(15)));
        Assert.That(ended.Places.Single(placeRow => placeRow.Id == active.PlaceId).Until, Is.EqualTo(following.Request.Start));
        Assert.Throws<ClubException>(() => book.Calculate(new Request(zone.Id, added.End, 1, 1, active.Id)));
        var reportAtEnd = query.BuildReport(clock.Now.Date, clock.Now.Date.AddDays(1));
        clock.Now = added.End.AddMinutes(24);
        Assert.That(query.Dashboard().Places.Single(placeRow => placeRow.Id == active.PlaceId).Tone, Is.EqualTo("busy"));
        var afterGrace = query.BuildReport(clock.Now.Date, clock.Now.Date.AddDays(1));
        Assert.That(afterGrace.Net, Is.EqualTo(beforeGrace.Net));
        Assert.That(afterGrace.Checks, Is.EqualTo(beforeGrace.Checks));
        Assert.That(afterGrace.Load.Sum(zoneLoad => zoneLoad.Hours), Is.EqualTo(reportAtEnd.Load.Sum(zoneLoad => zoneLoad.Hours)));
        clock.Now = following.Request.Start;
        var total = query.BuildReport(clock.Now.Date.AddDays(-10), clock.Now.Date.AddDays(1));
        Assert.That(query.Dashboard().Sessions.Single(session => session.Id == follow.Sessions.Single()).State, Is.EqualTo(GameStatus.Active));
        Assert.That(total.Money.Any(operation => operation.Operation.StartsWith("Поминутно")), Is.False);
        Assert.That(total.Money.Single(operation => operation.Operation.StartsWith("Продление")).Amount, Is.EqualTo(extra.Total));
        Assert.That(total.Load.Sum(zoneLoad => zoneLoad.Net), Is.EqualTo(total.Net));
        Assert.That(total.Week.Sum(weekRow => weekRow.Net), Is.EqualTo(total.Net));

        var group = book.Calculate(new Request(zone.Id, clock.Now.AddDays(2), 60, 3,
            Contact: new BookingContact("Никита", "8 (900) 010-22-33")));
        var groupReceipt = book.Book(group, group.Suggested.ToArray(), PaymentMethod.Cash, true);
        var journal = new Desktop.ViewModels.SessionViewModel(user, book);
        user.Reload().GetAwaiter().GetResult();

        foreach (var filter in new[] { "никит", "8 900 010-22-33", "+79000102233" })
        {
            journal.Filter = filter;
            Assert.That(journal.Rows.Select(session => session.Id), Is.EquivalentTo(groupReceipt.Sessions));
        }

        // Даже если программа была закрыта весь оплаченный интервал, бронь завершится по расписанию.
        clock.Now = group.Request.Start.AddHours(2);
        var groupReport = query.BuildReport(group.Request.Start, group.Request.Start.AddHours(2));
        Assert.That(groupReport.Sessions, Is.EqualTo(3));
        Assert.That(groupReport.Load.Single(zoneLoad => zoneLoad.Zone == zone.Name).Hours, Is.EqualTo(3m));

        using var db = root.GetRequiredService<IUnitFactory>().Open();
        db.BeginRead();
        foreach (int id in groupReceipt.Sessions)
        {
            var game = db.Repo<GameSession>().Get(id);
            Assert.That(game.Status, Is.EqualTo(GameStatus.Finished));
            Assert.That(game.ActualStartTime, Is.EqualTo(group.Request.Start));
            Assert.That(game.ActualEndTime, Is.EqualTo(group.Request.Start.AddHours(1)));
        }
    }
}
