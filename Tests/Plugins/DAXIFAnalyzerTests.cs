using XrmSync.Analyzer.Analyzers.DAXIF;
using XrmSync.Analyzer;
using XrmPluginCore.Enums;

// Type aliases matching the internal aliases used in DAXIFPluginAnalyzer and DAXIFCustomApiAnalyzer
using StepConfig = System.Tuple<string?, int, string?, string?>;
using ExtendedStepConfig = System.Tuple<int, int, string?, int, string?, string?>;
using ImageTuple = System.Tuple<string?, string?, int, string?>;
using MainCustomAPIConfig = System.Tuple<string?, bool, int, int, int, string?>;
using ExtendedCustomAPIConfig = System.Tuple<string?, string?, string?, bool, bool, string?, string?>;
using RequestParameterConfig = System.Tuple<string?, string?, string?, bool, bool, string?, int>;
using ResponsePropertyConfig = System.Tuple<string?, string?, string?, bool, string?, int>;

namespace Tests.Plugins;

public class DAXIFPluginAnalyzerTests
{
	private readonly DAXIFPluginAnalyzer _analyzer = new();

	[Fact]
	public void AnalyzeTypesWithEmptyTypeListReturnsEmpty()
	{
		var result = _analyzer.AnalyzeTypes([], "new");
		Assert.Empty(result);
	}

	[Fact]
	public void AnalyzeTypesWithNoPluginBaseTypeReturnsEmpty()
	{
		var result = _analyzer.AnalyzeTypes([typeof(string), typeof(int)], "new");
		Assert.Empty(result);
	}

	[Fact]
	public void AnalyzeTypesWithAbstractPluginSkipsItSilently()
	{
		// Abstract types cannot be instantiated by Dataverse and are silently excluded
		var types = new[] { typeof(Plugin), typeof(AbstractPlugin) };

		var result = _analyzer.AnalyzeTypes(types, "new");

		Assert.Empty(result);
	}

	[Fact]
	public void AnalyzeTypesWithPluginHavingNoPublicParameterlessConstructorThrowsAggregateException()
	{
		var types = new[] { typeof(Plugin), typeof(NoCtorPlugin) };

		var ex = Assert.Throws<AggregateException>(() => _analyzer.AnalyzeTypes(types, "new"));

		Assert.Single(ex.InnerExceptions);
		Assert.Contains("NoCtorPlugin", ex.InnerExceptions[0].Message);
		Assert.Contains("public parameterless constructor", ex.InnerExceptions[0].Message);
	}

	[Fact]
	public void AnalyzeTypesWithAbstractAndNoCtorPluginReportsOnlyConcreteErrors()
	{
		// Abstract types are silently skipped; only concrete types missing a ctor are errors
		var types = new[] { typeof(Plugin), typeof(AbstractPlugin), typeof(NoCtorPlugin) };

		var ex = Assert.Throws<AggregateException>(() => _analyzer.AnalyzeTypes(types, "new"));

		Assert.Single(ex.InnerExceptions);
		Assert.Contains("NoCtorPlugin", ex.InnerExceptions[0].Message);
	}

	[Fact]
	public void AnalyzeTypesWithPluginWithNoStepsIsExcluded()
	{
		// A plugin that registers no steps should be silently excluded
		var types = new[] { typeof(Plugin), typeof(EmptyPlugin) };

		var result = _analyzer.AnalyzeTypes(types, "new");

		Assert.Empty(result);
	}

	[Fact]
	public void AnalyzeTypesWithValidPluginWithStepsReturnsPluginDefinition()
	{
		var types = new[] { typeof(Plugin), typeof(ValidPluginWithSteps) };

		var result = _analyzer.AnalyzeTypes(types, "new");

		Assert.Single(result);
		Assert.Equal(typeof(ValidPluginWithSteps).FullName, result[0].Name);
	}

	[Fact]
	public void AnalyzeTypesMapsEveryStepAndImageField()
	{
		var plugin = Assert.Single(_analyzer.AnalyzeTypes([typeof(Plugin), typeof(RichPlugin)], "publisher"));

		Assert.Equal(typeof(RichPlugin).FullName, plugin.Name);
		Assert.Equal(2, plugin.PluginSteps.Count);
		var step = plugin.PluginSteps[0];
		Assert.Equal("TupleClass: Asynchronous Post Update of contact", step.Name);
		Assert.Equal(ExecutionStage.PostOperation, step.ExecutionStage);
		Assert.Equal(ExecutionMode.Asynchronous, step.ExecutionMode);
		Assert.Equal(Deployment.Both, step.Deployment);
		Assert.Equal("Update", step.EventOperation);
		Assert.Equal("contact", step.LogicalName);
		Assert.Equal(7, step.ExecutionOrder);
		Assert.Equal("firstname,lastname", step.FilteredAttributes);
		Assert.Equal(Guid.Parse("12345678-1234-1234-1234-123456789abc"), step.UserContext);
		Assert.False(step.AsyncAutoDelete);
		Assert.Equal(Guid.Empty, step.Id);
		var image = Assert.Single(step.PluginImages);
		Assert.Equal("Snapshot", image.Name);
		Assert.Equal("snapshotAlias", image.EntityAlias);
		Assert.Equal(ImageType.Both, image.ImageType);
		Assert.Equal("firstname,emailaddress1", image.Attributes);
		Assert.Equal(Guid.Empty, image.Id);
		var nullFieldsStep = plugin.PluginSteps[1];
		Assert.Equal(": Synchronous PreValidation  of any Entity", nullFieldsStep.Name);
		Assert.Equal("", nullFieldsStep.EventOperation);
		Assert.Equal("", nullFieldsStep.LogicalName);
		Assert.Equal("", nullFieldsStep.FilteredAttributes);
		Assert.Equal(Guid.Empty, nullFieldsStep.UserContext);
		var nullFieldsImage = Assert.Single(nullFieldsStep.PluginImages);
		Assert.Equal("", nullFieldsImage.Name);
		Assert.Equal("", nullFieldsImage.EntityAlias);
		Assert.Equal("", nullFieldsImage.Attributes);
	}

	[Fact]
	public void AnalyzeTypesRejectsNullStepRegistrations()
	{
		var ex = Assert.Throws<AnalysisException>(() => _analyzer.AnalyzeTypes([typeof(Plugin), typeof(NullPlugin)], "new"));

		Assert.Contains("PluginProcessingStepConfigs() returned null", ex.Message);
		Assert.Contains(typeof(NullPlugin).FullName!, ex.Message);
	}

	private class RichPlugin : Plugin
	{
		public new IEnumerable<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageTuple>>>
			PluginProcessingStepConfigs() => [
				Tuple.Create(
					new StepConfig("TupleClass", 40, "Update", "contact"),
					new ExtendedStepConfig(2, 1, "Ignored name", 7, "firstname,lastname", "12345678-1234-1234-1234-123456789abc"),
					(IEnumerable<ImageTuple>)[new ImageTuple("Snapshot", "snapshotAlias", 2, "firstname,emailaddress1")]),
				Tuple.Create(
					new StepConfig(null, 10, null, null),
					new ExtendedStepConfig(0, 0, null, 1, null, "invalid-guid"),
					(IEnumerable<ImageTuple>)[new ImageTuple(null, null, 0, null)])
			];
	}

	private class NullPlugin : Plugin
	{
		public new IEnumerable<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageTuple>>>
			PluginProcessingStepConfigs() => null!;
	}

	// The DAXIF analyzer identifies the base type by the class name "Plugin"
	// and the presence of PluginProcessingStepConfigs().
	private class Plugin
	{
		public IEnumerable<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageTuple>>>
			PluginProcessingStepConfigs() => [];
	}

	private abstract class AbstractPlugin : Plugin { }

	private class NoCtorPlugin : Plugin
	{
		public NoCtorPlugin(string _) { }
	}

	private class EmptyPlugin : Plugin
	{
		public EmptyPlugin() { }
	}

	private class ValidPluginWithSteps : Plugin
	{
		public ValidPluginWithSteps() { }

		public new IEnumerable<Tuple<StepConfig, ExtendedStepConfig, IEnumerable<ImageTuple>>>
			PluginProcessingStepConfigs() => [
				Tuple.Create(
					Tuple.Create<string?, int, string?, string?>(typeof(ValidPluginWithSteps).FullName, 40, "Create", "account"),
					Tuple.Create<int, int, string?, int, string?, string?>(0, 0, null, 1, null, null),
					Enumerable.Empty<ImageTuple>())
			];
	}
}

public class DAXIFCustomApiAnalyzerTests
{
	private readonly DAXIFCustomApiAnalyzer _analyzer = new();

	[Fact]
	public void AnalyzeTypesWithEmptyTypeListReturnsEmpty()
	{
		var result = _analyzer.AnalyzeTypes([], "new");
		Assert.Empty(result);
	}

	[Fact]
	public void AnalyzeTypesWithNoCustomApiBaseTypeReturnsEmpty()
	{
		var result = _analyzer.AnalyzeTypes([typeof(string), typeof(int)], "new");
		Assert.Empty(result);
	}

	[Fact]
	public void AnalyzeTypesWithAbstractCustomApiSkipsItSilently()
	{
		// Abstract types cannot be instantiated by Dataverse and are silently excluded
		var types = new[] { typeof(CustomAPI), typeof(AbstractCustomApi) };

		var result = _analyzer.AnalyzeTypes(types, "new");

		Assert.Empty(result);
	}

	[Fact]
	public void AnalyzeTypesWithCustomApiHavingNoPublicParameterlessConstructorThrowsAggregateException()
	{
		var types = new[] { typeof(CustomAPI), typeof(NoCtorCustomApi) };

		var ex = Assert.Throws<AggregateException>(() => _analyzer.AnalyzeTypes(types, "new"));

		Assert.Single(ex.InnerExceptions);
		Assert.Contains("NoCtorCustomApi", ex.InnerExceptions[0].Message);
		Assert.Contains("public parameterless constructor", ex.InnerExceptions[0].Message);
	}

	[Fact]
	public void AnalyzeTypesWithAbstractAndNoCtorCustomApiReportsOnlyConcreteErrors()
	{
		// Abstract types are silently skipped; only concrete types missing a ctor are errors
		var types = new[] { typeof(CustomAPI), typeof(AbstractCustomApi), typeof(NoCtorCustomApi) };

		var ex = Assert.Throws<AggregateException>(() => _analyzer.AnalyzeTypes(types, "new"));

		Assert.Single(ex.InnerExceptions);
		Assert.Contains("NoCtorCustomApi", ex.InnerExceptions[0].Message);
	}

	[Fact]
	public void AnalyzeTypesWithValidCustomApiReturnsCustomApiDefinition()
	{
		var types = new[] { typeof(CustomAPI), typeof(ValidCustomApi) };

		var result = _analyzer.AnalyzeTypes(types, "new");

		Assert.Single(result);
		Assert.Equal("new_TestApi", result[0].UniqueName);
	}

	[Fact]
	public void AnalyzeTypesMapsEveryApiAndChildField()
	{
		var api = Assert.Single(_analyzer.AnalyzeTypes([typeof(CustomAPI), typeof(RichCustomApi)], "publisher"));

		Assert.Equal("TupleApi", api.Name);
		Assert.Equal("publisher_TupleApi", api.UniqueName);
		Assert.Equal("TupleApi", api.DisplayName);
		Assert.Equal("ApiPlugin", api.PluginType.Name);
		Assert.Equal("Description", api.Description);
		Assert.Equal("contact", api.BoundEntityLogicalName);
		Assert.Equal("prvReadContact", api.ExecutePrivilegeName);
		Assert.Equal(BindingType.EntityCollection, api.BindingType);
		Assert.Equal(AllowedCustomProcessingStepType.SyncAndAsync, api.AllowedCustomProcessingStepType);
		Assert.Equal(Guid.Parse("12345678-1234-1234-1234-123456789abc"), api.OwnerId);
		Assert.True(api.IsFunction);
		Assert.True(api.EnabledForWorkflow);
		Assert.True(api.IsCustomizable);
		Assert.True(api.IsPrivate);
		var request = Assert.Single(api.RequestParameters);
		Assert.Equal("InputName", request.Name);
		Assert.Equal("InputUnique", request.UniqueName);
		Assert.Equal("Input display", request.DisplayName);
		Assert.Equal("account", request.LogicalEntityName);
		Assert.Equal(CustomApiParameterType.EntityReference, request.Type);
		Assert.True(request.IsOptional);
		Assert.True(request.IsCustomizable);
		var response = Assert.Single(api.ResponseProperties);
		Assert.Equal("OutputName", response.Name);
		Assert.Equal("OutputUnique", response.UniqueName);
		Assert.Equal("Output display", response.DisplayName);
		Assert.Equal("lead", response.LogicalEntityName);
		Assert.Equal(CustomApiParameterType.EntityCollection, response.Type);
		Assert.True(response.IsCustomizable);
	}

	[Fact]
	public void AnalyzeTypesDefaultsNullApiFieldsAndCollectionsAndInvalidOwnerId()
	{
		var api = Assert.Single(_analyzer.AnalyzeTypes([typeof(CustomAPI), typeof(NullFieldsCustomApi)], "publisher"));

		Assert.Equal("", api.Name);
		Assert.Equal("publisher_", api.UniqueName);
		Assert.Equal("", api.DisplayName);
		Assert.Equal("", api.PluginType.Name);
		Assert.Equal("", api.Description);
		Assert.Equal("", api.BoundEntityLogicalName);
		Assert.Equal("", api.ExecutePrivilegeName);
		Assert.Equal(Guid.Empty, api.OwnerId);
		Assert.False(api.EnabledForWorkflow);
		Assert.Empty(api.RequestParameters);
		Assert.Empty(api.ResponseProperties);
	}

	[Fact]
	public void AnalyzeTypesRejectsNullApiRegistration()
	{
		var ex = Assert.Throws<AnalysisException>(() => _analyzer.AnalyzeTypes([typeof(CustomAPI), typeof(NullCustomApi)], "new"));

		Assert.Contains("GetCustomAPIConfig() returned null", ex.Message);
		Assert.Contains(typeof(NullCustomApi).FullName!, ex.Message);
	}

	private class RichCustomApi : CustomAPI
	{
		public new Tuple<MainCustomAPIConfig, ExtendedCustomAPIConfig,
			IEnumerable<RequestParameterConfig>, IEnumerable<ResponsePropertyConfig>> GetCustomAPIConfig() =>
			Tuple.Create(
				new MainCustomAPIConfig("TupleApi", true, 1, 2, 2, "contact"),
				new ExtendedCustomAPIConfig("ApiPlugin", "12345678-1234-1234-1234-123456789abc", "team", true, true, "prvReadContact", "Description"),
				(IEnumerable<RequestParameterConfig>)[new RequestParameterConfig("InputName", "InputUnique", "Input display", true, true, "account", 5)],
				(IEnumerable<ResponsePropertyConfig>)[new ResponsePropertyConfig("OutputName", "OutputUnique", "Output display", true, "lead", 4)]);
	}

	private class NullFieldsCustomApi : CustomAPI
	{
		public new Tuple<MainCustomAPIConfig, ExtendedCustomAPIConfig,
			IEnumerable<RequestParameterConfig>, IEnumerable<ResponsePropertyConfig>> GetCustomAPIConfig() =>
			Tuple.Create(
				new MainCustomAPIConfig(null, false, 2, 0, 0, null),
				new ExtendedCustomAPIConfig(null, "invalid-guid", null, false, false, null, null),
				(IEnumerable<RequestParameterConfig>)null!, (IEnumerable<ResponsePropertyConfig>)null!);
	}

	private class NullCustomApi : CustomAPI
	{
		public new Tuple<MainCustomAPIConfig, ExtendedCustomAPIConfig,
			IEnumerable<RequestParameterConfig>, IEnumerable<ResponsePropertyConfig>> GetCustomAPIConfig() => null!;
	}

	// The DAXIF analyzer identifies the base type by the class name "CustomAPI"
	// and the presence of GetCustomAPIConfig().
	private class CustomAPI
	{
		public Tuple<MainCustomAPIConfig, ExtendedCustomAPIConfig,
			IEnumerable<RequestParameterConfig>, IEnumerable<ResponsePropertyConfig>>
			GetCustomAPIConfig() =>
			Tuple.Create(
				Tuple.Create<string?, bool, int, int, int, string?>("TestApi", false, 0, 0, 0, null),
				Tuple.Create<string?, string?, string?, bool, bool, string?, string?>(
					null, null, null, false, false, null, null),
				Enumerable.Empty<RequestParameterConfig>(),
				Enumerable.Empty<ResponsePropertyConfig>()
			);
	}

	private abstract class AbstractCustomApi : CustomAPI { }

	private class NoCtorCustomApi : CustomAPI
	{
		public NoCtorCustomApi(string _) { }
	}

	private class ValidCustomApi : CustomAPI
	{
		public ValidCustomApi() { }
	}
}
