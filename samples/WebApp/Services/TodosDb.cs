using System.Collections.Concurrent;
using RazorSlices.Samples.WebApp.Models;

namespace RazorSlices.Samples.WebApp.Services;

/// <summary>
/// In-memory todos shared by all requests. Register as a singleton. Todos are immutable and replaced when updated.
/// </summary>
public sealed class TodosDb
{
    private readonly ConcurrentDictionary<int, Todo> _todos = new();
    private int _lastId;

    public TodosDb()
    {
        Reset();
        _lastId = _todos.Count;
    }

    public IReadOnlyList<Todo> GetAll() => [.. _todos.Values.OrderBy(todo => todo.Id)];

    public Todo? Find(int id) => _todos.GetValueOrDefault(id);

    public Todo Add(string title, DateOnly? dueBy)
    {
        var todo = new Todo { Id = Interlocked.Increment(ref _lastId), Title = title, DueBy = dueBy };
        _todos[todo.Id] = todo;
        return todo;
    }

    /// <returns>The updated todo, or <see langword="null"/> if it doesn't exist.</returns>
    public Todo? Update(int id, string title, DateOnly? dueBy, bool isComplete)
    {
        var updated = new Todo { Id = id, Title = title, DueBy = dueBy, IsComplete = isComplete };
        // Retry if another request replaced the todo concurrently; stop if it was deleted.
        while (_todos.TryGetValue(id, out var existing))
        {
            if (_todos.TryUpdate(id, updated, existing))
            {
                return updated;
            }
        }
        return null;
    }

    public bool Delete(int id) => _todos.TryRemove(id, out _);

    /// <returns>The updated todo, or <see langword="null"/> if it doesn't exist.</returns>
    public Todo? SetComplete(int id, bool isComplete)
    {
        while (_todos.TryGetValue(id, out var existing))
        {
            var updated = new Todo { Id = id, TitleUtf8 = existing.TitleUtf8, DueBy = existing.DueBy, IsComplete = isComplete };
            if (_todos.TryUpdate(id, updated, existing))
            {
                return updated;
            }
        }
        return null;
    }

    /// <summary>Restores the original todos. IDs of todos added since are not reused.</summary>
    public void Reset()
    {
        var today = DateOnly.FromDateTime(DateTime.Now);
        _todos.Clear();
        Todo[] seed =
        [
            new() { Id = 1, TitleUtf8 = "Wash the dishes."u8.ToArray(), IsComplete = true },
            new() { Id = 2, TitleUtf8 = "Dry the dishes."u8.ToArray(), IsComplete = true },
            new() { Id = 3, TitleUtf8 = "Turn the dishes over."u8.ToArray(), DueBy = today },
            new() { Id = 4, TitleUtf8 = "Walk the kangaroo."u8.ToArray(), DueBy = today.AddDays(1) },
            new() { Id = 5, TitleUtf8 = "Call Grandma."u8.ToArray(), DueBy = today.AddDays(1) },
        ];
        foreach (var todo in seed)
        {
            _todos[todo.Id] = todo;
        }
    }
}
