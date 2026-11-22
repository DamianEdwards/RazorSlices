using System.Globalization;
using System.Net;
using System.Net.Mime;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Mvc.Testing;
using RazorSlices.Samples.WebApp.Models;

namespace RazorSlices.Samples.WebApp.Tests;

public class TodoTests
{
    private const string TokenField = "__RequestVerificationToken";

    [Fact]
    public async Task Create_RedirectsAndFlashesTheNewRowOnlyOnce()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var response = await PostAsync(client, "/", ("title", "  Feed the <cat>  "), ("dueBy", "2030-01-31"));

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        var page = await client.GetStringAsync("/");
        var row = FindRow(page, 6);
        Assert.Contains("class=\"todo-flash\"", row);
        Assert.Contains(">Feed the &lt;cat&gt;</a>", row);
        Assert.Contains(new DateOnly(2030, 1, 31).ToString(CultureInfo.CurrentCulture), row);
        Assert.DoesNotContain("todo-flash", await client.GetStringAsync("/"));
    }

    [Theory]
    [InlineData(null, null, "Enter a title.")]
    [InlineData(" \t ", null, "Enter a title.")]
    [InlineData("Valid title", "31/01/2030", "Enter a valid date.")]
    [InlineData("Valid title", "2030-02-30", "Enter a valid date.")]
    public async Task Create_RerendersInvalidSubmissionsInPlaceWithoutSaving(string? title, string? dueBy, string error)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var rows = Rows(await client.GetStringAsync("/"));
        var fields = new List<(string, string)>();
        if (title is not null) { fields.Add(("title", title)); }
        if (dueBy is not null) { fields.Add(("dueBy", dueBy)); }

        using var response = await PostAsync(client, "/", [.. fields]);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        Assert.Equal(MediaTypeNames.Text.Html, response.Content.Headers.ContentType?.MediaType);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains($">{error}</div>", html);
        Assert.Contains("""<form id="todo-create" method="post" action="/" data-todo-create class="has-errors">""", html);
        if (dueBy is not null) { Assert.Contains($"value=\"{dueBy}\"", html); }
        Assert.Equal(rows, Rows(await client.GetStringAsync("/")));
    }

    [Fact]
    public async Task Create_RejectsTitlesLongerThanTheMaximum()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var tooLong = await PostAsync(client, "/", ("title", new string('x', TodoForm.TitleMaxLength + 1)));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, tooLong.StatusCode);
        Assert.Contains($"Enter a title of {TodoForm.TitleMaxLength} characters or fewer.",
            await tooLong.Content.ReadAsStringAsync());

        using var maxLength = await PostAsync(client, "/", ("title", new string('x', TodoForm.TitleMaxLength)));
        Assert.Equal(HttpStatusCode.Redirect, maxLength.StatusCode);
    }

    [Fact]
    public async Task Update_RedirectsToTheListAndPersistsChanges()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var completed = await PostAsync(client, "/3", ("title", "Turned over"), ("dueBy", ""), ("isComplete", "true"));
        Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
        Assert.Equal("/", completed.Headers.Location?.OriginalString);
        var row = FindRow(await client.GetStringAsync("/"), 3);
        Assert.Contains("class=\"complete todo-flash\"", row);
        Assert.Contains(">Turned over</a>", row);
        Assert.Contains("<td></td>", row);
        Assert.Contains("checked=\"checked\"", await client.GetStringAsync("/3"));

        // Unchecked checkboxes aren't submitted.
        using var reopened = await PostAsync(client, "/3", ("title", "Turned over"));
        Assert.Equal(HttpStatusCode.Redirect, reopened.StatusCode);
        Assert.DoesNotContain("checked=", await client.GetStringAsync("/3"));
    }

    [Fact]
    public async Task Update_RerendersInvalidSubmissionsInPlaceWithoutSaving()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var original = Rows(await client.GetStringAsync("/"));

        using var response = await PostAsync(client, "/4", ("title", " "), ("dueBy", "tomorrow"), ("isComplete", "true"));

        Assert.Equal(HttpStatusCode.UnprocessableEntity, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<h1 class=\"mt-5 mb-4\">Todo 4: Walk the kangaroo.</h1>", html);
        Assert.Contains("Enter a title.", html);
        Assert.Contains("Enter a valid date.", html);
        Assert.Contains("value=\"tomorrow\"", html);
        Assert.Contains("checked=\"checked\"", html);
        Assert.Equal(original, Rows(await client.GetStringAsync("/")));
    }

    [Fact]
    public async Task SetComplete_RedirectsAndPersistsTheRequestedState()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var completed = await PostAsync(client, "/4/complete", ("isComplete", "true"));
        Assert.Equal(HttpStatusCode.Redirect, completed.StatusCode);
        Assert.Equal("/", completed.Headers.Location?.OriginalString);
        var row = FindRow(await client.GetStringAsync("/"), 4);
        Assert.Contains("class=\"complete todo-flash\"", row);
        Assert.Contains(">Walk the kangaroo.</a>", row);
        Assert.Contains("""<input type="hidden" name="isComplete" value="false" />""", row);
        Assert.Contains("aria-label=\"Mark incomplete: Walk the kangaroo.\"", row);

        // Resubmitting keeps the requested state rather than toggling it back.
        using var again = await PostAsync(client, "/4/complete", ("isComplete", "true"));
        Assert.Contains("class=\"complete", FindRow(await client.GetStringAsync("/"), 4));

        using var reopened = await PostAsync(client, "/4/complete", ("isComplete", "false"));
        Assert.Equal(HttpStatusCode.Redirect, reopened.StatusCode);
        row = FindRow(await client.GetStringAsync("/"), 4);
        Assert.Contains("class=\"todo-flash\"", row);
        Assert.Contains("""<input type="hidden" name="isComplete" value="true" />""", row);
    }

    [Fact]
    public async Task Delete_RedirectsToTheListAndRemovesTheTodo()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var response = await PostAsync(client, "/2/delete");

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("/", response.Headers.Location?.OriginalString);
        Assert.DoesNotContain("id=\"todo-2\"", await client.GetStringAsync("/"));
        using var detail = await client.GetAsync("/2");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
    }

    [Theory]
    [InlineData("/99")]
    [InlineData("/99/complete")]
    [InlineData("/99/delete")]
    public async Task Mutations_ReturnNotFoundForUnknownTodos(string path)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var response = await PostAsync(client, path, ("title", "Valid title"));

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Reset_RestoresOriginalTodosWithoutReusingIds()
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var original = Rows(await client.GetStringAsync("/"));
        using var created = await PostAsync(client, "/", ("title", "Added"));
        using var deleted = await PostAsync(client, "/1/delete");

        using var reset = await PostAsync(client, "/reset");

        Assert.Equal(HttpStatusCode.Redirect, reset.StatusCode);
        Assert.Equal(original, Rows(await client.GetStringAsync("/")));
        using var detail = await client.GetAsync("/6");
        Assert.Equal(HttpStatusCode.NotFound, detail.StatusCode);
        using var next = await PostAsync(client, "/", ("title", "After reset"));
        Assert.Contains("id=\"todo-7\"", await client.GetStringAsync("/"));
    }

#if !NET11_0_OR_GREATER
    [Theory]
    [InlineData("/")]
    [InlineData("/1")]
    [InlineData("/1/complete")]
    [InlineData("/1/delete")]
    [InlineData("/reset")]
    public async Task Mutations_RejectMissingAntiforgeryTokens(string path)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var rows = Rows(await client.GetStringAsync("/"));

        using var response = await client.PostAsync(path, new FormUrlEncodedContent([new("title", "Must not be stored")]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(rows, Rows(await client.GetStringAsync("/")));
    }
#else
    [Theory]
    [InlineData("/")]
    [InlineData("/1")]
    [InlineData("/1/complete")]
    [InlineData("/1/delete")]
    [InlineData("/reset")]
    public async Task Mutations_RejectCrossSiteRequests(string path)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        var rows = Rows(await client.GetStringAsync("/"));
        client.DefaultRequestHeaders.Add("Sec-Fetch-Site", "cross-site");
        client.DefaultRequestHeaders.Add("Origin", "https://attacker.example");

        using var response = await client.PostAsync(path, new FormUrlEncodedContent([new("title", "Must not be stored")]));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        client.DefaultRequestHeaders.Clear();
        Assert.Equal(rows, Rows(await client.GetStringAsync("/")));
    }
#endif

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new() { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, params (string Name, string Value)[] fields)
    {
        var form = fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)).ToList();
#if !NET11_0_OR_GREATER
        var token = Regex.Match(await client.GetStringAsync("/"),
            $"""<input type="hidden" name="{TokenField}" value="(?<token>[^"]+)" />""");
        Assert.True(token.Success, "Expected a hidden antiforgery token.");
        form.Add(new(TokenField, token.Groups["token"].Value));
#endif
        return await client.PostAsync(path, new FormUrlEncodedContent(form));
    }

    internal static string[] Rows(string html) =>
        Regex.Matches(html, """<tr id="todo-\d+".*?</tr>""", RegexOptions.Singleline)
            .Select(match => Regex.Replace(match.Value, """(name="__RequestVerificationToken" value=")[^"]+""", "$1")).ToArray();

    private static string FindRow(string html, int id) =>
        Assert.Single(Rows(html), row => row.StartsWith($"<tr id=\"todo-{id}\"", StringComparison.Ordinal));
}
