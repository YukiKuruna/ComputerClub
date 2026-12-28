using Interfaces;
using DomainModel;

namespace Desktop.ViewModels;

public sealed class HallViewModel : ViewModelBase
{
    readonly Workspace ui;
    PlaceRow? selected;

    public PlaceRow? Selected
    {
        get => selected;
        set
        {
            Set(ref selected, value);
            var highlightedPlaces = new List<int>();

            if (value != null)
            {
                highlightedPlaces.Add(value.Id);
            }

            Map = new FloorPlan(ui.Board, placeRow => Selected = placeRow, highlightedPlaces);
            Notify(nameof(Map));
            Notify(nameof(CanBook));
            Notify(nameof(Details));
            Notify(nameof(Schedule));
        }
    }

    public string Schedule
    {
        get
        {
            var upcomingSessions = ui.Board.Sessions
                .Where(session => session.PlaceId == Selected?.Id)
                .Where(session => session.State == GameStatus.Active || session.State == GameStatus.Booked)
                .OrderBy(session => session.Start)
                .Take(5)
                .ToList();

            if (upcomingSessions.Count == 0)
            {
                return "Нет предстоящих сеансов";
            }

            return string.Join("\n", upcomingSessions.Select(session =>
                $"{session.Start:dd.MM HH:mm} – {session.End:dd.MM HH:mm}   {session.Status}"));
        }
    }

    public FloorPlan? Map { get; private set; }
    public string Overview => $"Свободно {ui.Board.Places.Count(placeRow => placeRow.Tone == "free")} из {ui.Board.Places.Count}    /    На ремонте: {ui.Board.Places.Count(placeRow => placeRow.Tone == "fault")}";
    public bool CanBook => Selected?.Place.IsOperational == true;

    public string Details
    {
        get
        {
            if (Selected == null)
            {
                return "Выберите место на плане";
            }

            var text = $"{Selected.Zone}   /   Ряд {Selected.Place.RowNumber}   /   Место {Selected.Place.PositionNumber}";
            var current = ui.Board.Sessions.FirstOrDefault(session => session.Id == Selected.SessionId);

            if (current == null || !Selected.Place.IsOperational)
            {
                return text;
            }

            if (current.ActualEnd < current.End)
            {
                return text + $"\n\nМесто доступно с {SessionText.Time(current.Timing.ReadyAt)}";
            }

            return text + "\n\n" + SessionText.Schedule(current.Timing, "\n");
        }
    }

    public RelayCommand Reserve { get; }
    public RelayCommand Fault { get; }
    public RelayCommand ShowSession { get; }

    public HallViewModel(Workspace ui, BookingViewModel booking, FaultViewModel faults, SessionViewModel sessions)
    {
        this.ui = ui;
        Reserve = new RelayCommand(_ =>
        {
            if (Selected == null)
            {
                return;
            }

            booking.Prepare(Selected, null);
            ui.Go(1);
        });

        Fault = new RelayCommand(_ =>
        {
            faults.Place = Selected;
            ui.Go(3);
        });

        ShowSession = new RelayCommand(_ =>
        {
            if (Selected == null)
            {
                return;
            }

            sessions.ShowPlaceSessions(Selected.Id);
            ui.Go(2);
        });

        ui.Changed += () =>
        {
            Notify(nameof(Overview));
            var previousSelection = ui.Board.Places.FirstOrDefault(item => item.Id == Selected?.Id);

            if (previousSelection == null)
            {
                previousSelection = ui.Board.Places.FirstOrDefault();
            }

            Selected = previousSelection;
        };
    }
}
