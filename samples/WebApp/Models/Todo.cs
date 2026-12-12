using System.Text;

namespace RazorSlices.Samples.WebApp.Models;

public class Todo
{
    public class Nested
    {
        public string? Extra { get; set; }
    }

    // Todos are immutable so instances can be safely shared between concurrent requests; updates replace them.
    public int Id { get; init; }

    private byte[] _titleUtf8 = [];
    public byte[] TitleUtf8
    {
        get => _titleUtf8;
        init
        {
            _titleUtf8 = value;
            _title = null!; // _title will be set in the getter of its property
        }
    }

    private string? _title;
    public string Title
    {
        get => _title ??= _titleUtf8 is not null ? Encoding.UTF8.GetString(_titleUtf8) : string.Empty;
        init
        {
            _titleUtf8 = value is not null ? Encoding.UTF8.GetBytes(value) : [];
            _title = value;
        }
    }

    public DateOnly? DueBy { get; init; }

    public bool IsComplete { get; init; }
}