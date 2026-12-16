using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Xrm.Sdk;
using NSubstitute;
using System.Reflection;
using XrmSync.Analyzer;
using XrmSync.Analyzer.Analyzers;
using XrmSync.Analyzer.Extensions;
using XrmSync.Model;
using XrmSync.Model.CustomApi;
using XrmSync.Model.Plugin;

namespace Tests.Plugins;

public sealed class AssemblyAnalyzerTests : IDisposable
{
	private readonly string folder = Path.Combine(Path.GetTempPath(), "XrmSyncAnalyzerTests", Guid.NewGuid().ToString("N"));

	public AssemblyAnalyzerTests() => Directory.CreateDirectory(folder);

	[Fact]
	public void AnalyzeAssemblyRejectsMissingFile()
	{
		var path = Path.Combine(folder, "missing.dll");

		var ex = Assert.Throws<AnalysisException>(() => CreateAnalyzer().AnalyzeAssembly(path, "new"));

		Assert.Contains(Path.GetFullPath(path), ex.Message);
		Assert.Contains("Assembly not found", ex.Message);
	}

	[Fact]
	public void AnalyzeAssemblyRejectsExistingNonDllBeforeLoadingIt()
	{
		var path = Path.Combine(folder, "assembly.txt");
		File.WriteAllText(path, "not an assembly");

		var ex = Assert.Throws<AnalysisException>(() => CreateAnalyzer().AnalyzeAssembly(path, "new"));

		Assert.Contains("Invalid assembly file type: .txt, expected DLL", ex.Message);
	}

	[Fact]
	public void AnalyzeAssemblyCombinesAndSortsEveryAnalyzersResultsAndPreservesMetadata()
	{
		// Model.dll has real loadable types without needing sample builds or executing plugins.
		var path = Path.Combine(folder, "Renamed.DLL");
		File.Copy(typeof(AssemblyInfo).Assembly.Location, path);
		var firstPluginAnalyzer = Substitute.For<IAnalyzer<PluginDefinition>>();
		var secondPluginAnalyzer = Substitute.For<IAnalyzer<PluginDefinition>>();
		var firstApiAnalyzer = Substitute.For<IAnalyzer<CustomApiDefinition>>();
		var secondApiAnalyzer = Substitute.For<IAnalyzer<CustomApiDefinition>>();
		var alpha = new PluginDefinition("Alpha") { PluginSteps = [] };
		var zulu = new PluginDefinition("Zulu") { PluginSteps = [] };
		var alphaApi = MakeApi("AlphaApi");
		var zuluApi = MakeApi("ZuluApi");
		firstPluginAnalyzer.AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), "publisher").Returns([zulu]);
		secondPluginAnalyzer.AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), "publisher").Returns([alpha]);
		firstApiAnalyzer.AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), "publisher").Returns([zuluApi]);
		secondApiAnalyzer.AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), "publisher").Returns([alphaApi]);
		var analyzer = CreateAnalyzer([firstPluginAnalyzer, secondPluginAnalyzer], [firstApiAnalyzer, secondApiAnalyzer]);

		var result = analyzer.AnalyzeAssembly(path, "publisher");

		Assert.Equal("Renamed", result.Name);
		Assert.Equal(Path.GetFullPath(path), result.DllPath);
		Assert.Equal(typeof(AssemblyInfo).Assembly.GetName().Version!.ToString(), result.Version);
		Assert.Equal(File.ReadAllBytes(path).Sha1Checksum(), result.Hash);
		Assert.Equal(Guid.Empty, result.Id);
		Assert.Collection(result.Plugins, p => Assert.Same(alpha, p), p => Assert.Same(zulu, p));
		Assert.Collection(result.CustomApis, a => Assert.Same(alphaApi, a), a => Assert.Same(zuluApi, a));
		foreach (var pluginAnalyzer in new[] { firstPluginAnalyzer, secondPluginAnalyzer })
			pluginAnalyzer.Received(1).AnalyzeTypes(Arg.Is<IEnumerable<Type>>(types => types.Any(t => t.FullName == typeof(AssemblyInfo).FullName)), "publisher");
		foreach (var apiAnalyzer in new[] { firstApiAnalyzer, secondApiAnalyzer })
			apiAnalyzer.Received(1).AnalyzeTypes(Arg.Is<IEnumerable<Type>>(types => types.Any(t => t.FullName == typeof(AssemblyInfo).FullName)), "publisher");
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AnalyzeAssemblyWrapsAllValidationErrorsWithTheirOriginalCause(bool failCustomApis)
	{
		var pluginAnalyzer = Substitute.For<IAnalyzer<PluginDefinition>>();
		var apiAnalyzer = Substitute.For<IAnalyzer<CustomApiDefinition>>();
		var errors = new AggregateException(new AnalysisException("First invalid constructor"), new AnalysisException("Second invalid constructor"));
		pluginAnalyzer.AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), "new").Returns(_ => failCustomApis ? [] : throw errors);
		apiAnalyzer.AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), "new").Returns(_ => throw errors);
		var analyzer = CreateAnalyzer([pluginAnalyzer], [apiAnalyzer]);

		var ex = Assert.Throws<AnalysisException>(() => analyzer.AnalyzeAssembly(typeof(AssemblyInfo).Assembly.Location, "new"));

		Assert.Same(errors, ex.InnerException);
		Assert.Contains("2 error(s)", ex.Message);
		Assert.Contains("First invalid constructor", ex.Message);
		Assert.Contains("Second invalid constructor", ex.Message);
	}

	[Fact]
	public void AnalyzeAssemblyAllowsTypesWithoutRegistrations()
	{
		var result = CreateAnalyzer().AnalyzeAssembly(typeof(AssemblyInfo).Assembly.Location, "new");

		Assert.Empty(result.Plugins);
		Assert.Empty(result.CustomApis);
	}

	[Fact]
	public void AnalyzeAssemblyAddsKeptTypeWithoutSteps()
	{
		var analyzer = CreateAnalyzer(keepTypes: [typeof(KeptPlugin).FullName!]);

		var result = analyzer.AnalyzeAssembly(typeof(KeptPlugin).Assembly.Location, "new");

		var kept = Assert.Single(result.Plugins);
		Assert.Equal(typeof(KeptPlugin).FullName, kept.Name);
		Assert.Empty(kept.PluginSteps);
	}

	[Fact]
	public void AnalyzeAssemblyDoesNotDuplicateKeptTypeAlreadyReportedByAnAnalyzer()
	{
		var withSteps = new PluginDefinition(typeof(KeptPlugin).FullName!) { PluginSteps = [] };
		var pluginAnalyzer = Substitute.For<IAnalyzer<PluginDefinition>>();
		pluginAnalyzer.AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), "new").Returns([withSteps]);
		var analyzer = CreateAnalyzer([pluginAnalyzer], keepTypes: [typeof(KeptPlugin).FullName!]);

		var result = analyzer.AnalyzeAssembly(typeof(KeptPlugin).Assembly.Location, "new");

		Assert.Same(withSteps, Assert.Single(result.Plugins));
	}

	[Fact]
	public void AnalyzeAssemblyRejectsKeptTypeThatIsNotInTheAssembly()
	{
		var analyzer = CreateAnalyzer(keepTypes: ["Does.Not.Exist"]);

		var ex = Assert.Throws<AnalysisException>(() => analyzer.AnalyzeAssembly(typeof(KeptPlugin).Assembly.Location, "new"));

		Assert.Contains("Does.Not.Exist", ex.Message);
		Assert.Contains("not found", ex.Message);
	}

	[Fact]
	public void AnalyzeAssemblyRejectsKeptTypeThatIsNotAPlugin()
	{
		var analyzer = CreateAnalyzer(keepTypes: [typeof(NotAPlugin).FullName!]);

		var ex = Assert.Throws<AnalysisException>(() => analyzer.AnalyzeAssembly(typeof(KeptPlugin).Assembly.Location, "new"));

		Assert.Contains("IPlugin", ex.Message);
	}

	[Fact]
	public void GetLoadableTypesRetainsSuccessfullyLoadedTypesAfterPartialFailure()
	{
		var assembly = new PartiallyLoadableAssembly();

		var result = assembly.GetLoadableTypes().ToList();

		Assert.Equal(new[] { typeof(string), typeof(int) }, result);
	}

	[Theory]
	[InlineData("", "DA39A3EE5E6B4B0D3255BFEF95601890AFD80709")]
	[InlineData("abc", "A9993E364706816ABA3E25717850C26C9CD0D89D")]
	public void Sha1ChecksumMatchesKnownVectors(string input, string expected)
	{
		Assert.Equal(expected, System.Text.Encoding.UTF8.GetBytes(input).Sha1Checksum());
	}

	public void Dispose() => Directory.Delete(folder, recursive: true);

	private static AssemblyAnalyzer CreateAnalyzer(
		IEnumerable<IAnalyzer<PluginDefinition>>? plugins = null,
		IEnumerable<IAnalyzer<CustomApiDefinition>>? apis = null,
		IReadOnlyList<string>? keepTypes = null) =>
		new(NullLogger<AssemblyAnalyzer>.Instance, plugins ?? [], apis ?? [],
			keepTypes is null ? null : Options.Create(PluginSyncCommandOptions.Empty with { KeepTypes = keepTypes }));

	private static CustomApiDefinition MakeApi(string name) => new(name)
	{
		PluginType = new PluginType(name + "Plugin"), UniqueName = "publisher_" + name,
		DisplayName = name, Description = "", BoundEntityLogicalName = "", ExecutePrivilegeName = ""
	};

	private sealed class PartiallyLoadableAssembly : Assembly
	{
		public override Type[] GetTypes() => throw new ReflectionTypeLoadException(
			[typeof(string), null, typeof(int), null],
			[new TypeLoadException("Missing first dependency"), new TypeLoadException("Missing second dependency")]);
	}
}

public class KeptPlugin : IPlugin
{
	public void Execute(IServiceProvider serviceProvider) { }
}

public class NotAPlugin;
