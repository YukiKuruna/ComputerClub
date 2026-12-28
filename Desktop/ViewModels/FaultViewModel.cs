using Interfaces;
using DomainModel;

namespace Desktop.ViewModels;

public sealed class FaultViewModel : ViewModelBase
{
    readonly Workspace ui;
    PlaceRow? place;
    FailurePlan? plan;

    public PlaceRow? Place
    {
        get => place;
        set
        {
            if (Set(ref place, value))
            {
                Reset();
            }
        }
    }

    public List<PlaceRow> Places => ui.Board.Places;
    public List<IncidentRow> Incidents => ui.Board.Incidents;
    public string Reason { get; set; } = "";
    public string Preview { get; private set; } = "";

    public List<GamingPlace> Targets
    {
        get
        {
            if (plan == null)
            {
                return new List<GamingPlace>();
            }

            return plan.Alternatives;
        }
    }

    public GamingPlace? Selected { get; set; }
    public bool Ready => plan != null;
    public RelayCommand Check { get; }
    public RelayCommand Apply { get; }
    public RelayCommand Repair { get; }

    void Reset(FailurePlan? value = null)
    {
        plan = value;

        if (plan == null)
        {
            Preview = "";
        }
        else if (plan.SessionId == null)
        {
            Preview = "Открытых сеансов нет. Место будет исключено из подбора.";
        }
        else if (Targets.Count == 0)
        {
            Preview = $"Сеанс №{plan.SessionId}. Замены нет. Возврат на момент расчёта: {plan.Refund:N2} ₽.";
        }
        else
        {
            Preview = $"Сеанс №{plan.SessionId}. Выберите замену до конца сеанса. Доплата не требуется.";
        }

        Notify(nameof(Preview));
        Notify(nameof(Targets));
        Notify(nameof(Ready));
        Selected = Targets.FirstOrDefault();
        Notify(nameof(Selected));
    }

    public FaultViewModel(Workspace ui, IIncidentService service)
    {
        this.ui = ui;
        Check = ui.Command(async () =>
        {
            if (Place == null)
            {
                ui.Dialogs.Alert("Выберите место.");
                return;
            }

            int id = Place.Id;
            Reset();
            Reset(await Workspace.Work(() => service.Check(id)));
        });

        Apply = ui.Command(async () =>
        {
            if (plan == null)
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(Reason))
            {
                ui.Dialogs.Alert("Укажите причину неисправности.");
                return;
            }

            var target = Selected?.Id;
            string question = "Подтвердить?";

            if (Selected != null)
            {
                question = $"Пересадить на {Selected.Code}?";
            }

            if (!ui.Dialogs.Confirm(Preview + "\n" + question))
            {
                return;
            }

            decimal returned = await Workspace.Work(() => service.Register(plan, target, Reason));
            Reset();
            Reason = "";
            Notify(nameof(Reason));
            string message = "Неисправность зарегистрирована.";

            if (returned > 0)
            {
                message = $"Возвращено {returned:N2} ₽";
            }

            await ui.Reload(message);
        });

        Repair = ui.Command(async () =>
        {
            if (Place == null)
            {
                ui.Dialogs.Alert("Выберите место.");
                return;
            }

            if (Place.Place.IsOperational)
            {
                ui.Dialogs.Alert("Место уже исправно.");
                return;
            }

            int id = Place.Id;
            await Workspace.Work(() => service.Repair(id));
            Reset();
            await ui.Reload("Оборудование исправно.");
        });

        ui.Changed += () =>
        {
            int? id = Place?.Id;
            Notify(nameof(Places));
            Notify(nameof(Incidents));
            var previousSelection = Places.FirstOrDefault(item => item.Id == id);

            if (previousSelection == null)
            {
                previousSelection = Places.FirstOrDefault();
            }

            Place = previousSelection;
        };
    }
}
