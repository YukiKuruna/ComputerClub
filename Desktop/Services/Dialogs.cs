using Desktop.ViewModels;
using Microsoft.Win32;
using System.Windows;

namespace Desktop.Services;

public class Dialogs : IDialogService
{
    public bool Confirm(string message, string title)
    {
        var owner = Application.Current.MainWindow;

        if (title is "Оплата" or "Дополнительное время")
        {
            return new Views.PaymentDialog { Owner = owner, Title = title, DataContext = message }.ShowDialog() == true;
        }

        return MessageBox.Show(owner, message, title, MessageBoxButton.YesNo, MessageBoxImage.Question)
                    == MessageBoxResult.Yes;
    }

    public void ShowTerminal(TerminalViewModel model) =>
        new Views.Terminal { Owner = Application.Current.MainWindow, DataContext = model }.ShowDialog();

    public void Alert(string message) => MessageBox.Show(Application.Current.MainWindow, message, "Клуб");

    public string? ExportPath()
    {
        var dialog = new SaveFileDialog { Filter = "Excel (*.xlsx)|*.xlsx", FileName = $"Клуб_{DateTime.Today:yyyy-MM-dd}.xlsx" };

        if (dialog.ShowDialog() == true)
        {
            return dialog.FileName;
        }

        return null;
    }
}
