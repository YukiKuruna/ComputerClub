using Interfaces;
using BLL;
using DAL;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace Bootstrapper;

public class ClubClock : IClock
{
    public DateTime Now => DateTime.Now;
}

public static class Composition
{
    // Проверяем наличие БД до первого подключения EF к ней.
    // Это не требует разбирать локализованный ответ о несуществующей базе.
    private static void PrepareDatabase(string connection)
    {
        var settings = new NpgsqlConnectionStringBuilder(connection);
        var name = settings.Database;

        if (name == null)
        {
            name = "";
        }

        if (string.IsNullOrWhiteSpace(name) || name is "postgres" or "template0" or "template1")
        {
            throw new InvalidOperationException("Укажите отдельную базу для курсовой.");
        }

        settings.Database = "postgres";

        using var admin = new NpgsqlConnection(settings.ConnectionString);
        admin.Open();

        using var exists = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM pg_database WHERE datname = @name)", admin);
        exists.Parameters.AddWithValue("name", name);

        if (exists.ExecuteScalar() is true)
        {
            return;
        }

        using var builder = new NpgsqlCommandBuilder();

        using var create = new NpgsqlCommand("CREATE DATABASE " + builder.QuoteIdentifier(name), admin);

        try
        {
            create.ExecuteNonQuery();
        }
        catch (PostgresException ex) when (ex.SqlState == "42P04")
        {
            // Другой экземпляр уже успел создать базу.
        }
    }

    public static ServiceProvider Create(string connection, bool demo, IClock? clock = null)
    {
        PrepareDatabase(connection);
        var services = new ServiceCollection();
        services.AddDbContextFactory<ClubContext>(options => options.UseNpgsql(connection));
        services.AddSingleton<IUnitFactory, UnitFactory>();

        if (clock == null)
        {
            clock = new ClubClock();
        }

        services.AddSingleton<IClock>(clock);
        services.AddSingleton<IBookingService, BookingService>();
        services.AddSingleton<ICatalogService, CatalogService>();
        services.AddSingleton<IIncidentService, IncidentService>();
        services.AddSingleton<IQueryService, QueryService>();
        var provider = services.BuildServiceProvider();

        try
        {
            using var context = provider.GetRequiredService<IDbContextFactory<ClubContext>>().CreateDbContext();
            context.Database.EnsureCreated();
            SchemaUpgrade.Apply(context);

            if (demo)
            {
                DemoData.Seed(provider.GetRequiredService<IUnitFactory>(), provider.GetRequiredService<IClock>().Now);
            }

            return provider;
        }
        catch { provider.Dispose(); throw; }
    }

    public static string Error(Exception ex) => ex.GetBaseException() switch
    {
        PostgresException { SqlState: "23503" } => "Запись уже используется. Удаление невозможно. Тариф можно отключить.",
        PostgresException { SqlState: "23505" } => "Такая запись уже существует. Обновите список.",
        PostgresException { SqlState: "28P01" } => "PostgreSQL не принял логин или пароль.",
        PostgresException { SqlState: "42501" } => "Недостаточно прав PostgreSQL. Нужны права на создание базы и таблиц.",
        PostgresException { SqlState: "42P01" } => "В указанной базе другая структура таблиц. Укажите новую пустую БД.",
        PostgresException pg => pg.MessageText,
        System.Net.Sockets.SocketException socket => $"Сервер PostgreSQL недоступен ({socket.SocketErrorCode}). " +
            "Проверьте службу PostgreSQL в services.msc и порт сервера в pgAdmin.",
        TimeoutException => "Сервер PostgreSQL не ответил вовремя. Проверьте службу, адрес и порт.",
        System.IO.EndOfStreamException => "Сервер прервал подключение. Проверьте порт, имя пользователя и пароль в pgAdmin.",
        Exception e => e.Message
    };
}
