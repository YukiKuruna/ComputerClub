namespace Interfaces;

public record MoneyRow(DateTime Time, string Operation, string Method, int Payment,
    decimal Amount, string Zone, string Sessions, string Places);

public record LoadRow(string Zone, int Places, decimal Hours, decimal Percent,
    int Sessions, int Checks, decimal Paid, decimal Returned)
{
    public decimal Net => Paid - Returned;

    public decimal? PerSeat
    {
        get
        {
            if (Places > 0)
            {
                return Math.Round(Net / Places, 2);
            }

            return null;
        }
    }
}

public record DayRow(DateTime Date, string Weekday, int Sessions, decimal Hours,
    int Checks, decimal Paid, decimal Returned)
{
    public decimal Net => Paid - Returned;
}

public record WeekRow(string Name, int Days, int Sessions, decimal Hours,
    int Checks, decimal Paid, decimal Returned)
{
    public decimal Net => Paid - Returned;

    public decimal? Average
    {
        get
        {
            if (Days == 0)
            {
                return null;
            }

            return Math.Round(Net / Days, 2);
        }
    }
}

public record Report(DateTime From, DateTime Until, DateTime Created, int Sessions,
    List<LoadRow> Load, List<MoneyRow> Money, List<DayRow> Days, List<WeekRow> Week)
{
    public decimal Paid => Money.Where(operation => operation.Amount > 0).Sum(operation => operation.Amount);
    public decimal Returned => -Money.Where(operation => operation.Amount < 0).Sum(operation => operation.Amount);
    public decimal Net => Paid - Returned;
    public int Checks => Money.Count(operation => operation.Amount > 0);

    public decimal? AverageCheck
    {
        get
        {
            if (Checks == 0)
            {
                return null;
            }

            return Math.Round(Paid / Checks, 2);
        }
    }

    public string Leader
    {
        get
        {
            if (Load.Count == 0 || Load.Max(zoneLoad => zoneLoad.Net) <= 0)
            {
                return "—";
            }

            return string.Join(", ", Load.Where(zoneLoad => zoneLoad.Net == Load.Max(zoneLoad => zoneLoad.Net)).Select(zoneLoad => zoneLoad.Zone));
        }
    }
}
