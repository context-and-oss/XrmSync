using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.Xrm.Sdk;
using Microsoft.Xrm.Sdk.Query;
using NSubstitute;
using Tests.Integration.Infrastructure;
using XrmSync.Analyzer.Reader;
using XrmSync.Dataverse.Interfaces;
using XrmSync.Model.Plugin;
using XrmSync.SyncService;
using XrmSync.SyncService.Extensions;

namespace Tests.Integration;

public sealed class PluginSyncLifecycleTests : TestBase
{
	[Fact]
	public async Task UnchangedRegistrationsAlignIdsAndPerformNoWritesAcrossFreshSyncs()
	{
		const string solutionName = "UnchangedPluginSync";
		var (solutionId, prefix) = Producer.ProduceSolution(solutionName, "reg");
		var path = Path.Combine(AppContext.BaseDirectory, "Fixtures", "XrmSync.PluginFixture.dll");
		var trackedService = TrackService();
		using var seedProvider = BuildSyncProvider(path, solutionName, trackedService);
		// Use the real local reader and analyzers, not a constructed or mocked assembly tree.
		var source = await seedProvider.GetRequiredService<ILocalReader>().ReadAssemblyAsync(path, prefix, CancellationToken.None);
		Assert.Equal(2, source.Plugins.Count);
		Assert.All(source.Plugins, p => Assert.Single(p.PluginSteps));
		Assert.All(source.Plugins.SelectMany(p => p.PluginSteps), s => Assert.Single(s.PluginImages));
		var assemblyId = Producer.ProducePluginAssembly(source.Name, source.Version, source.Hash);
		Producer.ProduceSolutionComponent(solutionId, assemblyId, 91);
		var messageId = Producer.ProduceSdkMessage("Update");
		var filterId = Producer.ProduceSdkMessageFilter(messageId, "account");
		var typeIds = new Dictionary<string, Guid>();
		var stepIds = new Dictionary<string, Guid>();
		var imageIds = new Dictionary<(string Step, string Image), Guid>();
		foreach (var plugin in source.Plugins)
		{
			var typeId = Producer.ProducePluginType(assemblyId, plugin.Name);
			typeIds.Add(plugin.Name, typeId);
			Producer.ProduceSolutionComponent(solutionId, typeId, 90);
			foreach (var step in plugin.PluginSteps)
			{
				var stepId = Producer.ProducePluginStep(typeId, messageId, filterId, step.Name,
					(int)step.ExecutionStage, (int)step.ExecutionMode, step.ExecutionOrder, step.FilteredAttributes);
				stepIds.Add(step.Name, stepId);
				Producer.ProduceSolutionComponent(solutionId, stepId, 92);
				foreach (var image in step.PluginImages)
					imageIds.Add((step.Name, image.Name), Producer.ProducePluginStepImage(
						stepId, image.Name, (int)image.ImageType, image.Attributes, image.EntityAlias));
			}
		}

		// Repeat with entirely fresh DI/local-reader instances. IDs must be read and aligned,
		// not accidentally carried forward by the local-reader cache from a previous sync.
		for (var pass = 0; pass < 2; pass++)
		{
			using var provider = BuildSyncProvider(path, solutionName, trackedService);
			var local = await provider.GetRequiredService<ILocalReader>().ReadAssemblyAsync(path, prefix, CancellationToken.None);
			Assert.All(local.Plugins, p => Assert.Equal(Guid.Empty, p.Id));
			Assert.All(local.Plugins.SelectMany(p => p.PluginSteps), s => Assert.Equal(Guid.Empty, s.Id));
			Assert.All(local.Plugins.SelectMany(p => p.PluginSteps).SelectMany(s => s.PluginImages), i => Assert.Equal(Guid.Empty, i.Id));
			trackedService.ClearReceivedCalls();

			await provider.GetRequiredService<ISyncService>().Sync(CancellationToken.None);

			foreach (var plugin in local.Plugins)
			{
				Assert.Equal(typeIds[plugin.Name], plugin.Id);
				foreach (var step in plugin.PluginSteps)
				{
					Assert.Equal(stepIds[step.Name], step.Id);
					foreach (var image in step.PluginImages)
						Assert.Equal(imageIds[(step.Name, image.Name)], image.Id);
				}
			}
			AssertNoWrites(trackedService);
			// Real readers/writers ran against XrmMockup; verify persisted registrations as well.
			var reader = provider.GetRequiredService<IPluginReader>();
			var remoteTypes = reader.GetPluginTypes(assemblyId);
			Assert.Equal(typeIds.Values.Order(), remoteTypes.Select(p => p.Id).Order());
			var remoteSteps = reader.GetPluginSteps(remoteTypes, solutionId);
			Assert.Equal(stepIds.Values.Order(), remoteSteps.Select(s => s.Entity.Id).Order());
			Assert.Equal(imageIds.Values.Order(), remoteSteps.SelectMany(s => s.Entity.PluginImages).Select(i => i.Id).Order());
		}
	}

	private static ServiceProvider BuildSyncProvider(string path, string solution, IOrganizationService service)
	{
		var services = new ServiceCollection();
		services.AddLogging();
		services.AddSingleton(Options.Create(new ExecutionContext(null, false, null, null, null)));
		services.AddSingleton(Options.Create(new PluginSyncCommandOptions(path, solution)));
		services.AddPluginSyncService();
		// Override only the external transport. Readers, validators, difference calculation,
		// ID alignment, local analysis, and writers all use their production registrations.
		services.AddSingleton<IOrganizationServiceProvider>(new MockOrganizationServiceProvider(service));
		return services.BuildServiceProvider();
	}

	private IOrganizationService TrackService()
	{
		var tracked = Substitute.For<IOrganizationService>();
		tracked.RetrieveMultiple(Arg.Any<QueryBase>()).Returns(c => Service.RetrieveMultiple(c.Arg<QueryBase>()));
		tracked.Retrieve(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<ColumnSet>())
			.Returns(c => Service.Retrieve(c.Arg<string>(), c.Arg<Guid>(), c.Arg<ColumnSet>()));
		tracked.Execute(Arg.Any<OrganizationRequest>()).Returns(c => Service.Execute(c.Arg<OrganizationRequest>()));
		tracked.Create(Arg.Any<Entity>()).Returns(c => Service.Create(c.Arg<Entity>()));
		tracked.When(s => s.Update(Arg.Any<Entity>())).Do(c => Service.Update(c.Arg<Entity>()));
		tracked.When(s => s.Delete(Arg.Any<string>(), Arg.Any<Guid>())).Do(c => Service.Delete(c.Arg<string>(), c.Arg<Guid>()));
		return tracked;
	}

	private static void AssertNoWrites(IOrganizationService tracked)
	{
		tracked.DidNotReceive().Create(Arg.Any<Entity>());
		tracked.DidNotReceive().Update(Arg.Any<Entity>());
		tracked.DidNotReceive().Delete(Arg.Any<string>(), Arg.Any<Guid>());
		tracked.DidNotReceive().Associate(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Relationship>(), Arg.Any<EntityReferenceCollection>());
		tracked.DidNotReceive().Disassociate(Arg.Any<string>(), Arg.Any<Guid>(), Arg.Any<Relationship>(), Arg.Any<EntityReferenceCollection>());
		foreach (var call in tracked.ReceivedCalls().Where(c => c.GetMethodInfo().Name == nameof(IOrganizationService.Execute)))
		{
			var request = Assert.IsAssignableFrom<OrganizationRequest>(call.GetArguments()[0]);
			Assert.True(request.RequestName.StartsWith("Retrieve", StringComparison.Ordinal),
				$"Unchanged sync issued a non-read request: {request.RequestName}");
		}
	}
}
