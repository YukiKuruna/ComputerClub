using BLL;
using DomainModel;
using Interfaces;
using Moq;
using NUnit.Framework;

namespace Tests;

public class TimingTests
{
    readonly DateTime start = new DateTime(2026, 12, 27, 23, 0, 0);

    [TestCase(1, 5)]
    [TestCase(29, 5)]
    [TestCase(30, 10)]
    [TestCase(59, 10)]
    [TestCase(60, 15)]
    [TestCase(119, 15)]
    [TestCase(120, 30)]
    [TestCase(1440, 30)]
    public void NextBookingStartsOnlyAfterGraceAndPreparation(int minutes, int grace)
    {
        var end = start.AddMinutes(minutes);
        var ready = end.AddMinutes(grace + 10);
        var game = new SessionRow(1, null, 1, "PC1", "Зал", start, end, start, end,
            "Завершён", 100, "", "", "", 0, 1, GameStatus.Finished);
        var board = new Board([], [], [], [game], []);
        Assert.That(Selection.Conflicts(board, ready.AddSeconds(-1), ready.AddHours(1)), Contains.Key(1));
        Assert.That(Selection.Conflicts(board, ready, ready.AddHours(1)), Is.Empty);
        Assert.That(game.Timing.GraceUntil, Is.EqualTo(end.AddMinutes(grace)));
        Assert.That(Selection.Conflicts(board with
        {
            Sessions = [game with { ActualStart = null }]
        },
            end, end.AddHours(1)), Is.Empty, "Если игрок не пришёл, пауза не нужна.");
    }

    [Test]
    public void CrossingTwoHoursRequiresTheLongerGraceOnTheSameSeat()
    {
        var end = start.AddMinutes(90);
        var next = end.AddMinutes(55);
        var game = new SessionRow(1, null, 1, "PC1", "Зал", start, end, start, null,
            "Идёт игра", 100, "", "", "", 0, 1, GameStatus.Active);
        var other = game with
        {
            Id = 2,
            Start = next,
            End = next.AddHours(1),
            State = GameStatus.Booked,
            ActualStart = null
        };
        var seat = new GamingPlace { Id = 1, Code = "PC1", ZoneId = 1 };
        var board = new Board([], [new PlaceRow(seat, "Зал", "Идёт игра", end, next, 1, "busy")],
            [new Tariff { Id = 1, ZoneId = 1, DurationMinutes = 60, Price = 200 }], [game, other], []);
        var clock = Mock.Of<IClock>(candidateClock => candidateClock.Now == start);
        var service = new BookingService(Mock.Of<IUnitFactory>(), clock);
        var request = new Request(1, end, 30, 1, game.Id);
        var denied = service.Preview(board, request);
        Assert.That(denied.Offer, Is.Null);
        Assert.That(denied.Error, Does.Contain("29 мин"));
        Assert.That(service.Preview(board, request with
        {
            Minutes = 29
        }).Offer, Is.Not.Null);
        var later = other with
        {
            Start = end.AddMinutes(70),
            End = end.AddMinutes(130)
        };
        Assert.That(service.Preview(board with
        {
            Sessions = [game, later]
        }, request).Offer, Is.Not.Null);
    }

    [Test]
    public void ExistingReservationTakesPriorityWithoutMovingPaidEnd()
    {
        var end = start.AddHours(3);
        var timing = SessionTiming.For(start, end).Before(end.AddMinutes(30));
        Assert.That(timing.GraceUntil, Is.EqualTo(end.AddMinutes(20)));
        Assert.That(timing.ReadyAt, Is.EqualTo(end.AddMinutes(30)));
        Assert.That(timing.PaidUntil, Is.EqualTo(end));
    }
}
