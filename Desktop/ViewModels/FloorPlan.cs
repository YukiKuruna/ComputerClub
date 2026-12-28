using DomainModel;
using Interfaces;

namespace Desktop.ViewModels;

public record Station(PlaceRow Data, double X, double Y, string Tone, bool Picked,
    bool Focused, string Stripe, string Hint, string Label, double Size);
public record Room(string Name, double X, double Y, double Width, double Height, List<Station> Stations);
public record Wall(double X, double Y, double EndX, double EndY);
public record Sign(double X, double Y, string Text);

public sealed class FloorPlan
{
    public List<Room> Rooms { get; } = [];
    public List<Wall> Walls { get; } = [];
    public List<Sign> Signs { get; } = [];
    public double Width { get; }
    public double Height { get; }
    public RelayCommand Select { get; }

    public FloorPlan(Board board, Action<PlaceRow> select, IEnumerable<int> selected,
        Dictionary<int, SessionRow>? conflicts = null, int? zoneId = null)
    {
        Select = new RelayCommand(parameter =>
        {
            if (parameter is PlaceRow row)
            {
                select(row);
            }
        });

        var picked = selected.ToHashSet();
        var byZone = board.Places.ToLookup(placeRow => placeRow.Place.ZoneId);
        bool Right(Zone currentZone) => currentZone.Kind is ZoneKind.Vip or ZoneKind.Console;
        int Columns(Zone currentZone) => byZone[currentZone.Id].Select(placeRow => placeRow.Place.PositionNumber).DefaultIfEmpty(1).Max();
        int Rows(Zone currentZone) => byZone[currentZone.Id].Select(placeRow => placeRow.Place.RowNumber).DefaultIfEmpty(1).Max();
        double Span(Zone currentZone) => currentZone.Kind switch
        {
            ZoneKind.Vip => 90 + Rows(currentZone) * 86,
            ZoneKind.Console => 30 + Columns(currentZone) * 68,
            _ => 56 + Columns(currentZone) * 54
        };
        double left = Math.Max(326, board.Zones.Where(candidateZone => !Right(candidateZone)).Select(Span).DefaultIfEmpty().Max());
        double right = Math.Max(302, board.Zones.Where(Right).Select(Span).DefaultIfEmpty().Max());
        double leftTop = 50, rightTop = 10, corridor = left + 10, far = corridor + 94;
        Width = far + right + 10;
        void Line(double roomLeft, double roomTop, double x2, double y2) => Walls.Add(new Wall(roomLeft, roomTop, x2, y2));

        foreach (var zone in board.Zones.OrderBy(candidateZone => candidateZone.Kind).ThenBy(candidateZone => candidateZone.Id))
        {
            bool vip = zone.Kind == ZoneKind.Vip, console = zone.Kind == ZoneKind.Console;
            bool onRight = Right(zone);
            double roomWidth = left;
            double roomLeft = 10;
            double roomTop = leftTop;

            if (onRight)
            {
                roomWidth = right;
                roomLeft = far;
                roomTop = rightTop;
            }

            double size = 38;
            double roomHeight;

            if (vip)
            {
                roomHeight = 54 + Columns(zone) * 48;
            }
            else if (console)
            {
                size = 54;
                roomHeight = 56 + Rows(zone) * 68;
            }
            else
            {
                roomHeight = 54 + Rows(zone) * 46 + (Rows(zone) - 1) / 2 * 31;
            }

            string stripe = zone.Kind switch
            {
                ZoneKind.Vip => "#44D8EF",
                ZoneKind.Console => "#73DC63",
                ZoneKind.Bootcamp => "#FAE146",
                _ => "#ED2029"
            };
            var desks = new List<Station>();

            foreach (var row in byZone[zone.Id])
            {
                var place = row.Place;
                int rowIndex = place.RowNumber - 1, columnIndex = place.PositionNumber - 1;

                // В VIP ряды вертикальные, в остальных зонах горизонтальные.
                double seatLeft, seatTop;

                if (vip)
                {
                    double spacing = Math.Min(170, roomWidth / Rows(zone));
                    seatLeft = (roomWidth - size - (Rows(zone) - 1) * spacing) / 2 + rowIndex * spacing;
                    seatTop = 40 + columnIndex * 48;
                }
                else
                {
                    int spacing = 54;

                    if (console)
                    {
                        spacing = 68;
                    }

                    seatLeft = (roomWidth - size - (Columns(zone) - 1) * spacing) / 2 + columnIndex * spacing;

                    if (console)
                    {
                        seatTop = 40 + rowIndex * 68;
                    }
                    else
                    {
                        seatTop = 40 + rowIndex * 46 + rowIndex / 2 * 31;
                    }
                }

                string tone = row.Tone;
                string hint = row.State;

                if (row.Until is DateTime until && place.IsOperational)
                {
                    hint += $"\nМесто доступно с {SessionText.Time(until)}";
                }

                if (row.Next is DateTime next)
                {
                    hint += $"\nСледующая бронь: {next:dd.MM HH:mm}";
                }

                if (conflicts != null && place.IsOperational)
                {
                    if (conflicts.TryGetValue(row.Id, out var session))
                    {
                        if (session.State == GameStatus.Booked)
                        {
                            tone = "held";
                        }
                        else
                        {
                            tone = "busy";
                        }

                        hint = $"Занято с {session.Start:dd.MM HH:mm} до {SessionText.Time(session.Timing.ReadyAt)}";
                    }
                    else
                    {
                        tone = "free";
                        hint = "Свободно на весь период";
                    }

                    if (row.Next is DateTime booking)
                    {
                        hint += $"\nБлижайшая бронь: {booking:dd.MM HH:mm}";
                    }
                }

                string label = row.Code.Split('-').Last();

                if (int.TryParse(label, out int number))
                {
                    label = number.ToString();

                    if (console)
                    {
                        label = "PS" + label;
                    }
                }

                string tip = $"{row.Code}  ·  {row.Zone}\nРяд {place.RowNumber}, позиция {place.PositionNumber}\n{hint}";
                desks.Add(new Station(row, seatLeft, seatTop, tone, picked.Contains(row.Id) && zoneId.HasValue,
                    picked.Contains(row.Id) && !zoneId.HasValue, stripe, tip, label, size));
            }

            Rooms.Add(new Room(zone.Name.ToUpperInvariant(), roomLeft, roomTop, roomWidth, roomHeight, desks));
            double door = roomLeft + roomWidth;
            double outside = roomLeft;

            if (onRight)
            {
                door = roomLeft;
                outside = roomLeft + roomWidth;
            }

            Line(roomLeft, roomTop, roomLeft + roomWidth, roomTop);
            Line(outside, roomTop, outside, roomTop + roomHeight);
            Line(door, roomTop, door, roomTop + roomHeight / 2 - 23);
            Line(door, roomTop + roomHeight / 2 + 23, door, roomTop + roomHeight);

            if (onRight)
            {
                rightTop += roomHeight;
            }
            else
            {
                leftTop += roomHeight;
            }
        }

        // Центральный проход соединяет обе стороны зала и выходит к стойке.
        Line(corridor, 50, far, 50);
        Line(far, 10, far, 50);
        Line(10, leftTop, corridor, leftTop);
        Line(far, rightTop, far + right, rightTop);
        double lobby = Math.Max(leftTop, rightTop) + 88;
        Line(10, leftTop, 10, lobby);
        Line(10, lobby, corridor + 15, lobby);
        Line(corridor + 79, lobby, far + right, lobby);
        Line(far + right, rightTop, far + right, lobby);
        Line(120, leftTop, 120, lobby - 58);
        Line(120, lobby - 19, 120, lobby);
        Line(far + 42, lobby - 49, far + right - 42, lobby - 49);
        Signs.Add(new Sign(54, lobby - 52, "WC"));
        Signs.Add(new Sign(far + right / 2 - 69, lobby - 37, "АДМИНИСТРАТОР"));
        Signs.Add(new Sign(corridor + 30, lobby + 5, "ВХОД"));
        Height = lobby + 31;
    }
}
