using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Input;
using Interfaces;

namespace Desktop.ViewModels;

public abstract class ViewModelBase : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    protected void Notify([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
    protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
    {
        if (EqualityComparer<T>.Default.Equals(field, value))
        {
            return false;
        }

        field = value;
        Notify(name);

        return true;
    }
}

public sealed class RelayCommand(Action<object?> action) : ICommand
{
    public bool CanExecute(object? parameter) => true;
    public void Execute(object? parameter) => action(parameter);
    public event EventHandler? CanExecuteChanged { add { } remove { } }
}

public interface IDialogService
{
    bool Confirm(string message, string title = "Подтверждение");
    void ShowTerminal(TerminalViewModel model);
    void Alert(string message);
    string? ExportPath();
}

public class Workspace(IQueryService query, IDialogService dialogs, Func<Exception, string> error) : ViewModelBase
{
    public IDialogService Dialogs { get; } = dialogs;
    public Board Board { get; private set; } = new Board([], [], [], [], []);
    public event Action? Changed;
    public event Action<int>? Navigate;
    public void Go(int tab) => Navigate?.Invoke(tab);
    public bool Busy { get; private set; }
    public string Message { get; private set; } = "Подключение…";
    public RelayCommand Command(Func<Task> action) => new RelayCommand(async _ => await Execute(action));

    // Перехватываем ожидаемую ошибку там, где запускается синхронный сервис.
    // Команда обработает результат после await, уже в потоке интерфейса.
    public static Task<T> Work<T>(Func<T> operation) => Task.Run(() =>
    {
        try
        {
            return Task.FromResult(operation());
        }
        catch (DomainModel.ClubException ex) { return Task.FromException<T>(ex); }
    });

    public static Task Work(Action operation)
    {
        return Work(() =>
        {
            operation();
            return true;
        });
    }

    public async Task<bool> TakePayment(DomainModel.PaymentMethod method, decimal amount,
        string summary, string title, Func<Task> save)
    {
        if (method == DomainModel.PaymentMethod.Card && amount > 0)
        {
            var terminal = new TerminalViewModel(amount, save);
            Dialogs.ShowTerminal(terminal);

            if (terminal.Error != null)
            {
                throw terminal.Error;
            }

            return terminal.Success;
        }

        var prompt = summary;

        if (amount != 0)
        {
            prompt = $"{summary}\nК оплате: {amount:N2} ₽\nПодтвердить получение наличных?";
        }

        if (!Dialogs.Confirm(prompt, title))
        {
            return false;
        }

        await save();

        return true;
    }

    public async Task Execute(Func<Task> action, bool silent = false)
    {
        if (Busy)
        {
            return;
        }

        Busy = true;
        Notify(nameof(Busy));

        try
        {
            await action();
        }
        catch (Exception ex)
        {
            Message = error(ex);
            Notify(nameof(Message));

            if (!silent)
            {
                Dialogs.Alert(Message);
            }
        }
        finally { Busy = false; Notify(nameof(Busy)); }
    }

    public async Task Reload(string? message = null)
    {
        Board = await Workspace.Work(query.Dashboard);
        Notify(nameof(Board));
        Changed?.Invoke();

        if (message == null)
        {
            message = $"Зал обновлён в {DateTime.Now:HH:mm:ss}";
        }

        Message = message;
        Notify(nameof(Message));
    }
}
