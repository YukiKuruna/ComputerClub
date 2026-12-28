using BLL;
using Desktop.ViewModels;
using DomainModel;
using Interfaces;
using Moq;
using NUnit.Framework;

namespace Tests;

public class MapTests
{
    [Test]
    public async Task HallOpensOnlyTheSelectedPlacesHistory()
    {
        var firstPlace = new GamingPlace { Id = 1, Code = "PC-01", ZoneId = 1 };
        var otherPlace = new GamingPlace { Id = 2, Code = "PC-010", ZoneId = 1 };
        var firstRow = new PlaceRow(firstPlace, "Зал", "Свободно", null, null, null, "free");
        var otherRow = new PlaceRow(otherPlace, "Зал", "Свободно", null, null, null, "free");

        var start = DateTime.Today.AddHours(10);
        var finished = new SessionRow(1, null, 1, firstPlace.Code, "Зал", start, start.AddHours(1),
            start, start.AddHours(1), "Завершён", 100, "Карта", "", "", 0, 1, GameStatus.Finished);
        var moved = finished with { Id = 2, PlaceId = 2, Code = otherPlace.Code, PlaceHistoryIds = [1, 2] };
        var unrelated = finished with { Id = 3, PlaceId = 2, Code = otherPlace.Code };
        var reservation = finished with
        {
            Id = 4,
            State = GameStatus.Booked,
            Status = "Бронь",
            Start = start.AddDays(1),
            End = start.AddDays(1).AddHours(1),
            ActualStart = null,
            ActualEnd = null,
            ClientName = "Егор"
        };

        var board = new Board([new Zone { Id = 1, Name = "Зал" }], [firstRow, otherRow], [],
            [finished, moved, unrelated, reservation], []);
        var query = new Mock<IQueryService>();
        query.Setup(service => service.Dashboard()).Returns(board);
        var bookingService = new BookingService(Mock.Of<IUnitFactory>(), Mock.Of<IClock>(clock => clock.Now == start));
        var model = new MainViewModel(bookingService, query.Object, Mock.Of<IIncidentService>(),
            Mock.Of<ICatalogService>(), Mock.Of<IDialogService>(), Mock.Of<IReportExporter>(), error => error.Message);
        await model.Ui.Reload();

        model.Hall.Selected = firstRow;
        model.Hall.ShowSession.Execute(null);
        var journal = model.Sessions;
        Assert.That(model.Tab, Is.EqualTo(2));
        Assert.That(journal.Rows.Select(session => session.Id), Is.EquivalentTo(new[] { 1, 2, 4 }));
        Assert.That(journal.Selected?.Id, Is.EqualTo(4));

        journal.Filter = "Егор";
        await model.Ui.Reload();
        Assert.That(journal.Rows.Single().Id, Is.EqualTo(4));
        journal.Filter = "";
        Assert.That(journal.Rows.Count(), Is.EqualTo(3));

        journal.ClearFilters.Execute(null);
        Assert.That(journal.HasPlaceFilter, Is.False);
        Assert.That(journal.Rows.Count(), Is.EqualTo(4));

        model.Hall.ShowSession.Execute(null);
        journal.FocusSession(3);
        Assert.That(journal.Selected?.Id, Is.EqualTo(3));
        Assert.That(journal.HasPlaceFilter, Is.False);
    }

    [Test]
    public async Task IntervalAndZoneChangeThePlanWithoutWritingToDatabase()
    {
        var standard = new Zone { Id = 4, Name = "Зал" };
        var vip = new Zone { Id = 8, Name = "VIP", Kind = ZoneKind.Vip };
        PlaceRow Seat(Zone zone, int id, int position, bool working = true)
        {
            string tone = "free";

            if (!working)
            {
                tone = "fault";
            }

            var place = new GamingPlace
            {
                ZoneId = zone.Id,
                Id = id,
                Code = "M" + id,
                RowNumber = 1,
                PositionNumber = position,
                IsOperational = working
            };

            return new PlaceRow(place, zone.Name, "", null, null, null, tone);
        }

        var now = DateTime.Today.AddDays(1).AddHours(12);
        var board = new Board([standard, vip],
            [Seat(standard, 1, 1), Seat(standard, 2, 2), Seat(standard, 3, 3), Seat(standard, 4, 4, false), Seat(vip, 5, 1)],
            [new Tariff { Id=1, ZoneId=standard.Id, DurationMinutes=60, Price=100 },
             new Tariff { Id=2, ZoneId=vip.Id, DurationMinutes=60, Price=300 }],
            [new SessionRow(1, null, 1, "M2", "Зал", now.AddMinutes(90), now.AddHours(2), null, null, "Бронь", 100, "", "", "", 0, 2, GameStatus.Booked)], []);
        var query = new Mock<IQueryService>();
        query.Setup(queryService => queryService.Dashboard()).Returns(board);
        var ui = new Workspace(query.Object, Mock.Of<IDialogService>(), ex => ex.Message);
        var factory = new Mock<IUnitFactory>(MockBehavior.Strict);
        var bookingModel = new BookingViewModel(ui, new BookingService(factory.Object, Mock.Of<IClock>(clock => clock.Now == DateTime.Now)));
        await ui.Reload();
        bookingModel.Day = now.Date;
        bookingModel.Time = "12:00";
        bookingModel.Count = "2";
        Station Get(int id) => bookingModel.Map!.Rooms.SelectMany(room => room.Stations).Single(station => station.Data.Id == id);
        Assert.That(Get(2).Picked, Is.True);
        Assert.That(Get(4).Tone, Is.EqualTo("fault"));
        bookingModel.Minutes = "120";
        Assert.That(Get(2).Tone, Is.EqualTo("held"));
        Assert.That(Get(2).Picked, Is.False);
        Assert.That(Get(3).Picked, Is.True);
        bookingModel.Map!.Select.Execute(Get(1).Data);
        Assert.That(bookingModel.Ready, Is.False);
        bookingModel.Count = "1";
        bookingModel.Map!.Select.Execute(Get(5).Data);
        Assert.That(bookingModel.ZoneId, Is.EqualTo(vip.Id));
        Assert.That(bookingModel.Seats, Is.EqualTo("M5"));
        Assert.That(bookingModel.Total, Does.Contain("600"));
        bookingModel.Minutes = "170";
        Assert.That(bookingModel.Total, Does.Contain("850"));
        bookingModel.Next.Execute(null);
        bookingModel.Next.Execute(null);
        Assert.That(bookingModel.Step, Is.EqualTo(2));
        bookingModel.Back.Execute(null);
        Assert.That(bookingModel.Step, Is.EqualTo(1));
        Assert.That(bookingModel.Seats, Is.EqualTo("M5"));
        Assert.That(bookingModel.Total, Does.Contain("850"));
        bookingModel.Minutes = "0";
        Assert.That(bookingModel.Ready, Is.False);
        factory.Verify(candidateFactory => candidateFactory.Open(), Times.Never);
    }
}
