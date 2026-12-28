using Interfaces;

namespace Desktop.ViewModels;

public record Bar(string Name, decimal? Amount, double Size)
{
    public bool Negative => Amount < 0;

    public string Label
    {
        get
        {
            if (Amount.HasValue)
            {
                return $"{Amount:N2} ₽";
            }

            return "—";
        }
    }
}

public class ReportsViewModel : ViewModelBase
{
    DateTime? from = DateTime.Today.AddDays(-6), to = DateTime.Today;

    public DateTime? From
    {
        get => from;
        set
        {
            if (Set(ref from, value))
            {
                Clear();
            }
        }
    }

    public DateTime? To
    {
        get => to;
        set
        {
            if (Set(ref to, value))
            {
                Clear();
            }
        }
    }

    public Report? Result { get; private set; }
    public bool HasReport => Result != null;
    public List<Bar> ZoneBars { get; private set; } = [];
    public List<Bar> WeekBars { get; private set; } = [];
    public RelayCommand Calculate { get; }
    public RelayCommand Export { get; }
    public RelayCommand Period { get; }

    void Clear()
    {
        Result = null;
        Notify(nameof(Result));
        Notify(nameof(HasReport));
    }

    static List<Bar> Bars(List<(string Name, decimal? Value)> rows)
    {
        var max = rows.Select(row => Math.Abs(row.Value.GetValueOrDefault())).DefaultIfEmpty().Max();
        var bars = new List<Bar>();

        foreach (var row in rows)
        {
            double width = 0;

            if (max != 0)
            {
                width = (double)(100 * Math.Abs(row.Value.GetValueOrDefault()) / max);
            }

            bars.Add(new Bar(row.Name, row.Value, width));
        }

        return bars;
    }

    public ReportsViewModel(Workspace ui, IQueryService query, IReportExporter exporter)
    {
        Calculate = ui.Command(async () =>
        {
            if (From == null || To == null || From > To || To.Value.Date >= DateTime.MaxValue.Date)
            {
                ui.Dialogs.Alert("Укажите обе даты. Конец периода не может быть раньше начала.");
                return;
            }

            var first = From.Value.Date;
            var until = To.Value.Date.AddDays(1);
            var report = await Workspace.Work(() => query.BuildReport(first, until));
            ZoneBars = Bars(report.Load.Select(zoneLoad => (zoneLoad.Zone, (decimal?)zoneLoad.Net)).ToList());
            WeekBars = Bars(report.Week.Select(weekRow => (weekRow.Name, weekRow.Average)).ToList());
            Result = report;
            Notify(nameof(ZoneBars));
            Notify(nameof(WeekBars));
            Notify(nameof(Result));
            Notify(nameof(HasReport));
        });

        Period = new RelayCommand(parameter =>
        {
            To = DateTime.Today;
            From = To.Value.AddDays(1 - int.Parse((string)parameter!));
            Calculate.Execute(null);
        });

        Export = ui.Command(async () =>
        {
            var report = Result;

            if (report == null)
            {
                return;
            }

            var path = ui.Dialogs.ExportPath();

            if (path == null)
            {
                return;
            }

            await Workspace.Work(() => exporter.Export(report, path));
            ui.Dialogs.Alert($"Отчёт сохранён:\n{path}");
        });
    }
}
