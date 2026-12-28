using DomainModel;

namespace Interfaces;

public interface IRepository<T> where T : Entity
{
    IQueryable<T> All { get; }
    T Get(int id);
    void Add(T entity);
    void Remove(T entity);
}

public interface IUnitOfWork : IDisposable
{
    IRepository<T> Repo<T>() where T : Entity;
    void BeginRead();
    void BeginWrite();
    void Save();
    void Commit();
}

public interface IClock
{
    DateTime Now { get; }
}

public interface IUnitFactory
{
    IUnitOfWork Open();
}

public record Request(int ZoneId, DateTime Start, int Minutes, int Count, int? AfterSessionId = null, int? PackageId = null, BookingContact? Contact = null);
public record PriceLine(int Id, string Name, int Minutes, decimal Price, int Quantity);
public record Offer(Request Request, List<GamingPlace> Available, List<int> Suggested, List<PriceLine> Lines)
{
    public decimal PerPerson => Lines.Sum(priceLine => priceLine.Price * priceLine.Quantity);
    public decimal Total => PerPerson * Request.Count;
}

public record Preview(Offer? Offer, Dictionary<int, SessionRow> Conflicts, string Error);
public record Receipt(int PaymentId, List<int> Sessions, decimal Total);
public record FailurePlan(int PlaceId, int? SessionId, List<GamingPlace> Alternatives, decimal Refund);
public record SessionRow(int Id, int? Group, int Payment, string Code, string Zone, DateTime Start,
    DateTime End, DateTime? ActualStart, DateTime? ActualEnd, string Status, decimal Cost, string Method,
    string History, string Tariffs, decimal Returned, int PlaceId, GameStatus State,
    string? ClientName = null, string? ClientPhone = null)
{
    // После пересадки один сеанс относится к нескольким местам.
    public int[] PlaceHistoryIds { get; init; } = [];

    public DateTime? NextStart { get; init; }

    public SessionTiming Timing
    {
        get
        {
            var timing = SessionTiming.For(Start, End);

            if (ActualEnd is DateTime left)
            {
                if (ActualStart == null)
                {
                    return new SessionTiming(End, End, End);
                }

                if (left != End || State == GameStatus.Interrupted)
                {
                    timing = new SessionTiming(left, left, left.AddMinutes(SessionTiming.Preparation));
                }
            }

            if (NextStart is DateTime next)
            {
                return timing.Before(next);
            }

            return timing;
        }
    }
}

public record PlaceRow(GamingPlace Place, string Zone, string State, DateTime? Until, DateTime? Next,
    int? SessionId, string Tone)
{
    public int Id => Place.Id;
    public string Code => Place.Code;
}

public record IncidentRow(int PlaceId, string Code, int? Session, DateTime Time, string Reason,
    DateTime? Repaired, string Outcome);
public record Board(List<Zone> Zones, List<PlaceRow> Places, List<Tariff> Tariffs,
    List<SessionRow> Sessions, List<IncidentRow> Incidents);
public interface IBookingService
{
    Preview Preview(Board board, Request request);
    Offer Calculate(Request request);
    Receipt Book(Offer quote, int[] selected, PaymentMethod method, bool confirmed);
    void Finish(int id);
}

public interface IIncidentService
{
    FailurePlan Check(int placeId);
    decimal Register(FailurePlan plan, int? targetId, string reason);
    void Repair(int placeId);
}

public interface ICatalogService
{
    void SaveZone(Zone zone);
    void SavePlace(GamingPlace place);
    void SaveTariff(Tariff tariff);
    void DeleteZone(int id);
    void DeletePlace(int id);
    void DeleteTariff(int id);
}

public interface IQueryService
{
    void SynchronizeSessions();
    Board Dashboard();
    Report BuildReport(DateTime from, DateTime until);
}

public interface IReportExporter
{
    void Export(Report report, string path);
}
