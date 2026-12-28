using DomainModel;
using Microsoft.EntityFrameworkCore;
using System.Text.RegularExpressions;

namespace DAL;

public sealed class ClubContext(DbContextOptions<ClubContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder b)
    {
        b.Entity<Payment>().HasOne<GameSession>().WithMany().HasForeignKey(payment => payment.ForSessionId);
        b.Entity<Zone>().ToTable("zones").HasIndex(zone => zone.Name).IsUnique();
        b.Entity<GamingPlace>().ToTable("gaming_places").HasIndex(place => place.Code).IsUnique();
        b.Entity<GamingPlace>().HasIndex(place => new { place.ZoneId, place.RowNumber, place.PositionNumber }).IsUnique();
        b.Entity<Tariff>().ToTable("tariffs").HasIndex(tariff => new { tariff.ZoneId, tariff.DurationMinutes })
            .IsUnique().HasFilter("is_active");
        b.Entity<GameSession>().ToTable("game_sessions");
        b.Entity<Payment>().ToTable("payments");
        b.Entity<ClientGroup>().ToTable("client_groups");
        b.Entity<SessionPlacement>().ToTable("session_placements")
            .HasIndex(placement => new { placement.GamingPlaceId, placement.StartTime, placement.EndTime });
        b.Entity<SessionTariff>().ToTable("session_tariffs").HasIndex(sessionTariff => new { sessionTariff.SessionId, sessionTariff.TariffId }).IsUnique();
        b.Entity<Incident>().ToTable("incidents");
        b.Entity<Refund>().ToTable("refunds").HasIndex(refund => refund.SessionId).IsUnique();

        b.Entity<GamingPlace>().HasOne<Zone>().WithMany().HasForeignKey(place => place.ZoneId);
        b.Entity<Tariff>().HasOne<Zone>().WithMany().HasForeignKey(tariff => tariff.ZoneId);
        b.Entity<GameSession>().HasOne<Payment>().WithMany().HasForeignKey(game => game.PaymentId);
        b.Entity<GameSession>().HasOne<ClientGroup>().WithMany().HasForeignKey(game => game.GroupId);
        b.Entity<SessionPlacement>().HasOne<GameSession>().WithMany().HasForeignKey(placement => placement.SessionId);
        b.Entity<SessionPlacement>().HasOne<GamingPlace>().WithMany().HasForeignKey(placement => placement.GamingPlaceId);
        b.Entity<SessionTariff>().HasOne<GameSession>().WithMany().HasForeignKey(sessionTariff => sessionTariff.SessionId);
        b.Entity<SessionTariff>().HasOne<Tariff>().WithMany().HasForeignKey(sessionTariff => sessionTariff.TariffId);
        b.Entity<Incident>().HasOne<GamingPlace>().WithMany().HasForeignKey(incident => incident.GamingPlaceId);
        b.Entity<Incident>().HasOne<GameSession>().WithMany().HasForeignKey(incident => incident.SessionId);
        b.Entity<Refund>().HasOne<GameSession>().WithMany().HasForeignKey(refund => refund.SessionId);

        foreach (var type in b.Model.GetEntityTypes())
        {
            foreach (var key in type.GetForeignKeys())
            {
                key.DeleteBehavior = DeleteBehavior.Restrict;
            }

            foreach (var property in type.GetProperties())
            {
                property.SetColumnName(Regex.Replace(property.Name, "([a-z])([A-Z])", "$1_$2").ToLowerInvariant());
                var propertyType = Nullable.GetUnderlyingType(property.ClrType);

                if (propertyType == null)
                {
                    propertyType = property.ClrType;
                }

                if (propertyType == typeof(DateTime))
                {
                    property.SetColumnType("timestamp without time zone");
                }

                if (propertyType == typeof(decimal))
                {
                    property.SetColumnType("numeric(12,2)");
                }
            }
        }
    }
}
