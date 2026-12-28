using DomainModel;
using Interfaces;
using System.Globalization;

namespace Desktop.ViewModels;

public record BreakdownRow(string Label, decimal Amount);
public record Option(string Title, string Subtitle, string Discount, int Minutes, Tariff? Package, bool Active)
{
    public bool HasDiscount => Discount != "";
}

public sealed class BookingViewModel : ViewModelBase
{
    readonly Workspace ui;
    readonly IBookingService service;
    readonly List<int> chosen = [];
    string time = "", count = "1", minutes = "60";
    DateTime? day = DateTime.Today, exactStart;
    int zoneId;
    public DateTime Today => DateTime.Today;
    string name = "", phone = "";

    public string ClientName
    {
        get => name;
        set
        {
            if (Set(ref name, value))
            {
                ContactChanged();
            }
        }
    }

    public string ClientPhone
    {
        get => phone;
        set
        {
            if (Set(ref phone, value))
            {
                ContactChanged();
            }
        }
    }

    public string ContactTitle
    {
        get
        {
            string title = "Клиент";

            if (Count != "1")
            {
                title = "Организатор группы";
            }

            if (IsNow)
            {
                return title + " · можно оставить оба поля пустыми";
            }

            return title + " · для брони нужны имя и телефон";
        }
    }

    BookingContact Contact => new BookingContact(ClientName, ClientPhone);

    public string ContactError
    {
        get
        {
            string? error = Contact.Validate(!IsNow);

            if (error == null)
            {
                return "";
            }

            return error;
        }
    }

    public bool CanPay => Ready && ContactError == "";

    void ContactChanged()
    {
        Notify(nameof(ContactError));
        Notify(nameof(CanPay));
        Notify(nameof(ContactTitle));
    }

    public IEnumerable<BreakdownRow> Breakdown
    {
        get
        {
            var rows = new List<BreakdownRow>();

            if (offer == null)
            {
                return rows;
            }

            foreach (var line in offer.Lines)
            {
                string description;

                if (line.Name == "По часовой ставке")
                {
                    description = $"По часовой ставке · {line.Minutes} мин";
                }
                else
                {
                    description = $"Пакет · {line.Minutes / 60} ч";
                    int remainingMinutes = line.Minutes % 60;

                    if (remainingMinutes > 0)
                    {
                        description += $" {remainingMinutes} мин";
                    }

                    if (line.Quantity > 1)
                    {
                        description += $" × {line.Quantity}";
                    }
                }

                rows.Add(new BreakdownRow(description, line.Price * line.Quantity));
            }

            return rows;
        }
    }

    public string Calculation
    {
        get
        {
            if (packageId != null)
            {
                return "Выбранный пакет";
            }

            return "Выгодная комбинация";
        }
    }

    int? preferred, packageId;
    int step;

    public int Step
    {
        get => step;
        private set
        {
            Set(ref step, value);
            Notify(nameof(Title));
        }
    }

    public string Title => Step switch { 0 => "Тариф и время", 1 => "Выбор мест", _ => "Подтверждение бронирования" };
    public RelayCommand Next { get; }
    public RelayCommand Back { get; }
    public RelayCommand Choose { get; }

    public IEnumerable<Option> Hours
    {
        get
        {
            var options = new List<Option>();

            for (int hours = 1; hours <= 5; hours++)
            {
                string label = $"{hours} часа";

                if (hours == 1)
                {
                    label = "1 час";
                }

                if (hours == 5)
                {
                    label = "5 часов";
                }

                int duration = hours * 60;
                bool selected = packageId == null && Minutes == duration.ToString();
                options.Add(new Option(label, "", "", duration, null, selected));
            }

            return options;
        }
    }

    IEnumerable<Tariff> Rates => ui.Board.Tariffs.Where(tariff => tariff.ZoneId == ZoneId && tariff.IsActive);

    decimal Hourly
    {
        get
        {
            var hourlyRate = Rates.FirstOrDefault(tariff => tariff.DurationMinutes == 60);

            if (hourlyRate == null)
            {
                return 0;
            }

            return hourlyRate.Price;
        }
    }

    public string Rate
    {
        get
        {
            if (Hourly > 0)
            {
                return $"{Hourly:0.##} ₽ за час";
            }

            return "Только пакеты";
        }
    }

    public IEnumerable<Option> Packages => Rates.Where(tariff => tariff.DurationMinutes > 60).Select(tariff =>
    {
        decimal usual = Hourly * tariff.DurationMinutes / 60;
        string discount = "";

        if (usual > tariff.Price)
        {
            int percent = (int)Math.Round((usual - tariff.Price) * 100 / usual);

            if (percent > 0)
            {
                discount = $"−{percent}%";
            }
        }

        string duration = $"{tariff.DurationMinutes} мин";

        if (tariff.NightOnly)
        {
            duration = "23:00–08:00";
        }
        else if (tariff.DurationMinutes % 60 == 0)
        {
            duration = $"{tariff.DurationMinutes / 60} ч";
        }

        string title = tariff.Name;

        if (title == $"{tariff.DurationMinutes} мин")
        {
            title = "Пакет";
        }

        return new Option(title, $"{duration}  ·  {tariff.Price:0.##} ₽", discount,
            tariff.DurationMinutes, tariff, packageId == tariff.Id || offer?.Lines.Any(priceLine => priceLine.Id == tariff.Id) == true);
    });
    public string Savings
    {
        get
        {
            if (offer == null)
            {
                return "";
            }

            var diff = Math.Round(Hourly * offer.Request.Minutes / 60m, 2, MidpointRounding.AwayFromZero) * offer.Request.Count - offer.Total;

            if (diff > 0)
            {
                return $"Экономия {diff:0.##} ₽";
            }

            return "";
        }
    }

    bool updating;
    Offer? offer;
    Dictionary<int, SessionRow>? conflicts;

    public List<Zone> Zones => ui.Board.Zones;

    public int ZoneId
    {
        get => zoneId;
        set
        {
            if (Set(ref zoneId, value))
            {
                preferred = null;
                packageId = null;
                Update();
            }
        }
    }

    public string Time
    {
        get
        {
            if (IsNow)
            {
                return DateTime.Now.ToString("HH:mm");
            }

            return time;
        }

        set
        {
            if (Set(ref time, value))
            {
                exactStart = null;
                Update();
            }
        }
    }

    public DateTime? Day
    {
        get => day;
        set
        {
            if (Set(ref day, value))
            {
                exactStart = null;
                Notify(nameof(Time));
                Update();
            }
        }
    }

    public string Count
    {
        get => count;
        set
        {
            if (Set(ref count, value))
            {
                Update();
            }
        }
    }

    public string Minutes
    {
        get => minutes;
        set
        {
            if (Set(ref minutes, value))
            {
                packageId = null;
                Update();
            }
        }
    }

    public bool Card { get; set; }
    public bool IsNow => Day == DateTime.Today && string.IsNullOrWhiteSpace(time) && exactStart == null;
    public string Period { get; private set; } = "";

    public string Grace
    {
        get
        {
            if (offer == null)
            {
                return "";
            }

            return $"Бесплатно на завершение игры: {SessionTiming.GraceMinutes(TimeSpan.FromMinutes(offer.Request.Minutes))} мин";
        }
    }

    public string Error { get; private set; } = "";
    public string Hint { get; private set; } = "";
    public string Seats => string.Join(", ", chosen.Select(id => ui.Board.Places.Single(placeRow => placeRow.Id == id).Code));

    public string Lines
    {
        get
        {
            if (offer == null)
            {
                return "";
            }

            return string.Join(" + ", offer.Lines.Select(priceLine => $"{priceLine.Quantity} × {priceLine.Minutes} мин ({priceLine.Price * priceLine.Quantity:0.##} ₽)")) +
        $"  ·  {offer.PerPerson:0.##} ₽/чел.";
        }
    }

    public string Total
    {
        get
        {
            if (offer == null)
            {
                return "—";
            }

            return $"{offer.Total:N2} ₽";
        }
    }

    public bool CanChoose => offer != null;
    public bool Ready => offer != null && chosen.Count == offer.Request.Count;
    public FloorPlan? Map { get; private set; }
    public event Action<int>? Paid;
    public RelayCommand Search { get; }
    public RelayCommand Pay { get; }
    public RelayCommand Now { get; }
    public RelayCommand Duration { get; }
    public RelayCommand ChangeCount { get; }

    public BookingViewModel(Workspace ui, IBookingService service)
    {
        this.ui = ui;
        this.service = service;
        Pay = ui.Command(Confirm);
        Next = new RelayCommand(_ =>
        {
            if (Step == 0 || Ready)
            {
                Step = Math.Min(2, Step + 1);
            }
        });

        Back = new RelayCommand(_ => Step = Math.Max(0, Step - 1));
        Choose = new RelayCommand(value =>
        {
            if (value is not Option option)
            {
                return;
            }

            updating = true;
            Minutes = option.Minutes.ToString();
            packageId = option.Package?.Id;

            if (option.Package?.NightOnly == true)
            {
                if (Day == null || Day.Value.Date.AddHours(23) < DateTime.Now)
                {
                    var nextNight = DateTime.Today;

                    if (DateTime.Now.Hour >= 23)
                    {
                        nextNight = nextNight.AddDays(1);
                    }

                    Day = nextNight;
                }

                exactStart = null;
                Time = "23:00";
            }

            updating = false;
            Update();
        });

        Search = new RelayCommand(_ =>
        {
            preferred = null;
            Update();
        });

        Duration = new RelayCommand(value =>
        {
            string? enteredMinutes = value?.ToString();

            if (enteredMinutes == null)
            {
                enteredMinutes = "60";
            }

            Minutes = enteredMinutes;
        });

        ChangeCount = new RelayCommand(value =>
        {
            if (!int.TryParse(Count, out int currentCount))
            {
                currentCount = 1;
            }

            long updatedCount = currentCount;

            if (value?.ToString() == "+")
            {
                updatedCount++;
            }
            else
            {
                updatedCount--;
            }

            Count = Math.Clamp(updatedCount, 1, 10000).ToString();
        });

        Now = new RelayCommand(_ =>
        {
            updating = true;

            if (Rates.Any(tariff => tariff.Id == packageId && tariff.NightOnly))
            {
                packageId = null;
                Minutes = "60";
            }

            exactStart = null;
            Day = DateTime.Today;
            Time = "";
            updating = false;
            Notify(nameof(Time));
            Update();
        });

        ui.Changed += () =>
        {
            updating = true;
            int old = zoneId;
            int? saved = preferred, savedPackage = packageId;
            Notify(nameof(Zones));

            if (Zones.Any(zone => zone.Id == old))
            {
                ZoneId = old;
            }
            else if (Zones.Count > 0)
            {
                ZoneId = Zones[0].Id;
            }
            else
            {
                ZoneId = 0;
            }

            preferred = saved;

            if (Rates.Any(tariff => tariff.Id == savedPackage))
            {
                packageId = savedPackage;
            }
            else
            {
                packageId = null;
            }

            updating = false;
            Update(true);
        };
    }

    public void Prepare(PlaceRow place, DateTime? start)
    {
        updating = true;
        ClientName = ClientPhone = "";
        Step = 0;
        packageId = null;
        ZoneId = place.Place.ZoneId;
        preferred = place.Id;

        if (start.HasValue)
        {
            Day = start.Value.Date;
            Time = start.Value.ToString("HH:mm");
        }
        else
        {
            Day = DateTime.Today;
            Time = "";
        }

        exactStart = start;
        Count = "1";
        Minutes = "60";
        updating = false;
        Update();
    }

    public void RefreshTime()
    {
        Notify(nameof(Today));

        if (time == "" && exactStart == null && Day < DateTime.Today)
        {
            Day = DateTime.Today;
        }

        if (IsNow)
        {
            Notify(nameof(Time));
        }

        if (IsNow || offer != null && offer.Request.Start < DateTime.Now.AddMinutes(-1))
        {
            Update(true);
        }
    }

    void Update(bool preserve = false)
    {
        if (updating)
        {
            return;
        }

        var previous = chosen.ToArray();
        bool manuallyEmpty = Step == 1 && offer != null && previous.Length == 0;
        chosen.Clear();
        offer = null;
        conflicts = null;
        Hint = "";
        Period = "Зал сейчас";
        Error = Validate(out var request);

        if (request != null)
        {
            var result = service.Preview(ui.Board, request);
            conflicts = result.Conflicts;
            offer = result.Offer;
            Error = result.Error;
            var end = request.Start.AddMinutes(request.Minutes);
            string endFormat = "HH:mm";

            if (end.Date != request.Start.Date)
            {
                endFormat = "dd.MM HH:mm";
            }

            Period = $"{request.Start:dd.MM  HH:mm} – " + end.ToString(endFormat);

            if (offer != null)
            {
                if (preferred is int id && request.Count == 1)
                {
                    if (offer.Available.Any(place => place.Id == id))
                    {
                        chosen.Add(id);
                    }
                    else
                    {
                        Hint = "Это место недоступно. Выберите другое на плане.";
                    }
                }
                else if (preserve && (previous.Length > 0 || manuallyEmpty))
                {
                    chosen.AddRange(previous.Where(placeId => offer.Available.Any(place => place.Id == placeId)));

                    if (chosen.Count < previous.Length)
                    {
                        Hint = "Доступность изменилась. Проверьте места.";
                    }
                }
                else
                {
                    chosen.AddRange(offer.Suggested);
                }
            }
        }

        Notify(nameof(Breakdown));
        Notify(nameof(Calculation));
        Notify(nameof(CanChoose));
        Notify(nameof(Hours));
        Notify(nameof(Packages));
        Notify(nameof(Rate));
        Notify(nameof(Savings));
        Notify(nameof(IsNow));
        Notify(nameof(Period));
        Notify(nameof(Grace));
        Notify(nameof(Error));
        Notify(nameof(Total));
        Notify(nameof(Lines));
        Display();
    }

    string Validate(out Request? request)
    {
        request = null;

        if (!Zones.Any(zone => zone.Id == ZoneId))
        {
            return "Выберите зону.";
        }

        if (Day == null)
        {
            return "Выберите дату начала.";
        }

        DateTime start;

        if (exactStart.HasValue)
        {
            start = exactStart.Value;
        }
        else if (IsNow)
        {
            start = DateTime.Now;
        }
        else if (TimeOnly.TryParseExact(Time.Trim(), ["H:mm", "HH:mm"], CultureInfo.InvariantCulture,
                    DateTimeStyles.None, out var hour))
        {
            start = Day.Value.Date.Add(hour.ToTimeSpan());
        }
        else
        {
            return "Укажите время в формате ЧЧ:ММ.";
        }

        if (start < DateTime.Now.AddMinutes(-1))
        {
            return $"{start:dd.MM HH:mm} уже прошло. Выберите другое время или нажмите «Сейчас».";
        }

        if (!int.TryParse(Minutes, out int length) || length is < 1 or > 1440 ||
                    start > DateTime.MaxValue.AddMinutes(-length))
        {
            return "Проверьте дату и длительность (1–1440 мин).";
        }

        if (!int.TryParse(Count, out int number) || number < 1)
        {
            return "Укажите число игроков от 1.";
        }

        request = new Request(ZoneId, start, length, number, PackageId: packageId);

        return "";
    }

    void Pick(PlaceRow placeRow)
    {
        if (placeRow.Place.ZoneId != ZoneId)
        {
            if (packageId != null)
            {
                Hint = "Для другого зала выберите пакет этой зоны на шаге 1.";
                Notify(nameof(Hint));
                return;
            }

            ZoneId = placeRow.Place.ZoneId;
            chosen.Clear();
        }

        Hint = "";

        if (!placeRow.Place.IsOperational)
        {
            Hint = $"{placeRow.Code} на ремонте.";
        }
        else if (conflicts != null && conflicts.TryGetValue(placeRow.Id, out var session))
        {
            Hint = $"{placeRow.Code}: занято с {session.Start:dd.MM HH:mm} до {SessionText.Time(session.Timing.ReadyAt)}.";
        }
        else if (offer != null && offer.Available.Any(place => place.Id == placeRow.Id))
        {
            if (offer.Request.Count == 1)
            {
                chosen.Clear();
                chosen.Add(placeRow.Id);
                preferred = placeRow.Id;
            }
            else if (!chosen.Remove(placeRow.Id))
            {
                if (chosen.Count >= offer.Request.Count)
                {
                    Hint = "Сначала снимите выбор с одного из мест.";
                }
                else
                {
                    chosen.Add(placeRow.Id);
                }
            }
        }

        Display();
    }

    void Display()
    {
        Map = new FloorPlan(ui.Board, Pick, chosen, conflicts, ZoneId);

        if (Hint == "" && offer != null)
        {
            var seats = offer.Available.Where(candidatePlace => chosen.Contains(candidatePlace.Id)).ToList();

            if (!Ready)
            {
                Hint = $"Выбрано {chosen.Count} из {offer.Request.Count}. Укажите места на плане.";
            }
            else if (chosen.Count == 1)
            {
                Hint = "Нажмите свободное место, чтобы изменить выбор.";
            }
            else
            {
                bool sameRow = seats.Select(place => place.RowNumber).Distinct().Count() == 1;
                int firstPosition = seats.Min(place => place.PositionNumber);
                int lastPosition = seats.Max(place => place.PositionNumber);

                if (sameRow && lastPosition - firstPosition == seats.Count - 1)
                {
                    Hint = "Все игроки сидят рядом.";
                }
                else
                {
                    Hint = "Места расположены не подряд.";
                }
            }
        }

        ContactChanged();
        Notify(nameof(Map));
        Notify(nameof(Seats));
        Notify(nameof(Hint));
        Notify(nameof(Ready));
    }

    async Task Confirm()
    {
        if (!CanPay || offer == null)
        {
            return;
        }

        var quote = offer;

        if (Validate(out _) != "")
        {
            Update();
            return;
        }

        var ids = chosen.ToArray();
        var method = PaymentMethod.Cash;

        if (Card)
        {
            method = PaymentMethod.Card;
        }

        var contact = Contact;
        bool startNow = IsNow;
        Receipt? saved = null;

        try
        {
            bool paid = await ui.TakePayment(method, quote.Total, $"{Seats}\n{Period}   ·   {Count} чел.\n{Lines}",
                "Оплата", async () =>
                {
                    var startTime = quote.Request.Start;

                    if (startNow)
                    {
                        startTime = DateTime.Now;
                    }

                    var request = quote.Request with
                    {
                        Contact = contact,
                        Start = startTime
                    };
                    saved = await Workspace.Work(() => service.Book(quote with { Request = request }, ids, method, true));
                });

            if (!paid)
            {
                return;
            }
        }
        catch (ClubException ex)
        {
            await ui.Reload();
            Step = 1;
            Error = ex.Message;
            Notify(nameof(Error));
            return;
        }

        ClientName = ClientPhone = "";
        var receipt = saved!;
        Step = 0;
        packageId = null;
        preferred = null;
        chosen.Clear();
        Count = "1";
        Minutes = "60";
        Day = DateTime.Today;
        Time = "";
        exactStart = null;
        await ui.Reload($"Оплата №{receipt.PaymentId} • {receipt.Total:N2} ₽. Сеансы: {string.Join(", ", receipt.Sessions)}.");
        Paid?.Invoke(receipt.Sessions.First());
        ui.Go(2);
    }
}
