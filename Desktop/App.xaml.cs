using Bootstrapper;
using Desktop.Services;
using Desktop.ViewModels;
using Interfaces;
using Microsoft.Extensions.DependencyInjection;
using System.Configuration;
using System.Windows;
using System.Windows.Threading;
using System.Globalization;
using System.Windows.Markup;

namespace Desktop;

public partial class App : Application
{
    ServiceProvider? provider;

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("ru-RU");
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage("ru-RU")));

        try
        {
            var connection = ConfigurationManager.ConnectionStrings["ComputerClub"]?.ConnectionString;

            if (connection == null)
            {
                throw new ConfigurationErrorsException("Не найдена строка ComputerClub в Desktop/App.config.");
            }

            bool demo = bool.TryParse(ConfigurationManager.AppSettings["DemoData"], out var enabled) && enabled;
            provider = Composition.Create(connection, demo);
        }
        catch (Exception ex)
        {
            MessageBox.Show(Composition.Error(ex) + "\n\nНастройки подключения: Desktop/App.config.",
                "Не удалось открыть клуб", MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
            return;
        }

        var query = provider.GetRequiredService<IQueryService>();
        var model = new MainViewModel(provider.GetRequiredService<IBookingService>(),
            query, provider.GetRequiredService<IIncidentService>(),
            provider.GetRequiredService<ICatalogService>(), new Dialogs(), new ExcelExporter(), Composition.Error);
        MainWindow = new Views.MainWindow { DataContext = model };
        ShutdownMode = ShutdownMode.OnMainWindowClose;
        MainWindow.Show();
        await model.Ui.Execute(() => model.Ui.Reload());
        var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        var lastCheck = DateTime.Now;
        timer.Tick += async (_, _) =>
        {
            if (model.Ui.Busy)
            {
                return;
            }

            var now = DateTime.Now;
            bool periodic = now >= lastCheck.AddSeconds(20);

            if (model.Tab is 3 or 4 or 5)
            {
                // Не сбрасываем ввод в справочниках и форму неисправности.
                if (periodic)
                {
                    lastCheck = now;
                    await model.Ui.Execute(() => Workspace.Work(query.SynchronizeSessions), true);
                }

                return;
            }

            bool due = model.Ui.Board.Sessions.Any(session =>
                (session.State == DomainModel.GameStatus.Booked && session.Start <= now) ||
                (session.State == DomainModel.GameStatus.Active && session.End <= now))
                || model.Ui.Board.Places.Any(placeRow => placeRow.Until <= now || placeRow.Next <= now);

            if (!periodic && !due)
            {
                return;
            }

            lastCheck = now;

            if (model.Tab == 1)
            {
                model.Booking.RefreshTime();

                if (!due)
                {
                    return;
                }
            }

            await model.Ui.Execute(() => model.Ui.Reload(), true);
        };
        timer.Start();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        provider?.Dispose();
        base.OnExit(e);
    }
}
