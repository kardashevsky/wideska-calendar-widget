using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Wideska.Models;
using Wideska.Services;
using Wideska.ViewModels;

internal static partial class Program
{
    private static async Task TestViewSelectorStartupAsync(Application app, string directory)
    {
        string originalLanguage = AppLocalization.Culture.TwoLetterISOLanguageName;
        try
        {
            foreach (string language in new[] { "ru", "en" })
            foreach (var view in Enum.GetValues<CalendarView>())
            {
                AppLocalization.Apply(language == "ru" ? "en" : "ru");
                var store = new LocalStore(Path.Combine(directory, "selector-" + language + "-" + view));
                await store.WriteAsync("settings.bin", new WidgetSettings { View = view, Language = language }, true);
                using var model = new MainViewModel(store, new FakeProvider());
                var window = new Wideska.MainWindow(model, false, enableIdleReturn: false);
                window.Show();
                try
                {
                    // The real window binds before asynchronous saved settings have been loaded.
                    await model.InitializeAsync();
                    await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    var selector = (ComboBox)window.FindName("CalendarViewSelector");
                    Check(model.View == view && selector.SelectedValue is CalendarView selected && selected == view
                        && !Validation.GetHasError(selector), "Saved calendar views must remain selected after startup: " + language + " " + view);
                    string expected = model.Views.Single(v => v.Value == view).Title;
                    Check(Descendants(selector).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == expected),
                        "The closed format selector must visibly render its saved localized title: " + language + " " + view);
                    model.Language = language == "ru" ? "en" : "ru";
                    await app.Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                    expected = model.Views.Single(v => v.Value == view).Title;
                    Check(selector.SelectedValue is CalendarView localized && localized == view
                        && Descendants(selector).OfType<TextBlock>().Any(t => t.IsVisible && t.Text == expected),
                        "Changing language must update the visible title without clearing the selected view");
                }
                finally { window.Close(); await model.ShutdownAsync(); }
            }
        }
        finally { AppLocalization.Apply(originalLanguage); }
    }
}
