using System.Windows;
using System.Windows.Input;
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
        ContentRendered += (_, _) =>
        {
            Activate();
            TitleInput.Focus(); Keyboard.Focus(TitleInput);
            TitleInput.CaretIndex = TitleInput.Text.Length;
        };
    }
    private void OnEditorPreviewKeyDown(object sender, KeyEventArgs e) => e.Handled = HandleShortcut(e.Key, Keyboard.Modifiers);
    internal bool HandleShortcut(Key key, ModifierKeys modifiers)
    {
        if (key == Key.Escape && modifiers == ModifierKeys.None)
        {
            if (DeadlinePicker.IsDropDownOpen) DeadlinePicker.IsDropDownOpen = false;
            else DialogResult = false;
            return true;
        }
        if (key != Key.Enter || (modifiers != ModifierKeys.Control && !(modifiers == ModifierKeys.None && TitleInput.IsKeyboardFocusWithin))) return false;
        // Explicitly commit the focused field before validating and saving the draft.
        if (Keyboard.FocusedElement is System.Windows.Controls.TextBox input)
            input.GetBindingExpression(System.Windows.Controls.TextBox.TextProperty)?.UpdateSource();
        OnSave(this, new RoutedEventArgs());
        return true;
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
            if (model.Deadline?.Date != date.Date) model.Deadline = date.Date;
        }
        else model.Deadline = null;
        if (model.ShowPriority && !model.CanUseSelectedPriority)
        {
            ValidationText.Text = Services.AppLocalization.Text("Each matrix quadrant can contain up to 5 tasks.");
            return;
        }
        if (model.CanSave) DialogResult = true;
    }
}
