using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Mvc;
using RazorSlices.Samples.WebApp.Models;
using RazorSlices.Samples.WebApp.Services;

namespace RazorSlices.Samples.WebApp;

/// <summary>
/// Server-rendered todos using regular form posts and the Post/Redirect/Get pattern: successful changes redirect,
/// while invalid submissions re-render the form in place with a 422 status.
/// </summary>
internal static class TodoRoutes
{
    private const string FlashTodoIdKey = "FlashTodoId";

    public static IEndpointRouteBuilder MapTodoRoutes(this IEndpointRouteBuilder endpoints)
    {
        var todos = endpoints.MapGroup("")
#if !NET11_0_OR_GREATER
            .WithAntiforgery()
#endif
            .WithTempData();

        todos.MapGet("/", GetAll);
        todos.MapPost("/", Create);
        todos.MapGet("/{id:int}", GetById);
        todos.MapPost("/{id:int}", Update);
        todos.MapPost("/{id:int}/complete", SetComplete);
        // Endpoints that don't bind form data must opt in to antiforgery protection.
        todos.MapPost("/{id:int}/delete", Delete)
            .RequireAntiforgery();
        todos.MapPost("/reset", Reset)
            .RequireAntiforgery();

        return endpoints;
    }

    private static RazorSlice<TodosPage> GetAll(TodosDb db, TempData tempData)
    {
        int? flashTodoId = tempData.TryGet<int>(FlashTodoIdKey, out var id) ? id : null;
        return TypedResults.RazorSlice<Slices.Todos, TodosPage>(new(db.GetAll(), TodoForm.Empty, flashTodoId));
    }

    private static Results<RedirectHttpResult, RazorSlice<TodosPage>> Create(
        [FromForm] string? title, [FromForm] string? dueBy, TodosDb db, TempData tempData)
    {
        var form = TodoForm.Parse(title, dueBy);
        if (!form.IsValid)
        {
            return TypedResults.RazorSlice<Slices.Todos, TodosPage>(new(db.GetAll(), form),
                StatusCodes.Status422UnprocessableEntity);
        }

        var todo = db.Add(form.Title, form.ParsedDueBy);
        tempData.Set(FlashTodoIdKey, todo.Id);
        return TypedResults.LocalRedirect("/");
    }

    private static Results<RazorSlice<TodoPage>, NotFound> GetById(int id, TodosDb db) =>
        db.Find(id) is { } todo
            ? TypedResults.RazorSlice<Slices.Todo, TodoPage>(new(todo, TodoForm.For(todo)))
            : TypedResults.NotFound();

    private static Results<RedirectHttpResult, RazorSlice<TodoPage>, NotFound> Update(int id,
        [FromForm] string? title, [FromForm] string? dueBy, TodosDb db, TempData tempData,
        // Unchecked checkboxes aren't submitted.
        [FromForm] bool isComplete = false)
    {
        if (db.Find(id) is not { } todo)
        {
            return TypedResults.NotFound();
        }

        var form = TodoForm.Parse(title, dueBy, isComplete);
        if (!form.IsValid)
        {
            return TypedResults.RazorSlice<Slices.Todo, TodoPage>(new(todo, form),
                StatusCodes.Status422UnprocessableEntity);
        }

        if (db.Update(id, form.Title, form.ParsedDueBy, form.IsComplete) is null)
        {
            return TypedResults.NotFound();
        }

        tempData.Set(FlashTodoIdKey, id);
        return TypedResults.LocalRedirect("/");
    }

    // The form posts the desired state rather than toggling, so resubmitting it doesn't flip the todo back.
    private static Results<RedirectHttpResult, NotFound> SetComplete(int id, TodosDb db, TempData tempData,
        [FromForm] bool isComplete = false)
    {
        if (db.SetComplete(id, isComplete) is null)
        {
            return TypedResults.NotFound();
        }

        tempData.Set(FlashTodoIdKey, id);
        return TypedResults.LocalRedirect("/");
    }

    private static Results<RedirectHttpResult, NotFound> Delete(int id, TodosDb db) =>
        db.Delete(id) ? TypedResults.LocalRedirect("/") : TypedResults.NotFound();

    private static RedirectHttpResult Reset(TodosDb db)
    {
        db.Reset();
        return TypedResults.LocalRedirect("/");
    }
}
