using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Reflection;
using System.Runtime.CompilerServices;

using XrmSync.Model;
using XrmSync.Analyzer.Extensions;
using XrmSync.Analyzer.Analyzers;
using XrmSync.Analyzer.Reader;
using XrmSync.Model.Plugin;
using XrmSync.Model.CustomApi;

[assembly: InternalsVisibleTo("Tests")]
[assembly: InternalsVisibleTo("DynamicProxyGenAssembly2")]
namespace XrmSync.Analyzer;

internal class AssemblyAnalyzer(
	ILogger<AssemblyAnalyzer> logger,
	IEnumerable<IAnalyzer<PluginDefinition>> pluginAnalyzers,
	IEnumerable<IAnalyzer<CustomApiDefinition>> customApiAnalyzers,
	IOptions<PluginSyncCommandOptions>? pluginSyncOptions = null) : IAssemblyAnalyzer
{
	public AssemblyInfo AnalyzeAssembly(string dllPath, string prefix)
	{
		var dllFullPath = Path.GetFullPath(dllPath);

		if (!File.Exists(dllFullPath))
			throw new AnalysisException($"Assembly not found at {dllFullPath}");
		if (!Path.GetExtension(dllFullPath).Equals(".dll", StringComparison.OrdinalIgnoreCase))
			throw new AnalysisException($"Invalid assembly file type: {Path.GetExtension(dllFullPath)}, expected DLL");

		var dllName = Path.GetFileNameWithoutExtension(dllFullPath);
		var bytes = File.ReadAllBytes(dllFullPath);
		var hash = bytes.Sha1Checksum();

		var result = IsolatedAssemblyLoader.Run(dllFullPath, bytes, assembly => Analyze(assembly, dllName, dllFullPath, hash, prefix));

		if (!result.Unloaded)
		{
			logger.LogWarning(
				"The load context for {AssemblyName} could not be unloaded. Something in the analyzed assembly - a static field, an event subscription or a background thread created while reading its registrations - still references it, so it stays in memory until XrmSync exits. The analysis itself is unaffected.",
				dllName);
		}

		return result.Value;
	}

	private AssemblyInfo Analyze(Assembly assembly, string dllName, string dllFullPath, string hash, string prefix)
	{
		var assemblyVersion = assembly.GetName()?.Version?.ToString() ?? throw new AnalysisException("Could not determine assembly version");

		var types = assembly.GetLoadableTypes();
		if (!types.Any())
			throw new AnalysisException("No types found in the assembly. Ensure the assembly contains valid plugin or custom API types.");

		try
		{
			return new AssemblyInfo(dllName)
			{
				Version = assemblyVersion,
				Hash = hash,
				DllPath = dllFullPath,
				Plugins = [.. AddKeptTypes(pluginAnalyzers.SelectMany(a => a.AnalyzeTypes(types, prefix)).ToList(), types).OrderBy(d => d.Name)],
				CustomApis = [.. customApiAnalyzers.SelectMany(a => a.AnalyzeTypes(types, prefix)).OrderBy(d => d.Name)],
			};
		}
		catch (AggregateException ex)
		{
			var messages = string.Join(Environment.NewLine, ex.InnerExceptions.Select(e => $"  - {e.Message}"));
			throw new AnalysisException($"Assembly analysis failed with {ex.InnerExceptions.Count} error(s):{Environment.NewLine}{messages}", ex);
		}
	}

	/// <summary>
	/// The analyzers only report plugin types that declare steps. Types named in
	/// <see cref="PluginSyncCommandOptions.KeepTypes"/> are added as step-less definitions, so they are
	/// still registered as plugin types — for types whose steps are managed outside XrmSync.
	/// </summary>
	private List<PluginDefinition> AddKeptTypes(List<PluginDefinition> plugins, IEnumerable<Type> types)
	{
		var keepTypes = pluginSyncOptions?.Value.KeepTypes;
		if (keepTypes is not { Count: > 0 })
			return plugins;

		var errors = new List<string>();
		foreach (var name in keepTypes.Where(n => !string.IsNullOrWhiteSpace(n)).Select(n => n.Trim()).Distinct(StringComparer.Ordinal))
		{
			if (plugins.Any(p => p.Name == name))
				continue; // Already registered through its own steps

			var type = types.FirstOrDefault(t => t.FullName == name);
			if (type is null)
				errors.Add($"KeepTypes: type '{name}' was not found in the assembly.");
			else if (type.IsAbstract || !type.IsClass || !type.GetInterfaces().Any(i => i.FullName == "Microsoft.Xrm.Sdk.IPlugin"))
				errors.Add($"KeepTypes: type '{name}' must be a concrete class implementing Microsoft.Xrm.Sdk.IPlugin.");
			else
				plugins.Add(new PluginDefinition(name) { PluginSteps = [] });
		}

		if (errors.Count > 0)
			throw new AnalysisException(string.Join(Environment.NewLine, errors));

		return plugins;
	}
}
