using Interfaces;

namespace Desktop.ViewModels;

public class MainViewModel : ViewModelBase
{
    public Workspace Ui { get; }
    public BookingViewModel Booking { get; }
    public HallViewModel Hall { get; }
    public FaultViewModel Faults { get; }
    public ReportsViewModel Reports { get; }
    public SessionViewModel Sessions { get; }
    public CatalogViewModel Catalog { get; }
    public RelayCommand Refresh { get; }
    int tab;

    public int Tab
    {
        get => tab;
        set
        {
            if (Set(ref tab, value) && tab == 5)
            {
                Reports.Calculate.Execute(null);
            }
        }
    }

    public MainViewModel(IBookingService booking, IQueryService query, IIncidentService failures,
        ICatalogService catalog, IDialogService dialogs, IReportExporter exporter, Func<Exception, string> error)
    {
        Ui = new Workspace(query, dialogs, error);
        Booking = new BookingViewModel(Ui, booking);
        Faults = new FaultViewModel(Ui, failures);
        Sessions = new SessionViewModel(Ui, booking);
        Booking.Paid += Sessions.FocusSession;
        Hall = new HallViewModel(Ui, Booking, Faults, Sessions);
        Reports = new ReportsViewModel(Ui, query, exporter);
        Catalog = new CatalogViewModel(Ui, catalog);
        Ui.Navigate += number => Tab = number;
        Refresh = new RelayCommand(parameter =>
        {
            if (Tab == 5)
            {
                Reports.Calculate.Execute(null);
            }
            else
            {
                _ = Ui.Execute(() => Ui.Reload());
            }
        });
    }
}
