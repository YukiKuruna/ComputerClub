using BLL;
using DomainModel;
using Interfaces;
using Moq;
using NUnit.Framework;
using Desktop.Services;
using Desktop.ViewModels;

namespace Tests;

public class ReportTests
{
    // Один групповой платёж в понедельник. Ночью один игрок переезжает в VIP.
    readonly DateTime monday = new DateTime(2026, 12, 14);

    IQueryService Example()
    {
        var db = new Mock<IUnitOfWork>();
        void Set<T>(params T[] rows) where T : Entity
        {
            var repo = new Mock<IRepository<T>>();
            repo.SetupGet(x => x.All).Returns(rows.AsQueryable());
            db.Setup(x => x.Repo<T>()).Returns(repo.Object);
        }

        var midnight = monday.AddDays(1);
        Set<Zone>(new Zone() { Id = 1, Name = "Standard" }, new Zone() { Id = 2, Name = "VIP" });
        Set<GamingPlace>(new GamingPlace() { Id = 1, ZoneId = 1, Code = "A" }, new GamingPlace() { Id = 2, ZoneId = 1, Code = "B" }, new GamingPlace() { Id = 3, ZoneId = 2, Code = "C" });
        Set<Payment>(new Payment { Id = 3, Amount = 600, Method = PaymentMethod.Card, PaidAt = monday.AddHours(19) });
        Set<GameSession>(
            new GameSession
            {
                Id = 4,
                PaymentId = 3,
                StartTime = midnight.AddHours(-1),
                PlannedEndTime = midnight.AddHours(1),
                ActualStartTime = midnight.AddHours(-1),
                ActualEndTime = midnight.AddHours(1),
                Status = GameStatus.Finished
            },
            new GameSession
            {
                Id = 5,
                PaymentId = 3,
                StartTime = midnight.AddMinutes(-30),
                PlannedEndTime = midnight.AddHours(1),
                ActualStartTime = midnight.AddMinutes(-30),
                ActualEndTime = midnight.AddMinutes(30),
                Status = GameStatus.Interrupted
            });
        Set<SessionPlacement>(
            new SessionPlacement() { Id = 6, SessionId = 4, GamingPlaceId = 1, StartTime = midnight.AddHours(-1), EndTime = midnight },
            new SessionPlacement() { Id = 7, SessionId = 4, GamingPlaceId = 3, StartTime = midnight, EndTime = midnight.AddHours(1) },
            new SessionPlacement() { Id = 8, SessionId = 5, GamingPlaceId = 2, StartTime = midnight.AddHours(-1), EndTime = midnight.AddMinutes(30) });
        Set<Refund>(new Refund { SessionId = 5, Amount = 75, RefundedAt = midnight.AddMinutes(30) });
        var factory = new Mock<IUnitFactory>();
        factory.Setup(candidateFactory => candidateFactory.Open()).Returns(db.Object);

        return new QueryService(factory.Object, Mock.Of<IClock>(clock => clock.Now == monday.AddDays(10)));
    }

    [Test]
    public void OneGroupPaymentAndFreeUpgradeDoNotDuplicateRevenue()
    {
        var report = Example().BuildReport(monday, monday.AddDays(8));
        Assert.That(report.Checks, Is.EqualTo(1));
        Assert.That(report.Sessions, Is.EqualTo(2));
        Assert.That(report.AverageCheck, Is.EqualTo(600));
        Assert.That(report.Net, Is.EqualTo(525));
        Assert.That(report.Load.Single(zoneLoad => zoneLoad.Zone == "Standard").Net, Is.EqualTo(525));
        var vip = report.Load.Single(zoneLoad => zoneLoad.Zone == "VIP");
        Assert.That(vip.Net, Is.Zero);
        Assert.That(vip.Hours, Is.EqualTo(1));
        Assert.That(report.Days[0].Hours, Is.EqualTo(1.5m));
        Assert.That(report.Days[1].Hours, Is.EqualTo(1.5m));
        Assert.That(report.Week[0].Average, Is.EqualTo(300), "Второй понедельник без оплат");
        Assert.That(report.Week.Sum(weekRow => weekRow.Net), Is.EqualTo(report.Net));
        Assert.That(report.Load.Sum(zoneLoad => zoneLoad.Net), Is.EqualTo(report.Net));
    }

    [Test]
    public void RefundIsCountedOnItsOwnDateEvenIfPaymentPredatesPeriod()
    {
        var report = Example().BuildReport(monday.AddDays(1), monday.AddDays(2));
        Assert.That(report.Net, Is.EqualTo(-75));
        Assert.That(report.Checks, Is.Zero);
        Assert.That(report.AverageCheck, Is.Null);
        Assert.That(report.Sessions, Is.Zero);
        Assert.That(report.Days.Single().Hours, Is.EqualTo(1.5m));
        Assert.That(report.Week[0].Average, Is.Null);
        Assert.That(report.Week[1].Average, Is.EqualTo(-75));
    }

    [Test]
    public void EmptyFutureReportCanBeExported()
    {
        var report = Example().BuildReport(monday.AddDays(11), monday.AddDays(12));
        Assert.That(report.Days, Is.Empty);
        Assert.That(report.Net, Is.Zero);
        var path = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");

        try
        {
            new ExcelExporter().Export(report, path);
        }
        finally { File.Delete(path); }
    }

    [Test]
    public async Task ExtraTimeCannotSilentlySwitchToADifferentComputer()
    {
        var now = DateTime.Now;
        var end = now.AddHours(1);
        var zone = new Zone { Id = 1, Name = "Standard" };
        PlaceRow Seat(int i) => new PlaceRow(new GamingPlace { Id = i, ZoneId = 1, Code = "PC" + i, PositionNumber = i, RowNumber = 1 },
            "Standard", "", null, null, null, "free");
        SessionRow Game(int i, DateTime date) => new SessionRow(i, null, i, "PC1", "Standard", date, date.AddHours(1), null, null,
            "Бронь", 100, "", "", "", 0, 1, GameStatus.Booked);
        var board = new Board([zone], [Seat(1), Seat(2)], [new Tariff { Id = 1, ZoneId = 1, Price = 100, DurationMinutes = 30 }],
            [Game(1, now), Game(2, end.AddMinutes(55))], []);
        var query = new Mock<IQueryService>();
        query.Setup(queryService => queryService.Dashboard()).Returns(board);
        var ui = new Workspace(query.Object, Mock.Of<IDialogService>(), ex => ex.Message);
        var viewModel = new SessionViewModel(ui, new BookingService(Mock.Of<IUnitFactory>(), Mock.Of<IClock>(clock => clock.Now == now)));
        await ui.Reload();
        viewModel.Extend.Execute(null);
        Assert.That(viewModel.Ready, Is.False);
        Assert.That(viewModel.Quote, Does.Contain("PC1"));
        viewModel.Extra = "30";
        Assert.That(viewModel.Ready, Is.True);
        Assert.That(viewModel.Quote, Does.Contain("PC1"));
    }
}
