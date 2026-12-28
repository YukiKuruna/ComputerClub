namespace Desktop.ViewModels;

public sealed class TerminalViewModel : ViewModelBase
{
    readonly Func<Task> save;
    public string Amount { get; }
    public bool Decline { get; set; }
    public bool Waiting { get; private set; } = true;
    public bool Busy { get; private set; }
    public bool Success { get; private set; }
    public bool Failed => !Waiting && !Busy && !Success;
    public bool CanClose => !Busy;

    public string CloseText
    {
        get
        {
            if (Waiting)
            {
                return "Отмена";
            }

            return "Закрыть";
        }
    }

    public Exception? Error { get; private set; }
    public RelayCommand Tap { get; }

    public TerminalViewModel(decimal amount, Func<Task> save)
    {
        Amount = $"{amount:N2} ₽";
        this.save = save;
        Tap = new RelayCommand(async _ => await Process());
    }

    public async Task Process()
    {
        if (!Waiting)
        {
            return;
        }

        Waiting = false;
        Busy = true;
        bool decline = Decline;
        Notify("");

        try
        {
            await Task.Delay(2000);

            if (decline)
            {
                return;
            }

            // Не показываем успешную оплату, пока не закончилась транзакция.
            await save();
            Success = true;
        }
        catch (Exception ex) { Error = ex; }
        finally
        {
            Busy = false;
            Notify("");
        }
    }
}
