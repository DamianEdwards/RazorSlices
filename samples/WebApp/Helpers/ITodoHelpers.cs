using RazorSlices.Samples.WebApp.Models;

namespace RazorSlices.Samples.WebApp.Helpers;

public interface ITodoHelpers
{
    void ActionButton(string operation, int id, string text, bool disabled = false);
    void Statistic<T>(string label, T value) where T : ISpanFormattable;
    void TaskStatus(bool isComplete);
    ValueTask TaskSummaryAsync(Func<CancellationToken, ValueTask<string>> loadSummary);
    void Icon(TodoIcon icon);
    void FormToken(HttpContext? httpContext);
    void CompleteToggle(Todo todo, HttpContext? httpContext);
    void DeleteButton(Todo todo, HttpContext? httpContext, bool showLabel = false);
}

public enum TodoIcon
{
    Edit,
    Delete,
    Cancel
}
