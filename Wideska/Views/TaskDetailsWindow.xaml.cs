using System.Windows;
using Wideska.ViewModels;

namespace Wideska.Views;

public partial class TaskDetailsWindow : Window
{
    private readonly TaskDetailsViewModel model;
    private bool invalidDeadline;
    public TaskDetailsWindow(TaskDetailsViewModel model)
    {
        Language = System.Windows.Markup.XmlLanguage.GetLanguage(Services.AppLocalization.Culture.IetfLanguageTag);
        InitializeComponent();
        this.model = model;
        DataContext = model;
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height - 40);
        Height = Math.Min(Height, MaxHeight);
        Loaded += (_, _) => { TitleInput.Focus(); TitleInput.CaretIndex = TitleInput.Text.Length; };
    }
    private void OnClearDeadline(object sender, RoutedEventArgs e)
    {
        invalidDeadline = false;
        ValidationText.Text = "";
        DeadlinePicker.Text = "";
        model.Deadline = null;
    }
    private void OnDeadlineChanged(object? sender, System.Windows.Controls.SelectionChangedEventArgs e)
    {
        invalidDeadline = false;
        if (ValidationText is not null) ValidationText.Text = "";
    }
    private void OnDeadlineInput(object sender, System.Windows.Input.KeyEventArgs e) => invalidDeadline = false;
    private void OnDateValidationError(object? sender, System.Windows.Controls.DatePickerDateValidationErrorEventArgs e)
    {
        e.ThrowException = false;
        invalidDeadline = true;
        ValidationText.Text = Services.AppLocalization.Text("Enter a valid date.");
    }
    private void OnSave(object sender, RoutedEventArgs e)
    {
        if (invalidDeadline) return;
        if (!string.IsNullOrWhiteSpace(DeadlinePicker.Text))
        {
            if (!DateTime.TryParse(DeadlinePicker.Text, Services.AppLocalization.Culture, System.Globalization.DateTimeStyles.AllowWhiteSpaces, out var date))
            {
                ValidationText.Text = Services.AppLocalization.Text("Enter a valid date.");
                return;
            }
            model.Deadline = date.Date;
        }
        else model.Deadline = null;
        if (model.CanSave) DialogResult = true;
    }
}
