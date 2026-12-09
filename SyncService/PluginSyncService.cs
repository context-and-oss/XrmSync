using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using System.Runtime.CompilerServices;
using XrmSync.Analyzer;
using XrmSync.Analyzer.Reader;
using XrmSync.Dataverse.Interfaces;
using XrmSync.Model;
using XrmSync.Model.CustomApi;
using XrmSync.Model.Exceptions;
using XrmSync.Model.Plugin;
using XrmSync.SyncService.Difference;
using XrmSync.SyncService.Exceptions;
using XrmSync.SyncService.Validation;

[assembly: InternalsVisibleTo("Tests")]
[assembly: InternalsVisibleTo("DynamicProxyGenAssembly2")]
namespace XrmSync.SyncService;

internal class PluginSyncService(
	IPluginAssemblyReader pluginAssemblyReader,
	IPluginAssemblyWriter pluginAssemblyWriter,
	IPluginReader pluginReader,
	IPluginWriter pluginWriter,
	IValidator<PluginDefinition> pluginValidator,
	IValidator<CustomApiDefinition> customApiValidator,
	ICustomApiReader customApiReader,
	ICustomApiWriter customApiWriter,
	ILocalReader assemblyReader,
	ISolutionReader solutionReader,
	IManagedIdentityReader managedIdentityReader,
	IManagedIdentityReconciler managedIdentityService,
	IDifferenceCalculator differenceUtility,
	IDescription description,
	IOptions<PluginSyncCommandOptions> configuration, ILogger<PluginSyncService> log) : ISyncService
{
	private record SyncData(Guid SolutionId, AssemblyInfo LocalAssembly, AssemblyInfo? CrmAssembly);

	private readonly PluginSyncCommandOptions options = configuration.Value;

	public async Task Sync(CancellationToken cancellationToken)
	{
		log.LogInformation("Comparing plugins registered in Dataverse versus those found in your local code");

		// Read the data from the local assembly and from Dataverse
		var (solutionId, localAssembly, crmAssembly) = await ReadData(cancellationToken);

		// Ensure custom API backing types are in the Plugins pipeline so they get aligned and created
		IncludeCustomApiPluginTypes(localAssembly);

		// Align the local and remote info, matching IDs
		AlignPluginsIds(localAssembly, crmAssembly);
		AlignCustomApiIds(localAssembly, crmAssembly);

		// Calculate the differences
		var differences = differenceUtility.CalculateDifferences(localAssembly, crmAssembly);

		// Delete
		DoDeletes(differences);

		// Update the actual assembly file in Dataverse
		crmAssembly = UpsertAssembly(localAssembly, crmAssembly);

		// Ensure the managed identity, if configured. Runs regardless of whether the assembly
		// binary changed, since the identity configuration can drift independently.
		EnsureManagedIdentity(solutionId, crmAssembly);

		// Update
		DoUpdates(differences);

		// Create
		DoCreates(differences, crmAssembly);

		// Done
		log.LogInformation("Plugin synchronization was completed successfully");
	}

	internal static void IncludeCustomApiPluginTypes(AssemblyInfo localAssembly)
	{
		var existingPluginNames = new HashSet<string>(localAssembly.Plugins.Select(p => p.Name));
		foreach (var api in localAssembly.CustomApis)
		{
			if (!existingPluginNames.Contains(api.PluginType.Name))
			{
				localAssembly.Plugins.Add(new PluginDefinition(api.PluginType.Name) { PluginSteps = [] });
				existingPluginNames.Add(api.PluginType.Name);
			}
		}
	}

	private void AlignPluginsIds(AssemblyInfo localAssembly, AssemblyInfo? crmAssembly)
	{
		crmAssembly?.Plugins.ForEach(crmPlugin =>
		{
			var localPlugin = localAssembly.Plugins.SingleOrDefault(x => x.Name == crmPlugin.Name);
			if (localPlugin is null)
			{
				log.LogTrace("Local plugin \"{plugin}\" not found, skipping ID alignment", crmPlugin.Name);
				return;
			}

			localPlugin.Id = crmPlugin.Id;

			// Transfer IDs for images
			crmPlugin.PluginSteps.ForEach(crmStep =>
			{
				var localStep = localPlugin.PluginSteps.SingleOrDefault(x => x.Name == crmStep.Name);
				if (localStep is null)
				{
					log.LogTrace("Local step \"{step}\" for plugin \"{plugin}\" not found, skipping ID alignment", crmStep.Name, crmPlugin.Name);
					return;
				}

				localStep.Id = crmStep.Id;

				crmStep.PluginImages.ForEach(crmImage =>
				{
					var localImage = localStep.PluginImages.SingleOrDefault(x => x.Name == crmImage.Name);
					if (localImage is null)
					{
						log.LogTrace("Local image \"{image}\" for step \"{step}\" in plugin \"{plugin}\" not found, skipping ID alignment", crmImage.Name, crmStep.Name, crmPlugin.Name);
						return;
					}

					localImage.Id = crmImage.Id;
				});
			});
		});
	}

	private static void AlignCustomApiIds(AssemblyInfo localAssembly, AssemblyInfo? crmAssembly)
	{
		crmAssembly?.CustomApis.ForEach(crmCustomApi =>
		{
			var localCustomApi = localAssembly.CustomApis.SingleOrDefault(x => x.Name == crmCustomApi.Name);
			if (localCustomApi is null)
				return;

			localCustomApi.Id = crmCustomApi.Id;
			localCustomApi.PluginType = localCustomApi.PluginType with { Id = crmCustomApi.PluginType.Id };

			// Transfer IDs for request parameters
			crmCustomApi.RequestParameters.ForEach(crmParameter =>
			{
				var localParameter = localCustomApi.RequestParameters.SingleOrDefault(x => x.Name == crmParameter.Name);
				if (localParameter is null)
					return;

				localParameter.Id = crmParameter.Id;
			});

			// Transfer IDs for response properties
			crmCustomApi.ResponseProperties.ForEach(crmProperty =>
			{
				var localProperty = localCustomApi.ResponseProperties.SingleOrDefault(x => x.Name == crmProperty.Name);
				if (localProperty is null)
					return;

				localProperty.Id = crmProperty.Id;
			});
		});
	}

	private async Task<SyncData> ReadData(CancellationToken cancellationToken)
	{
		log.LogInformation("Reading solution information for solution \"{solutionName}\"", options.SolutionName);
		var (solutionId, solutionPrefix) = solutionReader.RetrieveSolution(options.SolutionName);

		var localAssembly = await ReadLocalAssembly(solutionPrefix, cancellationToken);

		ValidateAssemblyOrThrow(localAssembly);

		var crmAssembly = ReadDataverseAssembly(solutionId, localAssembly);

		return new SyncData(solutionId, localAssembly, crmAssembly);
	}

	private async Task<AssemblyInfo> ReadLocalAssembly(string solutionPrefix, CancellationToken cancellationToken)
	{
		try
		{
			log.LogInformation("Loading local assembly and its plugins");
			var localAssembly = await assemblyReader.ReadAssemblyAsync(options.AssemblyPath, solutionPrefix, cancellationToken);
			log.LogInformation("Identified {pluginCount} plugins and {customApiCount} custom apis locally", localAssembly.Plugins.Count, localAssembly.CustomApis.Count);

			return localAssembly;
		}
		catch (AnalysisException ex)
		{
			throw new XrmSyncException("Failed to analyze local assembly. Ensure the assembly is valid and contains plugins.", ex);
		}
		catch (AggregateException ex)
		{
			throw new XrmSyncException("Failed to read local assembly. Ensure the assembly is valid and contains plugins.", ex);
		}
	}

	private AssemblyInfo? ReadDataverseAssembly(Guid solutionId, AssemblyInfo localAssembly)
	{
		log.LogInformation("Retrieving registered plugins from Dataverse solution \"{solutionName}\"", options.SolutionName);
		var crmAssembly = GetPluginAssembly(solutionId, localAssembly.Name);
		log.LogInformation("Identified {pluginCount} plugins and {customApiCount} custom apis registered in CRM", crmAssembly?.Plugins.Count ?? 0, crmAssembly?.CustomApis.Count ?? 0);
		return crmAssembly;
	}

	private void ValidateAssemblyOrThrow(AssemblyInfo assemblyInfo)
	{
		var pluginException = Validate(pluginValidator, assemblyInfo.Plugins, "plugins");
		var customApiException = Validate(customApiValidator, assemblyInfo.CustomApis, "custom apis");

		if (pluginException == null && customApiException == null)
		{
		}
		else if (pluginException != null && customApiException != null)
		{
			throw new XrmSyncException("Validation failed for the plugins and custom apis in the assembly", new AggregateException([pluginException, customApiException]));
		}
		else if (pluginException != null)
		{
			throw new XrmSyncException("Validation failed for the plugins in the assembly", pluginException);
		}
		else // customApiException != null
		{
			throw new XrmSyncException("Validation failed for the custom apis in the assembly", customApiException);
		}
	}

	private Exception? Validate<T>(IValidator<T> validator, IEnumerable<T> items, string category)
	{
		try
		{
			log.LogInformation("Validating {category} to be registered", category);
			validator.ValidateOrThrow(items);
			log.LogInformation("{category} validated", category);

			return null;
		}
		catch (ValidationException ex)
		{
			log.LogError("Validation failed for the {category} in the assembly:", category);
			log.LogError(" - {Message}", ex.Message);
			return ex;
		}
		catch (AggregateException ex)
		{
			log.LogError("Validation failed for the {category} in the assembly:", category);
			foreach (var inner in ex.InnerExceptions)
			{
				log.LogError(" - {Message}", inner.Message);
			}
			return ex;
		}
	}

	internal AssemblyInfo? GetPluginAssembly(Guid solutionId, string assemblyName)
	{
		var assemblyInfo = pluginAssemblyReader.GetPluginAssembly(solutionId, assemblyName);
		if (assemblyInfo == null)
		{
			log.LogInformation("Assembly {assemblyName} not found in CRM, creating new assembly", assemblyName);
			return null;
		}

		return assemblyInfo with
		{
			Plugins = GetPluginTypes(solutionId, assemblyInfo.Id),
			CustomApis = customApiReader.GetCustomApis(solutionId, assemblyInfo.Id),
		};
	}

	private List<PluginDefinition> GetPluginTypes(Guid solutionId, Guid assemblyId)
	{
		// TODO: Combine these into a single call like CustomAPI
		var pluginDefinitions = pluginReader.GetPluginTypes(assemblyId);
		var pluginSteps = pluginReader.GetPluginSteps(pluginDefinitions, solutionId);
		pluginSteps.ForEach(reference =>
		{
			var (step, plugin) = reference;
			plugin.PluginSteps.Add(step);
		});

		return pluginDefinitions;
	}

	private AssemblyInfo UpsertAssembly(AssemblyInfo localAssembly, AssemblyInfo? remoteAssembly)
	{
		if (remoteAssembly == null)
		{
			log.LogInformation("Creating assembly {assemblyName}", localAssembly.Name);
			remoteAssembly = CreatePluginAssembly(localAssembly);
		}
		else if (new Version(remoteAssembly.Version) < new Version(localAssembly.Version))
		{
			log.LogInformation("Registered assembly version {RemoteVersion} is lower than local assembly version {LocalVersion}, updating",
				remoteAssembly.Version, localAssembly.Version);
			UpdatePluginAssembly(remoteAssembly.Id, localAssembly);
		}
		else if (remoteAssembly.Hash != localAssembly.Hash)
		{
			log.LogInformation("Registered assembly hash does not match local assembly hash, updating");
			UpdatePluginAssembly(remoteAssembly.Id, localAssembly);
		}
		else
		{
			log.LogInformation("Assembly {assemblyName} already exists in CRM with matching version and hash, skipping update", remoteAssembly.Name);
		}

		return remoteAssembly;
	}

	internal void EnsureManagedIdentity(Guid solutionId, AssemblyInfo crmAssembly)
	{
		if (!options.HasManagedIdentity)
			return;

		if (!Guid.TryParse(options.ManagedIdentityClientId, out var clientId))
			throw new XrmSyncException(string.IsNullOrWhiteSpace(options.ManagedIdentityClientId)
				? "Managed identity client ID is required when a tenant ID is supplied."
				: "Managed identity client ID must be a valid GUID.");

		if (!Guid.TryParse(options.ManagedIdentityTenantId, out var tenantId))
			throw new XrmSyncException(string.IsNullOrWhiteSpace(options.ManagedIdentityTenantId)
				? "Managed identity tenant ID is required when a client ID is supplied."
				: "Managed identity tenant ID must be a valid GUID.");

		log.LogInformation("Ensuring managed identity for assembly {assemblyName}", crmAssembly.Name);

		// Resolve the currently linked identity. On a dry-run first sync the assembly does not yet
		// exist in CRM, so the lookup returns null and we treat it as "no identity linked".
		var lookup = managedIdentityReader.GetPluginAssemblyManagedIdentity(solutionId, crmAssembly.Name);
		var currentIdentity = lookup?.ManagedIdentityRef;

		managedIdentityService.Ensure(crmAssembly.Id, currentIdentity, options.SolutionName, clientId, tenantId);
	}

	internal AssemblyInfo CreatePluginAssembly(AssemblyInfo localAssembly)
	{
		if (localAssembly.DllPath is null)
			throw new XrmSyncException("Assembly DLL path is null. Ensure the assembly has been read correctly.");
		var assemblyId = pluginAssemblyWriter.CreatePluginAssembly(localAssembly.Name, localAssembly.DllPath, localAssembly.Hash, localAssembly.Version, description.SyncDescription);
		return localAssembly with
		{
			Id = assemblyId,
			Plugins = [],
			CustomApis = []
		};
	}

	internal void UpdatePluginAssembly(Guid assemblyId, AssemblyInfo localAssembly)
	{
		if (localAssembly.DllPath is null)
			throw new XrmSyncException("Assembly DLL path is null. Ensure the assembly has been read correctly.");
		pluginAssemblyWriter.UpdatePluginAssembly(assemblyId, localAssembly.Name, localAssembly.DllPath, localAssembly.Hash, localAssembly.Version, description.SyncDescription);
	}

	internal void DoCreates(Differences differences, AssemblyInfo dataverseAssembly)
	{
		pluginWriter.CreatePluginTypes(differences.Types.Creates.ConvertAll(c => c.Local), dataverseAssembly.Id, description.SyncDescription);
		pluginWriter.CreatePluginSteps(differences.PluginSteps.Creates.ConvertAll(c => c.Local), description.SyncDescription);
		pluginWriter.CreatePluginImages(differences.PluginImages.Creates.ConvertAll(c => c.Local));

		// Resolve CustomAPI PluginType references from newly created and existing plugin types
		var allPluginTypes = differences.Types.Creates.ConvertAll(c => c.Local)
			.Concat(dataverseAssembly.Plugins)
			.ToDictionary(p => p.Name, p => p.Id);

		foreach (var create in differences.CustomApis.Creates)
		{
			if (create.Local.PluginType.Id == Guid.Empty
				&& allPluginTypes.TryGetValue(create.Local.PluginType.Name, out var resolvedId))
			{
				create.Local.PluginType = create.Local.PluginType with { Id = resolvedId };
			}
		}

		customApiWriter.CreateCustomApis(differences.CustomApis.Creates.ConvertAll(c => c.Local), description.SyncDescription);
		customApiWriter.CreateRequestParameters(differences.RequestParameters.Creates.ConvertAll(c => c.Local));
		customApiWriter.CreateResponseProperties(differences.ResponseProperties.Creates.ConvertAll(c => c.Local));
	}

	internal void DoUpdates(Differences differences)
	{
		pluginWriter.UpdatePluginSteps(differences.PluginSteps.Updates.ConvertAll(c => c.Local.Entity), description.SyncDescription);
		pluginWriter.UpdatePluginImages(differences.PluginImages.Updates.ConvertAll(c => c.Local));
		customApiWriter.UpdateCustomApis(differences.CustomApis.Updates.ConvertAll(c => c.Local), description.SyncDescription);
		customApiWriter.UpdateRequestParameters(differences.RequestParameters.Updates.ConvertAll(c => c.Local.Entity));
		customApiWriter.UpdateResponseProperties(differences.ResponseProperties.Updates.ConvertAll(c => c.Local.Entity));
	}

	internal void DoDeletes(Differences differences)
	{
		// Delete in the correct order: images first, then steps, then custom api components, finally types
		pluginWriter.DeletePluginImages(differences.PluginImages.Deletes.ConvertAll(d => d.Entity));
		pluginWriter.DeletePluginSteps(differences.PluginSteps.Deletes.ConvertAll(d => d.Entity));

		customApiWriter.DeleteCustomApiRequestParameters(differences.RequestParameters.Deletes.ConvertAll(d => d.Entity));
		customApiWriter.DeleteCustomApiResponseProperties(differences.ResponseProperties.Deletes.ConvertAll(d => d.Entity));
		customApiWriter.DeleteCustomApiDefinitions(differences.CustomApis.Deletes);

		pluginWriter.DeletePluginTypes(differences.Types.Deletes);
	}
}
