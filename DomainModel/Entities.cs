namespace DomainModel;

public abstract class Entity
{
    public int Id { get; set; }
}

public enum ZoneKind
{
    Standard, Vip, Bootcamp, Console
}

public enum GameStatus
{
    Booked, Active, Finished, Interrupted
}

public enum PaymentMethod
{
    Cash, Card
}

public class Zone : Entity
{
    public string Name { get; set; } = "";
    public ZoneKind Kind { get; set; }
}

public class GamingPlace : Entity
{
    public int ZoneId { get; set; }
    public string Code { get; set; } = "";
    public int RowNumber { get; set; }
    public int PositionNumber { get; set; }
    public bool IsOperational { get; set; } = true;
}

public class Tariff : Entity
{
    public int ZoneId { get; set; }
    public string Name { get; set; } = "";
    public int DurationMinutes { get; set; }
    public decimal Price { get; set; }
    public bool NightOnly { get; set; }
    public bool IsActive { get; set; } = true;
}

public class Payment : Entity
{
    // У первичного платежа связь идёт от сеансов (один чек на группу).
    public int? ForSessionId { get; set; }
    public int ExtraMinutes { get; set; }
    public bool Metered { get; set; }
    public string Breakdown { get; set; } = "";
    public DateTime PaidAt { get; set; }
    public decimal Amount { get; set; }
    public PaymentMethod Method { get; set; }
}

public class ClientGroup : Entity
{
    public int MemberCount { get; set; }
    public DateTime RegisteredAt { get; set; }
}

public class GameSession : Entity
{
    public string? ClientName { get; set; }
    public string? ClientPhone { get; set; }
    public int PaymentId { get; set; }
    public int? GroupId { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime PlannedEndTime { get; set; }
    public DateTime? ActualStartTime { get; set; }
    public DateTime? ActualEndTime { get; set; }
    public GameStatus Status { get; set; }
    public decimal TotalCost { get; set; }

    public void Start(DateTime now)
    {
        if (Status != GameStatus.Booked || now < StartTime || now >= PlannedEndTime)
        {
            throw new ClubException("Начать можно только оформленный сеанс в оплаченном интервале.");
        }

        ActualStartTime = now;
        Status = GameStatus.Active;
    }

    public void UpdateStatus(DateTime now)
    {
        if (Status == GameStatus.Booked && StartTime <= now)
        {
            // Оплаченное время начинается по расписанию, даже если приложение было закрыто.
            Start(StartTime);
        }

        if (Status == GameStatus.Active && PlannedEndTime <= now)
        {
            Finish(now);
        }
    }

    public void Finish(DateTime now, bool interrupted = false)
    {
        if (Status != GameStatus.Active && !(Status == GameStatus.Booked && now >= PlannedEndTime))
        {
            throw new ClubException("Сеанс не активен.");
        }

        if (now < PlannedEndTime)
        {
            ActualEndTime = now;
        }
        else
        {
            ActualEndTime = PlannedEndTime;
        }

        if (interrupted)
        {
            Status = GameStatus.Interrupted;
        }
        else
        {
            Status = GameStatus.Finished;
        }
    }
}

public class SessionPlacement : Entity
{
    public int SessionId { get; set; }
    public int GamingPlaceId { get; set; }
    public DateTime StartTime { get; set; }
    public DateTime EndTime { get; set; }
}

public class SessionTariff : Entity
{
    public int SessionId { get; set; }
    public int TariffId { get; set; }
    public int Quantity { get; set; }
    public decimal UnitPriceAtBooking { get; set; }
    public int DurationMinutesAtBooking { get; set; }
}

public class Incident : Entity
{
    public int GamingPlaceId { get; set; }
    public int? SessionId { get; set; }
    public DateTime OccurredAt { get; set; }
    public string Description { get; set; } = "";
    public DateTime? ResolvedAt { get; set; }
}

public class Refund : Entity
{
    public int SessionId { get; set; }
    public decimal Amount { get; set; }
    public DateTime RefundedAt { get; set; }
    public string Reason { get; set; } = "";
}

public class ClubException(string message) : Exception(message);
