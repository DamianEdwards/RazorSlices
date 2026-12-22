using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Text;

namespace RazorSlices.SourceGenerator.Tests;

public class RazorSliceProxyGeneratorTests
{
    [Theory]
    [InlineData(false, false, false)]
    [InlineData(false, true, false)]
    [InlineData(true, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void Proxy_CompilesWithDirectConstructor(bool hasModel, bool useRecords, bool customBase)
    {
        var (source, compilation) = Generate(hasModel, useRecords, customBase);

        Assert.Contains("new global::AspNetCoreGeneratedDocument.Slices_Hello", source);
        Assert.DoesNotContain("SliceDefinition", source);
        Assert.DoesNotContain("typeof(", source);
        Assert.DoesNotContain("DynamicallyAccessedMembers", source);
        Assert.Contains(useRecords ? "partial record Hello" : "partial class Hello", source);
        if (hasModel)
        {
            Assert.Contains("static model => new global::AspNetCoreGeneratedDocument.Slices_Hello { Model = model }", source);
            Assert.Contains(customBase ? "IRazorSliceProxy<global::TestApp.Model>.CreateSlice" : "IRazorSliceProxy<global::System.String>.CreateSlice", source);
        }
        else
        {
            Assert.Contains("static () => new global::AspNetCoreGeneratedDocument.Slices_Hello()", source);
            Assert.Contains("IRazorSliceProxy.CreateSlice()", source);
        }
        Assert.Empty(compilation.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Proxy_ReportsInaccessibleConstructorAtCompileTime()
    {
        var (_, compilation) = Generate(false, false, false, privateConstructor: true);

        Assert.Contains(compilation.GetDiagnostics(), d => d.Id == "CS0122");
    }

    [Theory]
    [InlineData("Slices/Sub/LinkedHello.cshtml", "Slices/Sub/_ViewImports.cshtml")]
    [InlineData("Slices\\Sub\\LinkedHello.cshtml", "Slices\\Sub\\_ViewImports.cshtml")]
    public void Proxy_UsesTargetPathForOutOfTreeLinkedSlicesAndViewImports(string targetPath, string importTargetPath)
    {
        var rootDirectory = Path.GetFullPath("LinkedTestRoot");
        var projectDirectory = Path.Combine(rootDirectory, "App");
        var externalDirectory = Path.Combine(rootDirectory, "External");
        var source = """
            #nullable enable
            namespace RazorSlices
            {
                public abstract class RazorSlice { }
                public abstract class RazorSlice<TModel> : RazorSlice
                {
                    public required TModel Model { get; set; }
                }
                public interface IRazorSliceProxy
                {
                    static abstract RazorSlice CreateSlice();
                }
                public interface IRazorSliceProxy<TModel>
                {
                    static abstract RazorSlice<TModel> CreateSlice(TModel model);
                }
                public static class RazorSliceFactory
                {
                    public static RazorSlice<TModel> Create<TSlice, TModel>(TModel model, System.Func<TModel, TSlice> create)
                        where TSlice : RazorSlice<TModel> => create(model);
                    public static RazorSlice<TModel> Create<TSlice, TModel>(TModel model, System.Func<TModel, TSlice> create, RazorSliceActivation<TSlice> activation)
                        where TSlice : RazorSlice<TModel> => create(model);
                }
                public sealed class RazorSliceActivation<TSlice> where TSlice : RazorSlice { }
            }
            namespace TestApp.Models
            {
                public sealed class LinkedModel { }
            }
            namespace AspNetCoreGeneratedDocument
            {
                internal sealed class Slices_Sub_LinkedHello : RazorSlices.RazorSlice<TestApp.Models.LinkedModel> { }
            }
            """;
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var compilation = CSharpCompilation.Create(
            "TestApp",
            [CSharpSyntaxTree.ParseText(source)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(runtimeDirectory, "System.Runtime.dll"))
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var parentImports = new TestText(Path.Combine(projectDirectory, "Slices", "_ViewImports.cshtml"), "@using TestApp.Models");
        // Physically named SharedSubImports.cshtml (so MSBuild marks GenerateRazorSlice=true), but linked as _ViewImports.cshtml
        var linkedImports = new TestText(Path.Combine(externalDirectory, "SharedSubImports.cshtml"), "@inherits RazorSlices.RazorSlice<LinkedModel>");
        var linkedSlice = new TestText(Path.Combine(externalDirectory, "ExternalPage.cshtml"), "<p>Linked</p>");

        var targetPaths = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [parentImports.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Slices/_ViewImports.cshtml")),
            [linkedImports.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(importTargetPath)),
            [linkedSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(targetPath))
        };

        ImmutableArray<AdditionalText> texts = [parentImports, linkedImports, linkedSlice];
        var options = new TestOptionsProvider(projectDirectory, useRecords: false, targetPaths);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new RazorSliceProxyGenerator().AsSourceGenerator()], texts, optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        Assert.Empty(diagnostics);
        var generated = Assert.Single(driver.GetRunResult().GeneratedTrees).ToString();
        Assert.Contains("namespace TestApp.Slices.Sub", generated);
        Assert.Contains("public sealed partial class LinkedHello : global::RazorSlices.IRazorSliceProxy<global::TestApp.Models.LinkedModel>", generated);
        Assert.Contains("new global::AspNetCoreGeneratedDocument.Slices_Sub_LinkedHello { Model = model }", generated);
        Assert.DoesNotContain("SharedSubImports", generated);
        Assert.DoesNotContain("ExternalPage", generated);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public void Proxy_AppendsRelativeSubdirectoryToInheritedNamespaceDirective()
    {
        var rootDirectory = Path.GetFullPath("InheritedNamespaceRoot");
        var projectDirectory = Path.Combine(rootDirectory, "App");
        var sharedDirectory = Path.Combine(rootDirectory, "Shared");
        var disjointDirectory = Path.Combine(rootDirectory, "Disjoint");
        var source = """
            #nullable enable
            namespace RazorSlices
            {
                public abstract class RazorSlice { }
                public interface IRazorSliceProxy
                {
                    static abstract RazorSlice CreateSlice();
                }
                public static class RazorSliceFactory
                {
                    public static RazorSlice Create<TSlice>(System.Func<TSlice> create) where TSlice : RazorSlice => create();
                    public static RazorSlice Create<TSlice>(System.Func<TSlice> create, RazorSliceActivation<TSlice> activation) where TSlice : RazorSlice => create();
                }
                public sealed class RazorSliceActivation<TSlice> where TSlice : RazorSlice { }
            }
            namespace ReviewTemplates
            {
                internal sealed class Views_Direct : RazorSlices.RazorSlice { }
                internal sealed class Views_Nested_SideBySide : RazorSlices.RazorSlice { }
                internal sealed class Views_Nested_Disjoint : RazorSlices.RazorSlice { }
            }
            namespace ReviewTemplates.Nested
            {
                internal sealed class Views_Nested_Greeting : RazorSlices.RazorSlice { }
                internal sealed class Views_FlatFromNested : RazorSlices.RazorSlice { }
            }
            namespace ReviewTemplates.My_Area.Deep
            {
                internal sealed class Views_My_Area_Deep_Page : RazorSlices.RazorSlice { }
            }
            namespace Custom.Explicit
            {
                internal sealed class Views_Nested_Explicit : RazorSlices.RazorSlice { }
            }
            """;
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var compilation = CSharpCompilation.Create(
            "TestApp",
            [CSharpSyntaxTree.ParseText(source)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(runtimeDirectory, "System.Runtime.dll"))
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var viewImports = new TestText(Path.Combine(sharedDirectory, "_ViewImports.cshtml"), "@namespace ReviewTemplates\n@inherits RazorSlices.RazorSlice");
        var directSlice = new TestText(Path.Combine(sharedDirectory, "Direct.cshtml"), "<p>Direct</p>");
        var nestedSlice = new TestText(Path.Combine(sharedDirectory, "Nested", "Greeting.cshtml"), "<p>Nested</p>");
        var sideBySideSlice = new TestText(Path.Combine(sharedDirectory, "SideBySide.cshtml"), "<p>SideBySide</p>");
        var disjointSlice = new TestText(Path.Combine(disjointDirectory, "Sub", "Disjoint.cshtml"), "<p>Disjoint</p>");
        var flatFromNestedSlice = new TestText(Path.Combine(sharedDirectory, "Nested", "FlatFromNested.cshtml"), "<p>FlatFromNested</p>");
        var deepSlice = new TestText(Path.Combine(sharedDirectory, "My-Area", "Deep", "Page.cshtml"), "<p>Deep</p>");
        var explicitSlice = new TestText(Path.Combine(sharedDirectory, "Nested", "Explicit.cshtml"), "@namespace Custom.Explicit\n<p>Explicit</p>");

        var targetPaths = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [viewImports.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/_ViewImports.cshtml")),
            [directSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/Direct.cshtml")),
            [nestedSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/Nested/Greeting.cshtml")),
            [sideBySideSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/Nested/SideBySide.cshtml")),
            [disjointSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/Nested/Disjoint.cshtml")),
            [flatFromNestedSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/FlatFromNested.cshtml")),
            [deepSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/My-Area/Deep/Page.cshtml")),
            [explicitSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes("Views/Nested/Explicit.cshtml"))
        };

        ImmutableArray<AdditionalText> texts = [viewImports, directSlice, nestedSlice, sideBySideSlice, disjointSlice, flatFromNestedSlice, deepSlice, explicitSlice];
        var options = new TestOptionsProvider(projectDirectory, useRecords: false, targetPaths);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new RazorSliceProxyGenerator().AsSourceGenerator()], texts, optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        Assert.Empty(diagnostics);
        var generated = Assert.Single(driver.GetRunResult().GeneratedTrees).ToString();
        Assert.Contains("new global::ReviewTemplates.Views_Direct()", generated);
        Assert.Contains("new global::ReviewTemplates.Nested.Views_Nested_Greeting()", generated);
        Assert.Contains("new global::ReviewTemplates.Views_Nested_SideBySide()", generated);
        Assert.Contains("new global::ReviewTemplates.Views_Nested_Disjoint()", generated);
        Assert.Contains("new global::ReviewTemplates.Nested.Views_FlatFromNested()", generated);
        Assert.Contains("new global::ReviewTemplates.My_Area.Deep.Views_My_Area_Deep_Page()", generated);
        Assert.Contains("new global::Custom.Explicit.Views_Nested_Explicit()", generated);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Theory]
    [InlineData(" Views/Greeting.cshtml", "TestApp._Views", "Greeting", "_Views_Greeting")]
    [InlineData(" Views\\Greeting.cshtml", "TestApp._Views", "Greeting", "_Views_Greeting")]
    [InlineData(" Greeting.cshtml", "TestApp", "_Greeting", "_Greeting")]
    public void Proxy_PreservesLeadingWhitespaceInTargetPath(
        string targetPath,
        string expectedNamespace,
        string expectedClassName,
        string expectedGeneratedType)
    {
        var rootDirectory = Path.GetFullPath("LeadingSpaceRoot");
        var projectDirectory = Path.Combine(rootDirectory, "App");
        var externalDirectory = Path.Combine(rootDirectory, "External");
        var source = $$"""
            #nullable enable
            namespace RazorSlices
            {
                public abstract class RazorSlice { }
                public interface IRazorSliceProxy
                {
                    static abstract RazorSlice CreateSlice();
                }
                public static class RazorSliceFactory
                {
                    public static RazorSlice Create<TSlice>(System.Func<TSlice> create) where TSlice : RazorSlice => create();
                    public static RazorSlice Create<TSlice>(System.Func<TSlice> create, RazorSliceActivation<TSlice> activation) where TSlice : RazorSlice => create();
                }
                public sealed class RazorSliceActivation<TSlice> where TSlice : RazorSlice { }
            }
            namespace AspNetCoreGeneratedDocument
            {
                internal sealed class {{expectedGeneratedType}} : RazorSlices.RazorSlice { }
            }
            """;
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var compilation = CSharpCompilation.Create(
            "TestApp",
            [CSharpSyntaxTree.ParseText(source)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(runtimeDirectory, "System.Runtime.dll"))
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));

        var linkedSlice = new TestText(Path.Combine(externalDirectory, "Greeting.cshtml"), "@inherits RazorSlices.RazorSlice\n<p>Hello</p>");
        var targetPaths = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            [linkedSlice.Path] = Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes(targetPath))
        };

        ImmutableArray<AdditionalText> texts = [linkedSlice];
        var options = new TestOptionsProvider(projectDirectory, useRecords: false, targetPaths);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new RazorSliceProxyGenerator().AsSourceGenerator()], texts, optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        Assert.Empty(diagnostics);
        var generated = Assert.Single(driver.GetRunResult().GeneratedTrees).ToString();
        Assert.Contains($"namespace {expectedNamespace}", generated);
        Assert.Contains($"public sealed partial class {expectedClassName} : global::RazorSlices.IRazorSliceProxy", generated);
        Assert.Contains($"new global::AspNetCoreGeneratedDocument.{expectedGeneratedType}()", generated);
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
    }

    private static (string Source, Compilation Compilation) Generate(
        bool hasModel, bool useRecords, bool customBase, bool privateConstructor = false)
    {
        var projectDirectory = Path.GetFullPath("TestProject");
        var baseType = customBase ? "TestApp.CustomSlice" : hasModel ? "RazorSlices.RazorSlice<string>" : "RazorSlices.RazorSlice";
        var source = $$"""
            #nullable enable
            namespace RazorSlices
            {
                public abstract class RazorSlice { }
                public abstract class RazorSlice<TModel> : RazorSlice
                {
                    public required TModel Model { get; set; }
                }
                public interface IRazorSliceProxy
                {
                    static abstract RazorSlice CreateSlice();
                }
                public interface IRazorSliceProxy<TModel>
                {
                    static abstract RazorSlice<TModel> CreateSlice(TModel model);
                }
                public static class RazorSliceFactory
                {
                    public static RazorSlice Create<TSlice>(System.Func<TSlice> create) where TSlice : RazorSlice => create();
                    public static RazorSlice Create<TSlice>(System.Func<TSlice> create, RazorSliceActivation<TSlice> activation) where TSlice : RazorSlice => create();
                    public static RazorSlice<TModel> Create<TSlice, TModel>(TModel model, System.Func<TModel, TSlice> create)
                        where TSlice : RazorSlice<TModel> => create(model);
                    public static RazorSlice<TModel> Create<TSlice, TModel>(TModel model, System.Func<TModel, TSlice> create, RazorSliceActivation<TSlice> activation)
                        where TSlice : RazorSlice<TModel> => create(model);
                }
                public sealed class RazorSliceActivation<TSlice> where TSlice : RazorSlice { }
            }
            namespace TestApp
            {
                public class Model { }
                public abstract class CustomSlice : RazorSlices.RazorSlice<Model> { }
            }
            namespace AspNetCoreGeneratedDocument
            {
                internal sealed class Slices_Hello : {{baseType}}
                {
                    {{(privateConstructor ? "private" : "public")}} Slices_Hello() { }
                }
            }
            """;
        var runtimeDirectory = Path.GetDirectoryName(typeof(object).Assembly.Location)!;
        var compilation = CSharpCompilation.Create(
            "TestApp",
            [CSharpSyntaxTree.ParseText(source)],
            [
                MetadataReference.CreateFromFile(typeof(object).Assembly.Location),
                MetadataReference.CreateFromFile(Path.Combine(runtimeDirectory, "System.Runtime.dll"))
            ],
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        ImmutableArray<AdditionalText> texts =
        [
            new TestText(Path.Combine(projectDirectory, "Slices", "_ViewImports.cshtml"), $"@inherits {baseType}"),
            new TestText(Path.Combine(projectDirectory, "Slices", "Hello.cshtml"), "<p>Hello</p>")
        ];
        var options = new TestOptionsProvider(projectDirectory, useRecords);
        GeneratorDriver driver = CSharpGeneratorDriver.Create(
            [new RazorSliceProxyGenerator().AsSourceGenerator()], texts, optionsProvider: options);

        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);

        Assert.Empty(diagnostics);
        return (Assert.Single(driver.GetRunResult().GeneratedTrees).ToString(), output);
    }

    private sealed class TestText(string path, string content) : AdditionalText
    {
        public override string Path => path;
        public override SourceText GetText(CancellationToken cancellationToken = default)
        {
            return SourceText.From(content);
        }
    }

    private sealed class TestOptions(Dictionary<string, string> values) : AnalyzerConfigOptions
    {
        public override bool TryGetValue(string key, out string value)
        {
            return values.TryGetValue(key, out value!);
        }
    }

    private sealed class TestOptionsProvider(
        string projectDirectory,
        bool useRecords,
        Dictionary<string, string>? targetPaths = null) : AnalyzerConfigOptionsProvider
    {
        public override AnalyzerConfigOptions GlobalOptions { get; } = new TestOptions(new()
        {
            ["build_property.RootNamespace"] = "TestApp",
            ["build_property.MSBuildProjectDirectory"] = projectDirectory,
            ["build_property.RazorSliceProxiesAsRecords"] = useRecords.ToString()
        });

        public override AnalyzerConfigOptions GetOptions(SyntaxTree tree)
        {
            return new TestOptions([]);
        }

        public override AnalyzerConfigOptions GetOptions(AdditionalText textFile)
        {
            var values = new Dictionary<string, string>
            {
                ["build_metadata.RazorGenerate.GenerateRazorSlice"] =
                (Path.GetFileName(textFile.Path) != "_ViewImports.cshtml").ToString()
            };
            if (targetPaths is not null && targetPaths.TryGetValue(textFile.Path, out var targetPath))
            {
                values["build_metadata.AdditionalFiles.TargetPath"] = targetPath;
            }
            return new TestOptions(values);
        }
    }
}
