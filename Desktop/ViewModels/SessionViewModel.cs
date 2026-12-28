using Interfaces;
using DomainModel;

namespace Desktop.ViewModels;

public sealed class SessionViewModel : ViewModelBase
{
    readonly Workspace ui;
    readonly IBookingService service;
    SessionRow? selected;
    string filter = "", extra = "60";
    bool editing, refreshing;
    Offer? continuation;

    private int? filteredPlaceId;

    public bool HasPlaceFilter => filteredPlaceId.HasValue;
    public RelayCommand ClearFilters { get; }

    public string JournalTitle
    {
        get
        {
            var place = ui.Board.Places.FirstOrDefault(place => place.Id == filteredPlaceId);

            if (place == null)
            {
                return "Журнал сеансов";
            }

            return "Сеансы места · " + place.Code;
        }
    }

    public string Filter
    {
        get => filter;
        set
        {
            if (Set(ref filter, value))
            {
                Notify(nameof(Rows));
            }
        }
    }

    public IEnumerable<SessionRow> Rows
    {
        get
        {
            string key = Filter.Trim();
            string digits = BookingContact.Digits(key);

            if (digits.Length == 11 && digits[0] == '8')
            {
                digits = "7" + digits[1..];
            }

            IEnumerable<SessionRow> sessions = ui.Board.Sessions;

            if (filteredPlaceId.HasValue)
            {
                int placeId = filteredPlaceId.Value;
                sessions = sessions.Where(session => session.PlaceId == placeId ||
                    session.PlaceHistoryIds.Contains(placeId));
            }

            if (key.Length == 0)
            {
                return sessions;
            }

            return sessions.Where(candidateSession =>
                $"{candidateSession.Code} {candidateSession.Id} {candidateSession.Status} {candidateSession.Zone} {candidateSession.ClientName}".Contains(key, StringComparison.OrdinalIgnoreCase) ||
                digits.Length > 0 && key.All(character => char.IsAsciiDigit(character) || "+() -".Contains(character)) &&
                candidateSession.ClientPhone?.Contains(digits) == true);
        }
    }

    public SessionRow? Selected
    {
        get => selected;
        set
        {
            if (refreshing)
            {
                return;
            }

            if (selected?.Id != value?.Id || selected?.PlaceId != value?.PlaceId)
            {
                Editing = false;
            }

            Set(ref selected, value);
            Notify(nameof(CanExtend));
            Notify(nameof(CanFinish));
            Notify(nameof(Details));
            Notify(nameof(Instruction));

            if (!CanExtend)
            {
                Editing = false;
            }

            if (Editing)
            {
                Calculate();
            }
        }
    }

    public bool CanExtend => Selected is { State: GameStatus.Active or GameStatus.Booked } session && session.End > DateTime.Now;
    public bool CanFinish => Selected is { State: GameStatus.Active } session && session.End > DateTime.Now;

    public string Details
    {
        get
        {
            if (Selected == null)
            {
                return "Выберите сеанс";
            }

            string details = "";

            if (Selected.ClientName != null)
            {
                details = $"{Selected.ClientName}   {Selected.ClientPhone}   /   ";
            }

            details += $"№{Selected.Id}   /   {Selected.History}   /   {Selected.Tariffs}";

            if (Selected.Returned > 0)
            {
                details += $"   /   Возврат: {Selected.Returned:N2} ₽";
            }

            return details;
        }
    }

    public string Instruction => Selected switch
    {
        { State: GameStatus.Booked } session => $"Бронь оплачена. Сеанс начнётся автоматически {session.Start:dd.MM HH:mm}.",
        { State: GameStatus.Active } session => SessionText.Schedule(session.Timing),
        { ActualStart: not null } session when session.ActualEnd < session.End && session.Timing.ReadyAt > DateTime.Now =>
            $"Игра закончена в {session.ActualEnd:HH:mm}. Место доступно с {SessionText.Time(session.Timing.ReadyAt)}.",
        { ActualStart: not null } session when session.Timing.ReadyAt > DateTime.Now =>
            $"Сеанс завершён. {SessionText.Schedule(session.Timing)}",
        { ActualStart: null } => "Игра не начиналась.",
        { } session => $"Фактическое время игры: {session.ActualStart:dd.MM HH:mm} – {session.ActualEnd:dd.MM HH:mm}.",
        _ => ""
    };
    public bool Editing
    {
        get => editing;
        private set => Set(ref editing, value);
    }

    public string Extra
    {
        get => extra;
        set
        {
            if (Set(ref extra, value))
            {
                Calculate();
            }
        }
    }

    bool card;

    public bool Card
    {
        get => card;
        set => Set(ref card, value);
    }

    public bool Ready => continuation != null;
    public string Quote { get; private set; } = "";
    public RelayCommand Finish { get; }
    public RelayCommand Extend { get; }
    public RelayCommand Cancel { get; }
    public RelayCommand Pay { get; }

    public void ShowPlaceSessions(int? placeId)
    {
        filteredPlaceId = placeId;
        Filter = "";
        Editing = false;

        Notify(nameof(HasPlaceFilter));
        Notify(nameof(JournalTitle));
        Notify(nameof(Rows));

        var sessions = Rows.ToList();
        Selected = sessions.FirstOrDefault(session => session.State == GameStatus.Active);

        if (Selected == null)
        {
            Selected = sessions.Where(session => session.State == GameStatus.Booked)
                .OrderBy(session => session.Start).FirstOrDefault();
        }

        if (Selected == null)
        {
            Selected = sessions.OrderByDescending(session => session.Start).FirstOrDefault();
        }
    }

    public void FocusSession(int id)
    {
        // После новой оплаты прежний фильтр не должен скрывать новый сеанс.
        ShowPlaceSessions(null);
        Selected = Rows.FirstOrDefault(session => session.Id == id);
    }

    public SessionViewModel(Workspace ui, IBookingService service)
    {
        this.ui = ui;
        this.service = service;
        ClearFilters = new RelayCommand(_ => ShowPlaceSessions(null));
        Finish = ui.Command(async () =>
        {
            if (!CanFinish || Selected == null)
            {
                return;
            }

            var session = Selected;

            if (!ui.Dialogs.Confirm($"Завершить игру на {session.Code} досрочно? Неиспользованное время не возвращается.",
                "Закрытие сеанса"))
            {
                return;
            }

            await Workspace.Work(() => service.Finish(session.Id));
            await ui.Reload($"Сеанс №{session.Id} завершён.");
        });

        Extend = new RelayCommand(_ =>
        {
            if (!CanExtend)
            {
                return;
            }

            Editing = true;
            Extra = "60";
            Calculate();
        });

        Cancel = new RelayCommand(_ => Editing = false);
        Pay = ui.Command(Confirm);
        ui.Changed += () =>
        {
            var id = Selected?.Id;
            Notify(nameof(JournalTitle));
            refreshing = true;
            Notify(nameof(Rows));
            refreshing = false;
            var previousSelection = Rows.FirstOrDefault(item => item.Id == id);

            if (previousSelection == null)
            {
                previousSelection = Rows.FirstOrDefault();
            }

            Selected = previousSelection;
            Notify(nameof(Selected));
        };
    }

    void Calculate()
    {
        continuation = null;

        if (!Editing || Selected == null)
        {
            return;
        }

        var place = ui.Board.Places.Single(placeRow => placeRow.Id == Selected.PlaceId);

        if (!int.TryParse(Extra, out var minutes) || minutes is < 1 or > 1440)
        {
            Quote = "Введите от 1 до 1440 минут.";
        }
        else
        {
            var request = new Request(place.Place.ZoneId, Selected.End, minutes, 1, Selected.Id);
            var preview = service.Preview(ui.Board, request);

            if (!place.Place.IsOperational)
            {
                Quote = "Это место на ремонте.";
            }
            else if (preview.Offer == null)
            {
                Quote = preview.Error;
            }
            else
            {
                continuation = preview.Offer;
                var timing = SessionTiming.For(Selected.Start, request.Start.AddMinutes(minutes));
                Quote = $"{place.Code}   /   {SessionText.Schedule(timing)}   /   Доплата: {continuation.Total:N2} ₽";
            }
        }

        Notify(nameof(Quote));
        Notify(nameof(Ready));
    }

    async Task Confirm()
    {
        if (!Editing || continuation == null || Selected == null)
        {
            return;
        }

        int place = Selected.PlaceId;
        var quote = continuation;
        var method = PaymentMethod.Cash;

        if (Card)
        {
            method = PaymentMethod.Card;
        }

        if (!await ui.TakePayment(method, quote.Total, $"{Quote}\nПродлится текущий сеанс №{Selected.Id}.",
                    "Дополнительное время", async () =>
                    {
                        await Workspace.Work(() => service.Book(quote, [place], method, true));
                    }))
        {
            return;
        }

        Editing = false;
        int id = quote.Request.AfterSessionId!.Value;
        await ui.Reload($"Сеанс №{id} продлён до {quote.Request.Start.AddMinutes(quote.Request.Minutes):dd.MM HH:mm}.");
        Selected = Rows.FirstOrDefault(session => session.Id == id);
    }
}
