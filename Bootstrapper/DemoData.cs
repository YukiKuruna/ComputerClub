using DomainModel;
using Interfaces;

namespace Bootstrapper;

internal static class DemoData
{
    internal static void Seed(IUnitFactory factory, DateTime now)
    {
        using var db = factory.Open();
        db.BeginWrite();

        if (db.Repo<Zone>().All.Any())
        {
            return;
        }

        void CreateZone(string name, ZoneKind kind, string prefix, int count, int width, decimal[] rates)
        {
            var zone = new Zone { Name = name, Kind = kind };
            db.Repo<Zone>().Add(zone);
            db.Save();
            int[] minutes = [30, 60, 180, 300, 540, 1440];
            string[] names = ["Полчаса", "Час", "Три часа", "Пять часов", "Ночь", "Сутки"];
            rates = [.. rates, rates[1] * 5, rates[1] * 9];

            for (int index = 0; index < rates.Length; index++)
            {
                db.Repo<Tariff>().Add(new Tariff
                {
                    ZoneId = zone.Id,
                    Name = names[index],
                    DurationMinutes = minutes[index],
                    NightOnly = minutes[index] == 540,
                    Price = rates[index]
                });
            }

            for (int index = 0; index < count; index++)
            {
                db.Repo<GamingPlace>().Add(new GamingPlace
                {
                    Code = $"{prefix}-{index + 1:00}",
                    ZoneId = zone.Id,
                    RowNumber = index / width + 1,
                    PositionNumber = index % width + 1
                });
            }
        }

        CreateZone("Standard", ZoneKind.Standard, "PC", 20, 5, [120, 200, 500, 700]);
        CreateZone("VIP", ZoneKind.Vip, "VIP", 10, 5, [180, 300, 800, 1200]);
        CreateZone("Bootcamp", ZoneKind.Bootcamp, "BC", 5, 5, [200, 350, 950, 1500]);
        CreateZone("PlayStation", ZoneKind.Console, "PS", 4, 4, [230, 400, 1100, 1700]);
        db.Save();
        var seats = db.Repo<GamingPlace>().All.ToDictionary(place => place.Code);
        var tariffs = db.Repo<Tariff>().All.ToList();
        var anchor = now.Date.AddHours(now.Hour).AddMinutes(now.Minute);
        void Game(string code, int offset, int minutes, PaymentMethod method)
        {
            var place = seats[code];
            var tariff = tariffs.Single(tariff => tariff.ZoneId == place.ZoneId && tariff.DurationMinutes == minutes);
            var start = anchor.AddMinutes(offset);
            var paidAt = start;

            if (start > now)
            {
                paidAt = anchor;
            }

            var payment = new Payment { PaidAt = paidAt, Amount = tariff.Price, Method = method };
            db.Repo<Payment>().Add(payment);
            db.Save();
            var game = new GameSession
            {
                PaymentId = payment.Id,
                StartTime = start,
                PlannedEndTime = start.AddMinutes(minutes),
                TotalCost = tariff.Price
            };

            if (start <= now)
            {
                game.Start(start);
            }

            if (game.PlannedEndTime <= now)
            {
                game.Finish(now);
            }

            db.Repo<GameSession>().Add(game);
            db.Save();
            db.Repo<SessionPlacement>().Add(new SessionPlacement
            {
                GamingPlaceId = place.Id,
                SessionId = game.Id,
                StartTime = start,
                EndTime = game.PlannedEndTime
            });
            db.Repo<SessionTariff>().Add(new SessionTariff
            {
                SessionId = game.Id,
                TariffId = tariff.Id,
                Quantity = 1,
                DurationMinutesAtBooking = minutes,
                UnitPriceAtBooking = tariff.Price
            });
        }

        Game("PC-02", -45, 180, PaymentMethod.Cash);
        Game("PC-10", 90, 60, PaymentMethod.Card);
        Game("VIP-03", -35, 180, PaymentMethod.Card);

        for (int index = 1; index <= 4; index++)
        {
            Game($"PS-{index:00}", -120, 300, PaymentMethod.Card);
        }

        for (int index = 1; index <= 7; index++)
        {
            Game($"PC-{index:00}", -1440 * index, 180, PaymentMethod.Cash);
            Game($"VIP-{index:00}", -1440 * index - 95, 60, PaymentMethod.Card);
        }

        seats["PC-16"].IsOperational = false;
        db.Repo<Incident>().Add(new Incident
        {
            GamingPlaceId = seats["PC-16"].Id,
            Description = "Не включается монитор",
            OccurredAt = anchor.AddMinutes(-42)
        });

        db.Commit();
    }
}
