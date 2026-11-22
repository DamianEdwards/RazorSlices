using System.Globalization;

namespace RazorSlices.Samples.WebApp.Models;

/// <summary>
/// Submitted todo form values and their validation errors. Values are kept as entered so an invalid form can be
/// re-rendered without losing the user's input. The rules mirror the browser-native constraints on the form fields,
/// which can be bypassed and so must be enforced on the server too.
/// </summary>
public sealed class TodoForm
{
    public const int TitleMaxLength = 100;

    // The format used by <input type="date"> regardless of the user's locale.
    public const string DateFormat = "yyyy-MM-dd";

    public static TodoForm Empty { get; } = new();

    public string Title { get; private init; } = "";

    public string DueBy { get; private init; } = "";

    public bool IsComplete { get; private init; }

    public DateOnly? ParsedDueBy { get; private init; }

    public string? TitleError { get; private init; }

    public string? DueByError { get; private init; }

    public bool IsValid => TitleError is null && DueByError is null;

    public static TodoForm For(Todo todo) => new()
    {
        Title = todo.Title,
        DueBy = todo.DueBy?.ToString(DateFormat, CultureInfo.InvariantCulture) ?? "",
        IsComplete = todo.IsComplete,
        ParsedDueBy = todo.DueBy
    };

    public static TodoForm Parse(string? title, string? dueBy, bool isComplete = false)
    {
        title = title?.Trim() ?? "";
        dueBy = dueBy?.Trim() ?? "";

        DateOnly? parsedDueBy = null;
        string? dueByError = null;
        if (dueBy.Length > 0)
        {
            if (DateOnly.TryParseExact(dueBy, DateFormat, CultureInfo.InvariantCulture, DateTimeStyles.None, out var date))
            {
                parsedDueBy = date;
            }
            else
            {
                dueByError = "Enter a valid date.";
            }
        }

        return new()
        {
            Title = title,
            DueBy = dueBy,
            IsComplete = isComplete,
            ParsedDueBy = parsedDueBy,
            TitleError = title.Length switch
            {
                0 => "Enter a title.",
                > TitleMaxLength => $"Enter a title of {TitleMaxLength} characters or fewer.",
                _ => null
            },
            DueByError = dueByError
        };
    }
}
