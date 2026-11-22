namespace RazorSlices.Samples.WebApp.Models;

/// <summary>The todos list page, including the state of the inline form used to add a todo.</summary>
/// <param name="FlashTodoId">The ID of a todo just added or updated, which is highlighted once.</param>
public sealed record TodosPage(IReadOnlyList<Todo> Todos, TodoForm NewTodo, int? FlashTodoId = null);

/// <summary>A single todo page, including the state of the form used to edit it.</summary>
public sealed record TodoPage(Todo Todo, TodoForm Form);

public sealed record TodoRow(Todo Todo, bool Flash);
