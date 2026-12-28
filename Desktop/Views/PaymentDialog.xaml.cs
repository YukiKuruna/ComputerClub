using System.Windows;

namespace Desktop.Views;

public partial class PaymentDialog : Window
{
    public PaymentDialog() => InitializeComponent();
    private void Accept(object sender, RoutedEventArgs e) => DialogResult = true;
}
