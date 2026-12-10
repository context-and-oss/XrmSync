using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Text.Json;
using System.Text.Json.Nodes;
using XrmSync.Analyzer;
using XrmSync.Analyzer.Analyzers.DAXIF;
using XrmSync.Analyzer.Analyzers.XrmPluginCore;
using XrmSync.Analyzer.Extensions;
using XrmSync.Analyzer.Reader;
using XrmSync.Model;

namespace Tests.Plugins;

public class AssemblyReaderTests
{
	private readonly ILogger<LocalReader> logger = Substitute.For<ILogger<LocalReader>>();
	private readonly IAssemblyAnalyzer analyzer = Substitute.For<IAssemblyAnalyzer>();
	private readonly LocalReader assemblyReader;

	public AssemblyReaderTests()
	{
		assemblyReader = new LocalReader(logger, analyzer);
	}

	private static AssemblyAnalyzer CreateAnalyzer() => new(
		NullLogger<AssemblyAnalyzer>.Instance,
		[new DAXIFPluginAnalyzer(), new CorePluginAnalyzer()],
		[new DAXIFCustomApiAnalyzer(), new CoreCustomApiAnalyzer()]
	);

	[Fact]
	public async Task ReadAssemblyAsyncWithNullPathThrowsArgumentException()
	{
		// Arrange
		string? assemblyPath = null;

		// Act & Assert
		await Assert.ThrowsAsync<AnalysisException>(() => assemblyReader.ReadAssemblyAsync(assemblyPath!, "new", CancellationToken.None));
	}

	[Fact]
	public async Task ReadAssemblyAsyncWithEmptyPathThrowsAnalysisException()
	{
		// Arrange
		var assemblyPath = "";

		// Act & Assert
		await Assert.ThrowsAsync<AnalysisException>(() => assemblyReader.ReadAssemblyAsync(assemblyPath, "new", CancellationToken.None));
	}

	[Fact]
	public async Task ReadAssemblyAsyncWithWhitespacePathThrowsAnalysisException()
	{
		// Arrange
		var assemblyPath = "   ";

		// Act & Assert
		await Assert.ThrowsAsync<AnalysisException>(() => assemblyReader.ReadAssemblyAsync(assemblyPath, "new", CancellationToken.None));
	}

	[Fact]
	public async Task ReadAssemblyAsyncWithSamePathReturnsCachedResult()
	{
		// Arrange
		var assemblyPath = "test.dll";
		var expected = new AssemblyInfo("test") { Version = "1.0.0.0", Hash = "ABC" };
		analyzer.AnalyzeAssembly(assemblyPath, "new").Returns(expected);

		// Act
		var first = await assemblyReader.ReadAssemblyAsync(assemblyPath, "new", CancellationToken.None);
		var second = await assemblyReader.ReadAssemblyAsync(assemblyPath, "new", CancellationToken.None);

		// Assert
		Assert.Same(expected, first);
		Assert.Same(expected, second);
		analyzer.Received(1).AnalyzeAssembly(assemblyPath, "new");
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("   ")]
	public async Task ReadAssemblyAsyncRejectsInvalidPublisherPrefixBeforeAnalyzing(string? prefix)
	{
		var ex = await Assert.ThrowsAsync<AnalysisException>(() => assemblyReader.ReadAssemblyAsync("test.dll", prefix!, CancellationToken.None));

		Assert.Contains("Publisher prefix", ex.Message);
		analyzer.DidNotReceive().AnalyzeAssembly(Arg.Any<string>(), Arg.Any<string>());
	}

	[Fact]
	public async Task ReadAssemblyAsyncDoesNotCacheFailedAnalysis()
	{
		var expected = new AssemblyInfo("test") { Version = "1.0.0.0", Hash = "ABC" };
		var attempts = 0;
		analyzer.AnalyzeAssembly("test.dll", "new").Returns(_ =>
		{
			if (++attempts == 1)
				throw new AnalysisException("Transient analysis failure");
			return expected;
		});

		await Assert.ThrowsAsync<AnalysisException>(() => assemblyReader.ReadAssemblyAsync("test.dll", "new", CancellationToken.None));
		var result = await assemblyReader.ReadAssemblyAsync("test.dll", "new", CancellationToken.None);
		var cached = await assemblyReader.ReadAssemblyAsync("test.dll", "new", CancellationToken.None);

		Assert.Same(expected, result);
		Assert.Same(expected, cached);
		analyzer.Received(2).AnalyzeAssembly("test.dll", "new");
	}

	[Fact]
	public async Task ReadAssemblyAsyncCachesEachAssemblyPathSeparately()
	{
		var first = new AssemblyInfo("first") { Version = "1.0.0.0", Hash = "ABC" };
		var second = new AssemblyInfo("second") { Version = "2.0.0.0", Hash = "DEF" };
		analyzer.AnalyzeAssembly("first.dll", "new").Returns(first);
		analyzer.AnalyzeAssembly("second.dll", "new").Returns(second);

		Assert.Same(first, await assemblyReader.ReadAssemblyAsync("first.dll", "new", CancellationToken.None));
		Assert.Same(second, await assemblyReader.ReadAssemblyAsync("second.dll", "new", CancellationToken.None));
		Assert.Same(first, await assemblyReader.ReadAssemblyAsync("first.dll", "new", CancellationToken.None));
		Assert.Same(second, await assemblyReader.ReadAssemblyAsync("second.dll", "new", CancellationToken.None));
		analyzer.Received(1).AnalyzeAssembly("first.dll", "new");
		analyzer.Received(1).AnalyzeAssembly("second.dll", "new");
	}

	[Fact]
	public async Task ReadAssemblyAsyncStopsWaitingWhenCancelled()
	{
		// Arrange - an analysis that has started and cannot be interrupted
		using var analysisStarted = new ManualResetEventSlim(false);
		using var releaseAnalysis = new ManualResetEventSlim(false);
		analyzer.AnalyzeAssembly("slow.dll", "new").Returns(_ =>
		{
			analysisStarted.Set();
			releaseAnalysis.Wait(TimeSpan.FromSeconds(30));
			return new AssemblyInfo("slow") { Version = "1.0.0.0", Hash = "ABC" };
		});

		using var cts = new CancellationTokenSource();
		var read = assemblyReader.ReadAssemblyAsync("slow.dll", "new", cts.Token);
		Assert.True(analysisStarted.Wait(TimeSpan.FromSeconds(10)), "Analysis never started");

		// Act
		await cts.CancelAsync();

		// Assert - the caller stops waiting even though the analysis is still running
		await Assert.ThrowsAnyAsync<OperationCanceledException>(() => read);

		releaseAnalysis.Set();
	}

	[Theory]
	[InlineData("1-DAXIF")]
	[InlineData("2-Hybrid")]
	[InlineData("3-XrmPluginCore")]
	[InlineData("4-Full-DAXIF")]
	[Trait("Category", "AssemblyAnalyzer")]
	public void ReadAssemblyAsyncCanReadAssembly(string sampleFolder)
	{
		// Arange
		var assemblyPath = SamplePath(sampleFolder);

		// Act
		var assemblyInfo = CreateAnalyzer().AnalyzeAssembly(assemblyPath, "new");

		// Assert
		Assert.NotNull(assemblyInfo);
		Assert.Equal("SamplePlugins", assemblyInfo.Name);
		Assert.Equal(Guid.Empty, assemblyInfo.Id);
		Assert.Equal("1.0.0.0", assemblyInfo.Version);
		Assert.Equal(Path.GetFullPath(assemblyPath), assemblyInfo.DllPath);
		Assert.NotEmpty(assemblyInfo.Plugins);
		Assert.NotEmpty(assemblyInfo.CustomApis);
		assemblyInfo.Plugins.ForEach(plugin =>
		{
			Assert.NotNull(plugin);
			Assert.NotEmpty(plugin.Name);
			Assert.Equal(Guid.Empty, plugin.Id);
			Assert.NotEmpty(plugin.PluginSteps);
			plugin.PluginSteps.ForEach(step => Assert.NotEmpty(step.Name));
		});

		assemblyInfo.CustomApis.ForEach(customApi =>
		{
			Assert.NotNull(customApi);
			Assert.NotEmpty(customApi.Name);
			Assert.NotEmpty(customApi.DisplayName);
			Assert.StartsWith("new_", customApi.UniqueName);
			Assert.Equal(Guid.Empty, customApi.Id);
		});
	}

	[Theory]
	[InlineData("1-DAXIF")]
	[InlineData("2-Hybrid")]
	[InlineData("3-XrmPluginCore")]
	[InlineData("4-Full-DAXIF")]
	[Trait("Category", "AssemblyAnalyzer")]
	public void AnalyzingAnAssemblyUnloadsItsLoadContext(string sampleFolder)
	{
		// Arrange
		var assemblyPath = Path.GetFullPath(SamplePath(sampleFolder));
		var bytes = File.ReadAllBytes(assemblyPath);
		var pluginAnalyzer = new CorePluginAnalyzer();
		var daxifAnalyzer = new DAXIFPluginAnalyzer();

		// Act - mirrors what AssemblyAnalyzer does, including instantiating the plugin types
		var result = IsolatedAssemblyLoader.Run(assemblyPath, bytes, assembly =>
		{
			var types = assembly.GetLoadableTypes();
			return daxifAnalyzer.AnalyzeTypes(types, "new").Count + pluginAnalyzer.AnalyzeTypes(types, "new").Count;
		});

		// Assert
		Assert.True(result.Value > 0, "Expected the sample assembly to contain plugins");
		Assert.True(result.Unloaded, "The plugin load context was still referenced after analysis");
	}

	[Fact]
	[Trait("Category", "AssemblyAnalyzer")]
	public void AnalyzingAnAssemblyDoesNotLockTheFile()
	{
		// Arrange
		var assemblyPath = Path.GetFullPath(SamplePath("1-DAXIF"));

		// Act
		CreateAnalyzer().AnalyzeAssembly(assemblyPath, "new");

		// Assert - a rebuild must be able to overwrite the DLL while XrmSync is running
		using var stream = File.Open(assemblyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
		Assert.True(stream.CanWrite);
	}

	[Theory]
	[InlineData("2-Hybrid")]
	[InlineData("3-XrmPluginCore")]
	[InlineData("4-Full-DAXIF")]
	[Trait("Category", "AssemblyAnalyzer")]
	public void AnalyzedRegistrationsMatchCommittedBaseline(string sampleFolder)
	{
		// Reuse the reviewed baseline from Test-Samples.ps1 rather than generating
		// expectations from the analyzer itself or merely comparing frameworks.
		var baselinePath = Path.Combine(AppContext.BaseDirectory, "baseline-2-Hybrid.json");
		var expected = JsonNode.Parse(File.ReadAllText(baselinePath));
		var result = CreateAnalyzer().AnalyzeAssembly(SamplePath(sampleFolder), "new");
		var actual = JsonSerializer.SerializeToNode(new { result.Plugins, result.CustomApis });

		Assert.True(JsonNode.DeepEquals(expected, actual),
			$"Analyzer output for {sampleFolder} differs from the committed baseline.\nExpected: {expected}\nActual: {actual}");
	}

	private static string SamplePath(string sampleFolder)
	{
#if DEBUG
		return $"../../../../Samples/{sampleFolder}/bin/Debug/net462/SamplePlugins.dll";
#else
		return $"../../../../Samples/{sampleFolder}/bin/Release/net462/SamplePlugins.dll";
#endif
	}
}
