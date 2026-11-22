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

    // Every unsafe endpoint, and form fields that make a request to any of them valid apart from antiforgery.
    private static readonly string[] MutationPaths = ["/", "/1", "/1/complete", "/1/delete", "/reset"];

    public static TheoryData<string> MutationPathData => [.. MutationPaths];

    private static readonly (string Name, string Value)[] ValidFields = [("title", "Valid title"), ("isComplete", "true")];

    [Theory]
    [InlineData("/")]
    [InlineData("/1")]
    public async Task Forms_RenderAntiforgeryTokensOnlyWhenTheRuntimeUsesThem(string path)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var response = await client.GetAsync(path);

        var forms = Regex.Matches(await response.Content.ReadAsStringAsync(),
            """<form\b[^>]*\bmethod="post"[^>]*>.*?</form>""", RegexOptions.Singleline);
        Assert.True(forms.Count >= 2, "Expected the page's post forms.");
        var antiforgeryCookies = response.Headers.TryGetValues("Set-Cookie", out var cookies)
            ? cookies.Where(cookie => cookie.StartsWith(".AspNetCore.Antiforgery.", StringComparison.Ordinal))
            : [];
#if NET11_0_OR_GREATER
        Assert.All(forms, form => Assert.DoesNotContain(TokenField, form.Value));
        Assert.Empty(antiforgeryCookies);
#else
        Assert.All(forms, form => Assert.Matches($"""<input type="hidden" name="{TokenField}" value="[^"]+" />""", form.Value));
        Assert.Single(antiforgeryCookies);
#endif
    }

#if !NET11_0_OR_GREATER
    [Theory]
    [MemberData(nameof(MutationPathData))]
    public async Task Mutations_AcceptValidTokens(string path)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);

        using var response = await PostAsync(client, path, ValidFields);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    public static TheoryData<string, string> InvalidTokenCases()
    {
        var data = new TheoryData<string, string>();
        foreach (var path in MutationPaths)
        {
            foreach (var tokenCase in new[] { "missing", "invalid", "other session" })
            {
                data.Add(path, tokenCase);
            }
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(InvalidTokenCases))]
    public async Task Mutations_RejectMissingInvalidOrMismatchedTokensWithoutChangingData(string path, string tokenCase)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateClient(factory);
        var rows = await RowsAfterChangeAsync(client);
        var fields = ValidFields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)).ToList();
        switch (tokenCase)
        {
            case "invalid":
                fields.Add(new(TokenField, "invalid-token"));
                break;
            case "other session":
                // A token issued to another browser doesn't match this client's antiforgery cookie.
                using (var otherClient = CreateClient(factory))
                {
                    fields.Add(new(TokenField, ReadToken(await otherClient.GetStringAsync("/"))));
                }
                break;
        }

        using var response = await client.PostAsync(path, new FormUrlEncodedContent(fields));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(rows, Rows(await client.GetStringAsync("/")));
    }
#else
    public static TheoryData<string, string?, string?> TrustedBrowserCases()
    {
        var data = new TheoryData<string, string?, string?>();
        foreach (var path in MutationPaths)
        {
            data.Add(path, "same-origin", null);
            data.Add(path, "none", null);
            data.Add(path, null, "https://localhost");
            data.Add(path, null, null);
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(TrustedBrowserCases))]
    public async Task Mutations_AcceptTrustedBrowserHeaders(string path, string? fetchSite, string? origin)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateHttpsClient(factory, fetchSite, origin);

        using var response = await PostAsync(client, path, ValidFields);

        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
    }

    public static TheoryData<string, string?, string> UntrustedBrowserCases()
    {
        var data = new TheoryData<string, string?, string>();
        foreach (var path in MutationPaths)
        {
            data.Add(path, "cross-site", "https://attacker.example");
            data.Add(path, "same-site", "https://other.localhost");
            data.Add(path, null, "https://attacker.example");
            data.Add(path, null, "http://localhost");
            data.Add(path, null, "https://localhost:8443");
        }
        return data;
    }

    [Theory]
    [MemberData(nameof(UntrustedBrowserCases))]
    public async Task Mutations_RejectUntrustedBrowserHeadersWithoutChangingData(string path, string? fetchSite, string origin)
    {
        using var factory = new WebApplicationFactory<Program>();
        using var client = CreateHttpsClient(factory, null, null);
        var rows = await RowsAfterChangeAsync(client);
        if (fetchSite is not null) { client.DefaultRequestHeaders.Add("Sec-Fetch-Site", fetchSite); }
        client.DefaultRequestHeaders.Add("Origin", origin);

        using var response = await PostAsync(client, path, ValidFields);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        client.DefaultRequestHeaders.Clear();
        Assert.Equal(rows, Rows(await client.GetStringAsync("/")));
    }

    private static HttpClient CreateHttpsClient(WebApplicationFactory<Program> factory, string? fetchSite, string? origin)
    {
        var client = factory.CreateClient(new() { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });
        if (fetchSite is not null) { client.DefaultRequestHeaders.Add("Sec-Fetch-Site", fetchSite); }
        if (origin is not null) { client.DefaultRequestHeaders.Add("Origin", origin); }
        return client;
    }
#endif

    // Changes the seed data first so a rejected reset is distinguishable from an accepted one.
    private static async Task<string[]> RowsAfterChangeAsync(HttpClient client)
    {
        using var created = await PostAsync(client, "/", ("title", "Added before the attempt"));
        Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
        // The first request consumes the one-time flash for the new row.
        Assert.Contains("todo-flash", await client.GetStringAsync("/"));
        var rows = Rows(await client.GetStringAsync("/"));
        Assert.Equal(6, rows.Length);
        return rows;
    }

    private static string ReadToken(string html)
    {
        var token = Regex.Match(html, $"""<input type="hidden" name="{TokenField}" value="(?<token>[^"]+)" />""");
        Assert.True(token.Success, "Expected a hidden antiforgery token.");
        return token.Groups["token"].Value;
    }

    private static HttpClient CreateClient(WebApplicationFactory<Program> factory) =>
        factory.CreateClient(new() { AllowAutoRedirect = false });

    private static async Task<HttpResponseMessage> PostAsync(HttpClient client, string path, params (string Name, string Value)[] fields)
    {
        var form = fields.Select(field => new KeyValuePair<string, string>(field.Name, field.Value)).ToList();
#if !NET11_0_OR_GREATER
        form.Add(new(TokenField, ReadToken(await client.GetStringAsync("/"))));

#endif
        return await client.PostAsync(path, new FormUrlEncodedContent(form));
    }

    internal static string[] Rows(string html) =>
        Regex.Matches(html, """<tr id="todo-\d+".*?</tr>""", RegexOptions.Singleline)
            .Select(match => Regex.Replace(match.Value, """(name="__RequestVerificationToken" value=")[^"]+""", "$1")).ToArray();

    private static string FindRow(string html, int id) =>
        Assert.Single(Rows(html), row => row.StartsWith($"<tr id=\"todo-{id}\"", StringComparison.Ordinal));
}
