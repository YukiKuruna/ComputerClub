using BLL;
using DomainModel;
using Interfaces;
using Moq;
using NUnit.Framework;
using Desktop.Services;
using Desktop.ViewModels;
using ClosedXML.Excel;

namespace Tests;

public class RulesTests
{
    static List<Tariff> Tariffs() =>
    [
        new Tariff () { Id = 1, DurationMinutes = 60, Price = 200 },
        new Tariff () { Id = 2, DurationMinutes = 180, Price = 500 },
        new Tariff () { Id = 3, DurationMinutes = 300, Price = 700 },
        new Tariff () { Id = 4, DurationMinutes = 360, Price = 1, IsActive = false }
    ];

    [Test]
    public void CheapestCombinationIsNotAlwaysTheLongestTariff()
    {
        var t = Tariffs();
        t[2].Price = 950;
        var line = Selection.Cheapest(t, 360).Single();
        Assert.That(line.Id, Is.EqualTo(t[1].Id));
        Assert.That(line.Quantity, Is.EqualTo(2));
    }

    [Test]
    public void PackageAndHourlyRemainder()
    {
        var lines = Selection.Cheapest(Tariffs(), 210);
        Assert.That(lines.Select(priceLine => priceLine.Minutes), Is.EqualTo(new[] { 180, 30 }));
        Assert.That(lines.Sum(priceLine => priceLine.Price), Is.EqualTo(600m));
        Assert.That(Selection.Cheapest(Tariffs(), 17).Single().Price, Is.EqualTo(56.67m));
    }

    [Test]
    public void NightIsNotADaytimeDiscount()
    {
        var tariffs = Tariffs();
        tariffs.Add(new Tariff { Id = 5, DurationMinutes = 540, Price = 900, NightOnly = true });
        var day = DateTime.Today;
        Assert.That(Selection.TryCheapest(tariffs, 540, out _, day.AddHours(22), 5), Is.Null);
        Assert.That(Selection.TryCheapest(tariffs, 540, out _, day.AddHours(23))!.Single().Id, Is.EqualTo(5));
        Assert.That(Selection.TryCheapest(tariffs, 600, out _, day.AddHours(22))!.Sum(priceLine => priceLine.Price * priceLine.Quantity), Is.EqualTo(1100m));
    }

    [Test]
    public void NeighboursDoNotCrossAnAisle()
    {
        var free = new List<GamingPlace> {
            new GamingPlace () { Id=1, RowNumber=1, PositionNumber=5 },
            new GamingPlace () { Id=2, RowNumber=2, PositionNumber=1 },
            new GamingPlace () { Id=3, RowNumber=2, PositionNumber=2 } };
        Assert.That(Selection.Neighbours(free, 2), Is.EqualTo(new[] { 2, 3 }));
    }

    [Test]
    public void ProportionalRefund()
    {
        var game = new GameSession { StartTime = DateTime.Today, PlannedEndTime = DateTime.Today.AddHours(5), TotalCost = 700 };
        Assert.That(IncidentService.CalculateRefund(game, DateTime.Today.AddHours(2)), Is.EqualTo(420m));
    }

    [Test]
    public async Task CashierUsesOfferedSeatsAndDoesNotSaveDeclinedPayment()
    {
        var query = new Mock<IQueryService>();
        var service = new Mock<IBookingService>();
        var dialogs = new Mock<IDialogService>();
        var zone = new Zone { Id = 8, Name = "VIP" };
        var seat = new GamingPlace { Id = 23, ZoneId = zone.Id, Code = "VIP-04" };
        query.Setup(queryService => queryService.Dashboard()).Returns(new Board([zone], [new PlaceRow(seat, "VIP", "Свободно", null, null, null, "free")], Tariffs(), [], []));
        service.Setup(s => s.Preview(It.IsAny<Board>(), It.IsAny<Request>())).Returns((Board _, Request row) =>
            new Preview(new Offer(row, [seat], [seat.Id], Selection.Cheapest(Tariffs(), row.Minutes)), [], ""));
        var ui = new Workspace(query.Object, dialogs.Object, e => e.Message);
        var bookingModel = new BookingViewModel(ui, service.Object);
        await ui.Reload();
        bookingModel.Search.Execute(null);
        await Wait(ui);
        Assert.That(bookingModel.Ready, Is.True);
        Assert.That(bookingModel.Seats, Is.EqualTo(seat.Code));
        bookingModel.Pay.Execute(null);
        await Wait(ui);
        service.Verify(s => s.Book(It.IsAny<Offer>(), It.IsAny<int[]>(), It.IsAny<PaymentMethod>(), It.IsAny<bool>()), Times.Never);
        dialogs.Verify(d => d.Confirm(It.IsAny<string>(), "Оплата"), Times.Once);
        bookingModel.Minutes = "180";
        Assert.That(bookingModel.Lines, Does.Contain("180 мин"));
        bookingModel.Day = DateTime.Today.AddDays(-1);
        bookingModel.Time = "16:30";
        Assert.That(bookingModel.Error, Does.Contain("прошло"));
        Assert.That(bookingModel.Ready, Is.False);
        bookingModel.Now.Execute(null);
        Assert.That(bookingModel.Ready, Is.True);
        dialogs.Verify(d => d.Alert(It.IsAny<string>()), Times.Never);
    }

    [Test]
    public void ContactRequiredForReservationOnly()
    {
        Assert.That(new BookingContact().Validate(false), Is.Null);
        Assert.That(new BookingContact().Validate(true), Is.Not.Null);
        Assert.That(new BookingContact("Олег", "123").Validate(true), Is.Not.Null);
        Assert.That(new BookingContact("Олег", "8 (900) 123-45-67").NormalizedPhone, Is.EqualTo("+79001234567"));
    }

    [Test]
    public async Task CardDeclineAndRepeatedTapDoNotCauseExtraCharges()
    {
        int saves = 0;
        Task Commit()
        {
            saves++;

            return Task.CompletedTask;
        }

        var decline = new TerminalViewModel(600m, Commit) { Decline = true };
        var ok = new TerminalViewModel(600m, Commit);
        var error = new TerminalViewModel(600m, () => throw new ClubException("Место занято"));
        Task first = ok.Process();
        Assert.That(ok.Busy, Is.True);
        Assert.That(ok.CanClose, Is.False);
        await Task.WhenAll(first, ok.Process(), decline.Process(), error.Process());
        Assert.That(saves, Is.EqualTo(1));
        Assert.That(decline.Failed, Is.True);
        Assert.That(error.Success, Is.False);
        Assert.That(error.Error, Is.TypeOf<ClubException>());
        Assert.That(ok.Success, Is.True);
    }

    static async Task Wait(Workspace ui)
    {
        for (int i = 0; ui.Busy && i < 100; i++)
        {
            await Task.Delay(10);
        }

        Assert.That(ui.Busy, Is.False);
    }

    [Test]
    public void ExcelExportsSummaryAndAllBreakdownsWithNumericRefund()
    {
        var day = DateTime.Today;
        var report = new Report(day, day.AddDays(1), day.AddHours(4), 2, [new LoadRow("VIP", 5, 2, 10, 2, 1, 500, 150)],
            [new MoneyRow (day,"Оплата","Карта",1,500,"VIP","1, 2","PC-1, PC-2"),
             new MoneyRow (day,"Возврат","Карта",1,-150,"VIP","1","PC-1")],
            [new DayRow(day, "Пятница", 2, 2, 1, 500, 150)],
            [new WeekRow("Пятница", 1, 2, 2, 1, 500, 150), new WeekRow("Суббота", 0, 0, 0, 0, 0, 0)]);
        var file = Path.Combine(Path.GetTempPath(), Guid.NewGuid() + ".xlsx");

        try
        {
            new ExcelExporter().Export(report, file);

            using var book = new XLWorkbook(file);
            Assert.That(book.Worksheets.Count, Is.EqualTo(5));
            Assert.That(book.Worksheet("Итоги").Cell("A5").GetValue<decimal>(), Is.EqualTo(report.Net));
            Assert.That(book.Worksheet("Операции").Cell("E6").GetValue<decimal>(), Is.EqualTo(-report.Returned));
            Assert.That(book.Worksheet("Зоны").Cell("E5").GetValue<decimal>(), Is.EqualTo(0.10m));
            Assert.That(book.Worksheet("Дни недели").Cell("I6").GetString(), Is.EqualTo("—"));
            Assert.That(book.Worksheet("По датам").Cell("A5").GetDateTime(), Is.EqualTo(day));
        }
        finally { File.Delete(file); }
    }
}
