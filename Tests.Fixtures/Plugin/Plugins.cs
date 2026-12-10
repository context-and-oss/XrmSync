using System.Reflection;
using XrmPluginCore;
using XrmPluginCore.Enums;
using XrmPluginCore.Interfaces.Plugin;
using XrmSync.TestDependency;

namespace XrmSync.TestFixtures;

public class IndependentPlugin : IPluginDefinition
{
	public IEnumerable<IPluginStepConfig> GetRegistrations() => [new FixtureStep()];
}

// Resolving this type requires a DLL that is intentionally absent from the host's deps.json.
public class DependentPlugin : DependencyBase, IPluginDefinition
{
	public IEnumerable<IPluginStepConfig> GetRegistrations() => [new FixtureStep()];
}

public class LeakingPlugin : IPluginDefinition
{
	private static LeakingPlugin? retained;
	public static bool Enabled { get; set; }

	public IEnumerable<IPluginStepConfig> GetRegistrations()
	{
		if (!Enabled)
			return [];
		retained = this;
		// A host event holds the plugin instance (and hence the collectible context) alive.
		AppDomain.CurrentDomain.AssemblyResolve += Resolve;
		return [new FixtureStep()];
	}

	private Assembly? Resolve(object? sender, ResolveEventArgs args) => null;

	public static void Release()
	{
		if (retained != null)
			AppDomain.CurrentDomain.AssemblyResolve -= retained.Resolve;
		retained = null;
		Enabled = false;
	}
}

public class FixtureStep : IPluginStepConfig
{
	public string EntityLogicalName => "account";
	public string Name => "Ignored fixture name";
	public string EventOperation => "Update";
	public ExecutionStage ExecutionStage => ExecutionStage.PreOperation;
	public ExecutionMode ExecutionMode => ExecutionMode.Synchronous;
	public int ExecutionOrder => 3;
	public Deployment Deployment => Deployment.ServerOnly;
	public string FilteredAttributes => "name";
	public Guid? ImpersonatingUserId => null;
	public bool AsyncAutoDelete => false;
	public IEnumerable<IImageSpecification> ImageSpecifications => [new FixtureImage()];
}

public class FixtureImage : IImageSpecification
{
	public string Attributes => "name,telephone1";
	public string EntityAlias => "pre";
	public string ImageName => "Before";
	public ImageType ImageType => ImageType.PreImage;
}
