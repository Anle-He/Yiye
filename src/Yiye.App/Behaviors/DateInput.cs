using System.Windows.Controls;

namespace Yiye.Behaviors;

internal sealed class DateInput
{
    public bool IsInvalid { get; private set; }

    public DateInput(DatePicker picker, Action invalid, Action<DateTime> valid)
    {
        picker.DateValidationError += (_, e) =>
        {
            e.ThrowException = false;
            IsInvalid = true;
            invalid();
            // WPF restores the last valid text after this event. Don't let it be saved silently.
            picker.Dispatcher.BeginInvoke(() =>
            {
                if (IsInvalid) picker.SelectedDate = null;
            });
        };
        picker.SelectedDateChanged += (_, _) =>
        {
            if (picker.SelectedDate is not { } date) return;
            IsInvalid = false;
            valid(date);
        };
    }
}
