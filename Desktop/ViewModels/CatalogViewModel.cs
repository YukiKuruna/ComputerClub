using Interfaces;
using DomainModel;
using System.Globalization;

namespace Desktop.ViewModels;

public record CatalogItem(int Id, string Title, string Details, string Zone);

public sealed class CatalogViewModel : ViewModelBase
{
    readonly Workspace ui;
    int tab;
    CatalogItem? current;

    public int Tab
    {
        get => tab;
        set
        {
            if (Set(ref tab, value))
            {
                Refresh();
            }
        }
    }

    public CatalogItem? Current
    {
        get => current;
        set
        {
            if (Set(ref current, value))
            {
                Fill();
            }
        }
    }

    public List<Zone> Zones => ui.Board.Zones;
    public List<CatalogItem> Rows { get; private set; } = [];
    public int ZoneId { get; set; }
    public int Kind { get; set; }
    public string Name { get; set; } = "";
    public string Row { get; set; } = "1";
    public string Position { get; set; } = "1";
    public string Price { get; set; } = "";
    public string Minutes { get; set; } = "60";
    public bool Night { get; set; }
    public bool Active { get; set; } = true;

    public string Mode
    {
        get
        {
            if (Current == null)
            {
                return "Новая запись";
            }

            return $"Запись №{Current.Id}";
        }
    }

    public RelayCommand New { get; }
    public RelayCommand Save { get; }
    public RelayCommand Delete { get; }

    public CatalogViewModel(Workspace ui, ICatalogService service)
    {
        this.ui = ui;
        ui.Changed += Refresh;
        New = new RelayCommand(_ =>
        {
            Current = null;
            Fill();
        });

        Save = ui.Command(async () =>
        {
            if (string.IsNullOrWhiteSpace(Name))
            {
                ui.Dialogs.Alert("Введите название или код.");
                return;
            }

            if (Tab != 0 && !Zones.Any(candidateZone => candidateZone.Id == ZoneId))
            {
                ui.Dialogs.Alert("Выберите зону.");
                return;
            }

            int id = 0;

            if (Current != null)
            {
                id = Current.Id;
            }

            if (Tab == 0)
            {
                var zone = new Zone { Id = id, Name = Name, Kind = (ZoneKind)Kind };
                await Workspace.Work(() => service.SaveZone(zone));
            }
            else if (Tab == 1)
            {
                if (!int.TryParse(Row, out int row) || !int.TryParse(Position, out int pos))
                {
                    ui.Dialogs.Alert("Введите номера ряда и позиции.");
                    return;
                }

                var place = new GamingPlace { Id = id, Code = Name, ZoneId = ZoneId, RowNumber = row, PositionNumber = pos };
                await Workspace.Work(() => service.SavePlace(place));
            }
            else
            {
                if (!int.TryParse(Minutes, out int length) ||
                    !decimal.TryParse(Price.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal price))
                {
                    ui.Dialogs.Alert("Проверьте цену и длительность.");
                    return;
                }

                var tariff = new Tariff { Id = id, ZoneId = ZoneId, Name = Name, Price = price, DurationMinutes = length, IsActive = Active, NightOnly = Night };
                await Workspace.Work(() => service.SaveTariff(tariff));
            }

            await ui.Reload("Изменения сохранены.");
        });

        Delete = ui.Command(async () =>
        {
            if (Current == null || !ui.Dialogs.Confirm($"Удалить «{Current.Title}»?"))
            {
                return;
            }

            int id = Current.Id;

            if (Tab == 0)
            {
                await Workspace.Work(() => service.DeleteZone(id));
            }
            else if (Tab == 1)
            {
                await Workspace.Work(() => service.DeletePlace(id));
            }
            else
            {
                await Workspace.Work(() => service.DeleteTariff(id));
            }

            await ui.Reload("Запись удалена.");
        });
    }

    void Refresh()
    {
        string ZoneName(int id) => Zones.Single(zone => zone.Id == id).Name;
        string TariffDescription(Tariff tariff)
        {
            string description = $"{tariff.DurationMinutes} мин   /   {tariff.Price:N2} ₽ ";

            if (!tariff.IsActive)
            {
                description += "(выключен)";
            }

            return description;
        }

        Rows = Tab switch
        {
            0 => Zones.Select(zone => new CatalogItem(zone.Id, zone.Name, zone.Kind.ToString(), "")).ToList(),
            1 => ui.Board.Places.Select(placeRow => new CatalogItem(placeRow.Id, placeRow.Code,
                $"Ряд {placeRow.Place.RowNumber}, позиция {placeRow.Place.PositionNumber}", placeRow.Zone)).ToList(),
            _ => ui.Board.Tariffs.Select(tariff => new CatalogItem(tariff.Id, tariff.Name,
                TariffDescription(tariff), ZoneName(tariff.ZoneId))).ToList()
        };
        current = null;
        Notify(nameof(Rows));
        Notify(nameof(Zones));
        Notify(nameof(Current));
        Fill();
    }

    void Fill()
    {
        // Начальные значения для новой записи.
        Name = "";
        ZoneId = 0;

        if (Zones.Count > 0)
        {
            ZoneId = Zones[0].Id;
        }

        Kind = (int)ZoneKind.Standard;
        Row = "1";
        Position = "1";
        Minutes = "60";
        Price = "";
        Night = false;
        Active = true;

        if (current != null)
        {
            Name = current.Title;

            if (Tab == 0)
            {
                var zone = Zones.FirstOrDefault(zone => zone.Id == current.Id);

                if (zone != null)
                {
                    Kind = (int)zone.Kind;
                }
            }
            else if (Tab == 1)
            {
                var place = ui.Board.Places.FirstOrDefault(row => row.Id == current.Id)?.Place;

                if (place != null)
                {
                    ZoneId = place.ZoneId;
                    Row = place.RowNumber.ToString();
                    Position = place.PositionNumber.ToString();
                }
            }
            else if (Tab == 2)
            {
                var tariff = ui.Board.Tariffs.FirstOrDefault(tariff => tariff.Id == current.Id);

                if (tariff != null)
                {
                    ZoneId = tariff.ZoneId;
                    Minutes = tariff.DurationMinutes.ToString();
                    Price = tariff.Price.ToString("0.##");
                    Night = tariff.NightOnly;
                    Active = tariff.IsActive;
                }
            }
        }

        foreach (string key in new[] { "Mode", "Name", "ZoneId", "Kind", "Row", "Position", "Minutes", "Price", "Active", "Night" })
        {
            Notify(key);
        }
    }
}
