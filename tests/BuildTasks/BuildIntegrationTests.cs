using System.Diagnostics;
using Mono.Cecil;

namespace RazorSlices.BuildTasks.Tests;

public class BuildIntegrationTests
{
    private static readonly string[] Templates =
        ["Hello", "Minimal", "MinimalModel", "FullModel", "CustomMinimal", "CustomFull", "Markup", "Composed"];

    [Theory]
    [InlineData("net10.0")]
    [InlineData("net11.0")]
    public async Task OptimizationDefaultsAndOptOutWorkWithoutCleaning(string framework)
    {
        var root = FindRoot();
        var artifacts = Path.Combine(root, "artifacts", "OptimizerTests", Guid.NewGuid().ToString("N"));
        var project = Path.Combine(root, "tests", "BuildTasks", "Integration", "OptimizerSample.csproj");
        Directory.CreateDirectory(artifacts);
        try
        {
            await Build("Debug");
            Assert.Equal(5, CountProperties("debug"));
            await Build("Release");
            Assert.Equal(0, CountProperties("release"));
            var lastWrite = File.GetLastWriteTimeUtc(AssemblyPath("release"));
            await Build("Release");
            Assert.Equal(lastWrite, File.GetLastWriteTimeUtc(AssemblyPath("release")));
            await Build("Release", "-p:RazorSlicesRemoveMvcDefaultInjectedProperties=false");
            Assert.Equal(5, CountProperties("release"));
            await Build("Release");
            Assert.Equal(0, CountProperties("release"));
            await Build("Release", "-p:Optimize=false", "-p:RazorSlicesRemoveMvcDefaultInjectedProperties=true");
            Assert.Equal(5, CountProperties("release"));
            await Build("Release", "-p:OptimizerTestDebugType=none");
            Assert.Equal(0, CountProperties("release"));
            await Build("Release", "-p:OptimizerTestDebugType=embedded");
            Assert.Equal(0, CountProperties("release"));

            Assert.Contains("Optimized full, minimal, model, custom-base, and helper templates rendered successfully.",
                await Run(AssemblyPath("release")));
        }
        finally
        {
            Directory.Delete(artifacts, recursive: true);
        }

        string AssemblyPath(string configuration) => Path.Combine(artifacts, "bin", "OptimizerSample", configuration, "OptimizerSample.dll");

        int CountProperties(string configuration)
        {
            using var module = ModuleDefinition.ReadModule(AssemblyPath(configuration));
            var counts = Templates.Select(name =>
            {
                var template = module.Types.Single(t => t.FullName == "AspNetCoreGeneratedDocument." + name);
                Assert.Equal(template.Properties.Count, template.Fields.Count);
                return template.Properties.Count;
            }).ToArray();
            Assert.All(counts, count => Assert.Equal(counts[0], count));
            return counts[0];
        }

        async Task Build(string configuration, params string[] extra)
        {
            await Run(new[]
            {
                "build", project, "-c", configuration, "--disable-build-servers", "--nologo", "-v:q",
                "-p:ArtifactsPath=" + artifacts, "-p:OptimizerTestTargetFramework=" + framework
            }.Concat(extra).ToArray());
        }

        Task<string> Run(params string[] arguments)
        {
            return RunDotNet(root, arguments);
        }
    }

    [Theory]
    [InlineData("net10.0")]
    [InlineData("net11.0")]
    public async Task LinkedRazorSlicesCompileOptimizeAndRender(string framework)
    {
        var root = FindRoot();
        var testRoot = Path.Combine(Path.GetTempPath(), "RazorSlicesLinkedTests", Guid.NewGuid().ToString("N"));
        var artifacts = Path.Combine(testRoot, "artifacts");
        var externalDir = Path.Combine(testRoot, "src", "External");
        var sharedNestedDir = Path.Combine(externalDir, "Shared", "Nested");
        var sideBySideDir = Path.Combine(externalDir, "SideBySide");
        var disjointNestedDir = Path.Combine(externalDir, "Disjoint", "Nested");
        var renamedDir = Path.Combine(externalDir, "Renamed");
        var appDir = Path.Combine(testRoot, "src", "App");
        var subDir = Path.Combine(appDir, "Slices", "Sub");
        Directory.CreateDirectory(artifacts);
        Directory.CreateDirectory(sharedNestedDir);
        Directory.CreateDirectory(sideBySideDir);
        Directory.CreateDirectory(disjointNestedDir);
        Directory.CreateDirectory(renamedDir);
        Directory.CreateDirectory(subDir);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(externalDir, "SharedImports.cshtml"),
                "@using RazorSlices\n@using LinkedSample.Slices\n@inherits RazorSlice<string>\n");
            await File.WriteAllTextAsync(Path.Combine(externalDir, "SharedLayout.cshtml"),
                "@inherits RazorLayoutSlice<string>\n<main data-title=\"@Model\">@await RenderBodyAsync()</main>\n");
            await File.WriteAllTextAsync(Path.Combine(externalDir, "ExternalPage.cshtml"),
                "@implements IUsesLayout<_Layout, string>\n<p>Hello @Model.Name</p>\n@functions { public string LayoutModel => $\"Title: {Model.Name}\"; }\n");
            await File.WriteAllTextAsync(Path.Combine(externalDir, "Shared", "_ViewImports.cshtml"),
                "@using RazorSlices\n@namespace ReviewTemplates\n");
            await File.WriteAllTextAsync(Path.Combine(sharedNestedDir, "Greeting.cshtml"),
                "@inherits RazorSlice<string>\n<p>Nested @Model</p>\n");
            await File.WriteAllTextAsync(Path.Combine(sideBySideDir, "_ViewImports.cshtml"),
                "@using RazorSlices\n@namespace ReviewTemplates\n");
            await File.WriteAllTextAsync(Path.Combine(sideBySideDir, "Greeting.cshtml"),
                "@inherits RazorSlice<string>\n<p>Side-by-side @Model</p>\n");
            await File.WriteAllTextAsync(Path.Combine(disjointNestedDir, "Disjoint.cshtml"),
                "@inherits RazorSlice<string>\n<p>Disjoint @Model</p>\n");
            await File.WriteAllTextAsync(Path.Combine(externalDir, "LeadingSpace.cshtml"),
                "@using RazorSlices\n@inherits RazorSlice\n<p>Leading space</p>\n");
            await File.WriteAllTextAsync(Path.Combine(renamedDir, "_ViewImports.cshtml"),
                "@inherits RazorSlice\n<p>Renamed import</p>\n");
            await File.WriteAllTextAsync(Path.Combine(renamedDir, "_ViewStart.cshtml"),
                "@inherits RazorSlice\n<p>Renamed start</p>\n");
            await File.WriteAllTextAsync(Path.Combine(subDir, "_ViewImports.cshtml"),
                "@using LinkedSample.Models\n@inherits RazorSlice<GreetingModel>\n");
            await File.WriteAllTextAsync(Path.Combine(appDir, "GreetingModel.cs"),
                "namespace LinkedSample.Models;\n\npublic sealed record GreetingModel(string Name);\n");
            await File.WriteAllTextAsync(Path.Combine(appDir, "Program.cs"), """
                using RazorSlices;
                using LinkedSample.Models;

                using var slice = LinkedSample.Slices.Sub.Greeting.Create(new GreetingModel("World"));
                var html = await slice.RenderAsync();
                if (!html.Contains("<main data-title=\"Title: World\">", StringComparison.Ordinal) ||
                    !html.Contains("<p>Hello World</p>", StringComparison.Ordinal))
                {
                    throw new InvalidOperationException($"Unexpected linked slice output: {html}");
                }

                using var nested = LinkedSample.Views.Nested.Greeting.Create("Review");
                var nestedHtml = (await nested.RenderAsync()).Trim();
                if (nestedHtml != "<p>Nested Review</p>")
                {
                    throw new InvalidOperationException($"Unexpected nested namespace output: {nestedHtml}");
                }

                using var sideBySide = LinkedSample.SideBySideViews.Nested.Greeting.Create("Review");
                var sideBySideHtml = (await sideBySide.RenderAsync()).Trim();
                if (sideBySideHtml != "<p>Side-by-side Review</p>")
                {
                    throw new InvalidOperationException($"Unexpected side-by-side namespace output: {sideBySideHtml}");
                }

                using var disjoint = LinkedSample.Views.Nested.Disjoint.Create("Review");
                var disjointHtml = (await disjoint.RenderAsync()).Trim();
                if (disjointHtml != "<p>Disjoint Review</p>")
                {
                    throw new InvalidOperationException($"Unexpected disjoint namespace output: {disjointHtml}");
                }

                using var leadingSpace = LinkedSample._Views.Greeting.Create();
                var leadingSpaceHtml = (await leadingSpace.RenderAsync()).Trim();
                if (leadingSpaceHtml != "<p>Leading space</p>")
                {
                    throw new InvalidOperationException($"Unexpected leading-space link output: {leadingSpaceHtml}");
                }

                using var renamed = LinkedSample.Slices.Renamed.Create();
                var renamedHtml = (await renamed.RenderAsync()).Trim();
                if (renamedHtml != "<p>Renamed import</p>")
                {
                    throw new InvalidOperationException($"Unexpected renamed import output: {renamedHtml}");
                }

                using var renamedStart = LinkedSample.Slices.FromViewStart.Create();
                var renamedStartHtml = (await renamedStart.RenderAsync()).Trim();
                if (renamedStartHtml != "<p>Renamed start</p>")
                {
                    throw new InvalidOperationException($"Unexpected renamed start output: {renamedStartHtml}");
                }

                Console.WriteLine("Linked Razor slices compiled and rendered successfully.");
                """);

            var propsPath = Path.Combine(root, "src", "RazorSlices", "build", "RazorSlices.props");
            var targetsPath = Path.Combine(root, "src", "RazorSlices", "build", "RazorSlices.targets");
            var razorSlicesProject = Path.Combine(root, "src", "RazorSlices", "RazorSlices.csproj");
            var sourceGeneratorProject = Path.Combine(root, "src", "SourceGenerator", "SourceGenerator.csproj");
            var projectPath = Path.Combine(appDir, "LinkedSample.csproj");
            await File.WriteAllTextAsync(projectPath, $"""
                <Project Sdk="Microsoft.NET.Sdk.Razor">
                  <Import Project="{propsPath}" />
                  <PropertyGroup>
                    <TargetFramework>{framework}</TargetFramework>
                    <LangVersion>14.0</LangVersion>
                    <OutputType>Exe</OutputType>
                    <UseArtifactsOutput>true</UseArtifactsOutput>
                    <TreatWarningsAsErrors>true</TreatWarningsAsErrors>
                    <AddRazorSupportForMvc>true</AddRazorSupportForMvc>
                    <Nullable>enable</Nullable>
                    <ImplicitUsings>enable</ImplicitUsings>
                  </PropertyGroup>
                  <ItemGroup>
                    <FrameworkReference Include="Microsoft.AspNetCore.App" />
                    <ProjectReference Include="{razorSlicesProject}" />
                    <ProjectReference Include="{sourceGeneratorProject}" OutputItemType="Analyzer" ReferenceOutputAssembly="false" GlobalPropertiesToRemove="PublishAot;PublishTrimmed;PublishSingleFile;PublishReadyToRun;SelfContained;RuntimeIdentifier" />
                    <Content Include="../External/SharedImports.cshtml" Link="Slices/_ViewImports.cshtml" />
                    <Content Include="../External/SharedLayout.cshtml" Link="Slices/_Layout.cshtml" />
                    <Content Include="../External/ExternalPage.cshtml" Link="Slices/Sub/Greeting.cshtml" />
                    <Content Include="../External/Shared/_ViewImports.cshtml" Link="Views/_ViewImports.cshtml" />
                    <Content Include="../External/Shared/Nested/Greeting.cshtml" Link="Views/Nested/Greeting.cshtml" />
                    <Content Include="../External/SideBySide/_ViewImports.cshtml" Link="SideBySideViews/_ViewImports.cshtml" />
                    <Content Include="../External/SideBySide/Greeting.cshtml" Link="SideBySideViews/Nested/Greeting.cshtml" />
                    <Content Include="../External/Disjoint/Nested/Disjoint.cshtml" Link="Views/Nested/Disjoint.cshtml" />
                    <Content Include="../External/LeadingSpace.cshtml" Link=" Views/Greeting.cshtml" />
                    <Content Include="../External/Renamed/_ViewImports.cshtml" Link="Slices/Renamed.cshtml" />
                    <Content Include="../External/Renamed/_ViewStart.cshtml" Link="Slices\FromViewStart.cshtml" />
                  </ItemGroup>
                  <Import Project="{targetsPath}" />
                </Project>
                """);

            await RunDotNet(root, "build", projectPath, "-c", "Release", "--disable-build-servers", "--nologo", "-v:q",
                "-p:ArtifactsPath=" + artifacts);

            var assemblyPath = Path.Combine(artifacts, "bin", "LinkedSample", "release", "LinkedSample.dll");
            using (var module = ModuleDefinition.ReadModule(assemblyPath))
            {
                var layout = module.Types.Single(t => t.FullName == "AspNetCoreGeneratedDocument.Slices__Layout");
                Assert.Empty(layout.Properties);

                var greeting = module.Types.Single(t => t.FullName == "AspNetCoreGeneratedDocument.Slices_Sub_Greeting");
                Assert.Equal(["LayoutModel"], greeting.Properties.Select(p => p.Name).ToArray());

                var nested = module.Types.Single(t => t.FullName == "ReviewTemplates.Nested.Views_Nested_Greeting");
                Assert.Empty(nested.Properties);

                var sideBySide = module.Types.Single(t => t.FullName == "ReviewTemplates.SideBySideViews_Nested_Greeting");
                Assert.Empty(sideBySide.Properties);

                var disjoint = module.Types.Single(t => t.FullName == "ReviewTemplates.Views_Nested_Disjoint");
                Assert.Empty(disjoint.Properties);

                var leadingSpace = module.Types.Single(t => t.FullName == "AspNetCoreGeneratedDocument._Views_Greeting");
                Assert.Empty(leadingSpace.Properties);

                var renamed = module.Types.Single(t => t.FullName == "AspNetCoreGeneratedDocument.Slices_Renamed");
                Assert.Empty(renamed.Properties);

                var renamedStart = module.Types.Single(t => t.FullName == "AspNetCoreGeneratedDocument.Slices_FromViewStart");
                Assert.Empty(renamedStart.Properties);

                Assert.DoesNotContain(module.Types, t => t.Name == "SharedImports");
            }

            Assert.Contains("Linked Razor slices compiled and rendered successfully.", await RunDotNet(root, assemblyPath));
        }
        finally
        {
            Directory.Delete(testRoot, recursive: true);
        }
    }

    private static async Task<string> RunDotNet(string workingDirectory, params string[] arguments)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo("dotnet")
            {
                WorkingDirectory = workingDirectory,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            }
        };
        foreach (var argument in arguments)
        {
            process.StartInfo.ArgumentList.Add(argument);
        }
        Assert.True(process.Start());
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(2));
        try
        {
            await process.WaitForExitAsync(timeout.Token);
        }
        catch (OperationCanceledException)
        {
            process.Kill(entireProcessTree: true);
            throw;
        }
        var output = await stdout + Environment.NewLine + await stderr;
        Assert.True(process.ExitCode == 0, output);
        return output;
    }

    private static string FindRoot()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "RazorSlices.slnx")))
            {
                return directory.FullName;
            }
        }
        throw new DirectoryNotFoundException("Could not locate the RazorSlices repository.");
    }
}
