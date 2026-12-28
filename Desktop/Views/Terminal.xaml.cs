using Desktop.ViewModels;
using System.ComponentModel;
using System.Windows;

namespace Desktop.Views;

public partial class Terminal : Window
{
    public Terminal() => InitializeComponent();
    void CloseWindow(object sender, RoutedEventArgs e) => Close();
    void OnClosing(object? sender, CancelEventArgs e) =>
        e.Cancel = DataContext is TerminalViewModel { Busy: true };
}
