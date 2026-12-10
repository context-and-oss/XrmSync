using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using XrmPluginCore;
using XrmSync.Analyzer;
using XrmSync.Analyzer.Analyzers;
using XrmSync.Analyzer.Analyzers.XrmPluginCore;
using XrmSync.Analyzer.Extensions;
using XrmSync.Analyzer.Reader;
using XrmSync.Model.Plugin;

namespace Tests.Plugins;

[Trait("Category", "AssemblyAnalyzer")]
public sealed class PluginLoadContextTests : IDisposable
{
	private const string IndependentType = "XrmSync.TestFixtures.IndependentPlugin";
	private const string DependentType = "XrmSync.TestFixtures.DependentPlugin";
	private const string LeakingType = "XrmSync.TestFixtures.LeakingPlugin";
	private const string DependencyName = "XrmSync.TestDependency";
	private readonly string folder = Path.Combine(Path.GetTempPath(), "XrmSyncLoaderTests", Guid.NewGuid().ToString("N"));
	private string PluginPath => Path.Combine(folder, "XrmSync.PluginFixture.dll");
	private string DependencyPath => Path.Combine(folder, DependencyName + ".dll");

	public PluginLoadContextTests()
	{
		Directory.CreateDirectory(folder);
		foreach (var name in new[] { "XrmSync.PluginFixture.dll", "XrmSync.TestDependency.dll", "XrmSync.EmptyFixture.dll" })
			File.Copy(Path.Combine(AppContext.BaseDirectory, "Fixtures", name), Path.Combine(folder, name));
	}

	[Fact]
	public void AnalyzerRejectsRealTypeFreeAssemblyBeforeCallingAnalyzers()
	{
		var pluginAnalyzer = Substitute.For<IAnalyzer<PluginDefinition>>();
		var analyzer = new AssemblyAnalyzer(NullLogger<AssemblyAnalyzer>.Instance, [pluginAnalyzer], []);
		var emptyPath = Path.Combine(folder, "XrmSync.EmptyFixture.dll");
		var types = IsolatedAssemblyLoader.Run(emptyPath, File.ReadAllBytes(emptyPath), a => a.GetTypes().Length);
		Assert.Equal(0, types.Value); // Verify that this fixture really is type-free.
		Assert.True(types.Unloaded);

		var ex = Assert.Throws<AnalysisException>(() => analyzer.AnalyzeAssembly(emptyPath, "new"));

		Assert.Contains("No types found in the assembly", ex.Message);
		pluginAnalyzer.DidNotReceive().AnalyzeTypes(Arg.Any<IEnumerable<Type>>(), Arg.Any<string>());
	}

	[Fact]
	public void LoaderResolvesPrivateDependencyBesidePluginWithoutLoadingItIntoHost()
	{
		Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == DependencyName);

		var result = IsolatedAssemblyLoader.Run(PluginPath, File.ReadAllBytes(PluginPath), assembly =>
		{
			var dependency = assembly.GetType(DependentType, throwOnError: true)!.BaseType!.Assembly;
			Assert.Equal(AssemblyLoadContext.GetLoadContext(assembly), AssemblyLoadContext.GetLoadContext(dependency));
			Assert.Equal("", dependency.Location); // Loaded from bytes, not a locked path.
			using var stream = File.Open(DependencyPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
			Assert.True(stream.CanWrite);
			return dependency.GetName().Name;
		});

		Assert.Equal(DependencyName, result.Value);
		Assert.True(result.Unloaded);
		Assert.DoesNotContain(AssemblyLoadContext.Default.Assemblies, a => a.GetName().Name == DependencyName);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void AnalyzerRetainsIndependentPluginWhenPrivateDependencyIsMissingOrCorrupt(bool corrupt)
	{
		if (corrupt)
			File.WriteAllText(DependencyPath, "This is not a managed DLL.");
		else
			File.Delete(DependencyPath);

		var probe = IsolatedAssemblyLoader.Run(PluginPath, File.ReadAllBytes(PluginPath), assembly =>
		{
			var failure = Assert.Throws<ReflectionTypeLoadException>(() => assembly.GetTypes());
			Assert.NotEmpty(failure.LoaderExceptions);
			Assert.Contains(failure.LoaderExceptions, e => e is FileNotFoundException or BadImageFormatException);
			return assembly.GetLoadableTypes().Select(t => t.FullName).ToArray();
		});
		Assert.Contains(IndependentType, probe.Value);
		Assert.DoesNotContain(DependentType, probe.Value);
		Assert.True(probe.Unloaded);

		var analyzer = new AssemblyAnalyzer(NullLogger<AssemblyAnalyzer>.Instance, [new CorePluginAnalyzer()], []);
		var result = analyzer.AnalyzeAssembly(PluginPath, "new");

		var plugin = Assert.Single(result.Plugins);
		Assert.Equal(IndependentType, plugin.Name);
		Assert.NotEmpty(plugin.PluginSteps);
		Assert.NotEmpty(plugin.PluginSteps[0].PluginImages);
	}

	[Fact]
	public void LoaderPrefersHostContractsEvenWhenNeighboringCopyIsCorrupt()
	{
		var contractName = typeof(IPluginDefinition).Assembly.GetName().Name!;
		File.WriteAllText(Path.Combine(folder, contractName + ".dll"), "Corrupt local contract copy");

		var result = IsolatedAssemblyLoader.Run(PluginPath, File.ReadAllBytes(PluginPath), assembly =>
		{
			var plugin = assembly.GetType(IndependentType, throwOnError: true)!;
			var contract = plugin.GetInterfaces().Single(t => t.FullName == typeof(IPluginDefinition).FullName);
			return ReferenceEquals(typeof(IPluginDefinition).Assembly, contract.Assembly);
		});

		Assert.True(result.Value);
		Assert.True(result.Unloaded);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public void LoaderFallsBackToNeighborAfterHostResolutionFails(bool badImage)
	{
		var attempts = 0;
		ResolveEventHandler failHostResolution = (_, args) =>
		{
			if (new AssemblyName(args.Name).Name != DependencyName)
				return null;
			attempts++;
			if (badImage)
				throw new BadImageFormatException("Simulated corrupt host candidate");
			throw new FileLoadException("Simulated unusable host candidate");
		};
		AppDomain.CurrentDomain.AssemblyResolve += failHostResolution;
		try
		{
			var result = IsolatedAssemblyLoader.Run(PluginPath, File.ReadAllBytes(PluginPath), assembly =>
				assembly.GetType(DependentType, throwOnError: true)!.BaseType!.Assembly.GetName().Name);

			Assert.True(attempts > 0, "The default-context failure path was not exercised.");
			Assert.Equal(DependencyName, result.Value);
			Assert.True(result.Unloaded);
		}
		finally
		{
			AppDomain.CurrentDomain.AssemblyResolve -= failHostResolution;
		}
	}

	[Fact]
	public void LoaderUnloadsContextAndPreservesExceptionWhenCallbackThrows()
	{
		var reference = RunThrowingCallback(PluginPath);

		Assert.True(WaitForCollection(reference), "The failed analysis left its context alive.");
	}

	[Fact]
	public void AnalyzerDoesNotWarnWhenFixtureContextUnloads()
	{
		var logger = new RecordingLogger();
		var analyzer = new AssemblyAnalyzer(logger, [new CorePluginAnalyzer()], []);

		var result = analyzer.AnalyzeAssembly(PluginPath, "new");

		Assert.Equal(2, result.Plugins.Count);
		Assert.Empty(logger.Messages.Where(m => m.Level >= LogLevel.Warning));
	}

	[Fact]
	public void AnalyzerWarnsButReturnsRegistrationsWhenPluginRetainsContext()
	{
		var logger = new RecordingLogger();
		var pluginAnalyzer = new LeakingAnalyzer();
		var analyzer = new AssemblyAnalyzer(logger, [pluginAnalyzer], []);
		try
		{
			var result = analyzer.AnalyzeAssembly(PluginPath, "new");

			Assert.Equal(LeakingType, Assert.Single(result.Plugins).Name);
			Assert.Single(result.Plugins[0].PluginSteps);
			Assert.Single(result.Plugins[0].PluginSteps[0].PluginImages);
			var warning = Assert.Single(logger.Messages.Where(m => m.Level == LogLevel.Warning));
			Assert.Contains("could not be unloaded", warning.Message);
			Assert.Contains("XrmSync.PluginFixture", warning.Message);
			Assert.True(pluginAnalyzer.ContextReference!.IsAlive);
		}
		finally
		{
			// Always remove the fixture's host event, even when an assertion fails.
			ReleasePlugin(pluginAnalyzer.PluginReference);
		}
		Assert.True(WaitForCollection(pluginAnalyzer.ContextReference!), "Fixture cleanup did not release its context.");
	}

	public void Dispose() => Directory.Delete(folder, recursive: true);

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static WeakReference RunThrowingCallback(string path)
	{
		WeakReference? reference = null;
		var unloading = false;
		var expected = new InvalidOperationException("Callback failed");
		var actual = Assert.Throws<InvalidOperationException>(() => IsolatedAssemblyLoader.Run<int>(path, File.ReadAllBytes(path), assembly =>
		{
			var context = AssemblyLoadContext.GetLoadContext(assembly)!;
			reference = new WeakReference(context);
			context.Unloading += _ => unloading = true;
			// Fail after resolving and instantiating a dependency-backed plugin, not merely
			// before any plugin code or private dependency has been loaded.
			var type = assembly.GetType(DependentType, throwOnError: true)!;
			var instance = Activator.CreateInstance(type)!;
			Assert.NotNull(type.GetMethod("GetRegistrations")!.Invoke(instance, null));
			throw expected;
		}));
		Assert.Same(expected, actual);
		Assert.True(unloading, "Unload was not requested after the callback failed.");
		return reference!;
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static void ReleasePlugin(WeakReference? reference)
	{
		if (reference?.Target is Type type)
			type.GetMethod("Release")!.Invoke(null, null);
	}

	[MethodImpl(MethodImplOptions.NoInlining)]
	private static bool WaitForCollection(WeakReference reference)
	{
		for (var attempt = 0; attempt < 20 && reference.IsAlive; attempt++)
		{
			GC.Collect();
			GC.WaitForPendingFinalizers();
		}
		return !reference.IsAlive;
	}

	private sealed class LeakingAnalyzer : IAnalyzer<PluginDefinition>
	{
		public WeakReference? PluginReference { get; private set; }
		public WeakReference? ContextReference { get; private set; }

		[MethodImpl(MethodImplOptions.NoInlining)]
		public List<PluginDefinition> AnalyzeTypes(IEnumerable<Type> types, string prefix)
		{
			var plugin = types.Single(t => t.FullName == LeakingType);
			PluginReference = new WeakReference(plugin);
			ContextReference = new WeakReference(AssemblyLoadContext.GetLoadContext(plugin.Assembly)!);
			plugin.GetProperty("Enabled")!.SetValue(null, true);
			return new CorePluginAnalyzer().AnalyzeTypes([plugin], prefix);
		}
	}

	private sealed class RecordingLogger : ILogger<AssemblyAnalyzer>
	{
		public List<(LogLevel Level, string Message)> Messages { get; } = [];
		public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
		public bool IsEnabled(LogLevel logLevel) => true;
		public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
			Messages.Add((logLevel, formatter(state, exception)));
	}
}
