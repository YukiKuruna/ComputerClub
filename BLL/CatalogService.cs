using DomainModel;
using Interfaces;

namespace BLL;

public sealed class CatalogService(IUnitFactory factory) : ICatalogService
{
    private void Edit(Action<IUnitOfWork> change)
    {
        using var db = factory.Open();
        db.BeginWrite();
        change(db);
        db.Commit();
    }

    private static string Required(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new ClubException("Заполните название или код.");
        }

        return value.Trim();
    }

    public void SaveZone(Zone zone) => Edit(db =>
    {
        var repo = db.Repo<Zone>();
        var name = Required(zone.Name);

        if (repo.All.ToList().Any(candidateZone => candidateZone.Id != zone.Id && candidateZone.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            throw new ClubException("Зона с таким названием уже есть.");
        }

        Zone row;

        if (zone.Id == 0)
        {
            row = new Zone();
        }
        else
        {
            row = repo.Get(zone.Id);
        }

        if (row.Id != 0 && row.Kind != zone.Kind && db.Repo<GamingPlace>().All.Any(place => place.ZoneId == zone.Id))
        {
            throw new ClubException("Нельзя менять тип зоны с оборудованием.");
        }

        row.Name = name;
        row.Kind = zone.Kind;

        if (zone.Id == 0)
        {
            repo.Add(row);
        }
    });
    public void SavePlace(GamingPlace place) => Edit(db =>
    {
        db.Repo<Zone>().Get(place.ZoneId);
        var code = Required(place.Code).ToUpperInvariant();

        if (place.RowNumber is < 1 or > 100 || place.PositionNumber is < 1 or > 100)
        {
            throw new ClubException("Ряд и позиция должны быть от 1 до 100.");
        }

        var repo = db.Repo<GamingPlace>();

        if (repo.All.Any(candidatePlace => candidatePlace.Id != place.Id && candidatePlace.Code == code))
        {
            throw new ClubException("Код уже используется.");
        }

        if (repo.All.Any(candidatePlace => candidatePlace.Id != place.Id && candidatePlace.ZoneId == place.ZoneId &&
                    candidatePlace.RowNumber == place.RowNumber && candidatePlace.PositionNumber == place.PositionNumber))
        {
            throw new ClubException("Позиция в этом ряду уже занята.");
        }

        GamingPlace row;

        if (place.Id == 0)
        {
            row = new GamingPlace();
        }
        else
        {
            row = repo.Get(place.Id);
        }

        if (row.Id != 0 && place.ZoneId != row.ZoneId && db.Repo<SessionPlacement>().All.Any(placement => placement.GamingPlaceId == place.Id))
        {
            throw new ClubException("Место с историей сеансов нельзя переносить между зонами.");
        }

        row.Code = code;
        row.RowNumber = place.RowNumber;
        row.PositionNumber = place.PositionNumber;
        row.ZoneId = place.ZoneId;

        if (place.Id == 0)
        {
            repo.Add(row);
        }
    });
    public void SaveTariff(Tariff tariff) => Edit(db =>
    {
        db.Repo<Zone>().Get(tariff.ZoneId);

        if (tariff.DurationMinutes is < 1 or > 1440 || tariff.Price is <= 0 or > 1000000 ||
            decimal.Round(tariff.Price, 2) != tariff.Price)
        {
            throw new ClubException("Укажите 1–1440 минут и цену до 1 000 000 ₽ с точностью до копеек.");
        }

        var repo = db.Repo<Tariff>();

        if (tariff.IsActive && repo.All.Any(candidateTariff => candidateTariff.Id != tariff.Id && candidateTariff.ZoneId == tariff.ZoneId &&
            candidateTariff.IsActive && candidateTariff.DurationMinutes == tariff.DurationMinutes))
        {
            throw new ClubException("Уже есть активный тариф такой длительности в этой зоне.");
        }

        Tariff row;

        if (tariff.Id == 0)
        {
            row = new Tariff();
        }
        else
        {
            row = repo.Get(tariff.Id);
        }

        row.Name = Required(tariff.Name);
        row.DurationMinutes = tariff.DurationMinutes;
        row.Price = tariff.Price;

        if (tariff.NightOnly && tariff.DurationMinutes != 540)
        {
            throw new ClubException("Пакет 23:00–08:00 должен длиться 540 минут.");
        }

        row.NightOnly = tariff.NightOnly;
        row.IsActive = tariff.IsActive;
        row.ZoneId = tariff.ZoneId;

        if (tariff.Id == 0)
        {
            repo.Add(row);
        }
    });
    public void DeleteZone(int id) => Edit(db => db.Repo<Zone>().Remove(db.Repo<Zone>().Get(id)));
    public void DeletePlace(int id) => Edit(db => db.Repo<GamingPlace>().Remove(db.Repo<GamingPlace>().Get(id)));
    public void DeleteTariff(int id) => Edit(db => db.Repo<Tariff>().Remove(db.Repo<Tariff>().Get(id)));
}
