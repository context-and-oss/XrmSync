using NSubstitute;
using XrmPluginCore;
using XrmPluginCore.Enums;
using XrmPluginCore.Interfaces.CustomApi;
using XrmPluginCore.Interfaces.Plugin;
using XrmSync.Analyzer.Analyzers.XrmPluginCore;

namespace Tests.Plugins;

public class CoreRegistrationTests
{
	private static readonly Guid UserId = Guid.Parse("12345678-1234-1234-1234-123456789abc");

	[Fact]
	public void PluginRegistrationMapsEveryStepAndImageField()
	{
		var result = new CorePluginAnalyzer().AnalyzeTypes([typeof(RegisteredPlugin)], "publisher");

		var plugin = Assert.Single(result);
		Assert.Equal(typeof(RegisteredPlugin).FullName, plugin.Name);
		Assert.Equal(Guid.Empty, plugin.Id);
		var step = Assert.Single(plugin.PluginSteps);
		Assert.Equal($"{plugin.Name}: Asynchronous Post Update of contact", step.Name);
		Assert.Equal(ExecutionStage.PostOperation, step.ExecutionStage);
		Assert.Equal(ExecutionMode.Asynchronous, step.ExecutionMode);
		Assert.Equal(Deployment.Both, step.Deployment);
		Assert.Equal("Update", step.EventOperation);
		Assert.Equal("contact", step.LogicalName);
		Assert.Equal(7, step.ExecutionOrder);
		Assert.Equal("firstname,lastname", step.FilteredAttributes);
		Assert.Equal(UserId, step.UserContext);
		Assert.True(step.AsyncAutoDelete);
		Assert.Equal(Guid.Empty, step.Id);
		var image = Assert.Single(step.PluginImages);
		Assert.Equal("Snapshot", image.Name);
		Assert.Equal("snapshotAlias", image.EntityAlias);
		Assert.Equal(ImageType.Both, image.ImageType);
		Assert.Equal("firstname,emailaddress1", image.Attributes);
		Assert.Equal(Guid.Empty, image.Id);
	}

	[Fact]
	public void PluginRegistrationUsesDefaultsForNullOptionalFields()
	{
		var plugin = Assert.Single(new CorePluginAnalyzer().AnalyzeTypes([typeof(NullFieldsPlugin)], "publisher"));

		var step = Assert.Single(plugin.PluginSteps);
		Assert.Equal($"{plugin.Name}: Synchronous PreValidation  of any Entity", step.Name);
		Assert.Equal("", step.EventOperation);
		Assert.Equal("", step.LogicalName);
		Assert.Equal("", step.FilteredAttributes);
		Assert.Equal(Guid.Empty, step.UserContext);
		Assert.Empty(step.PluginImages);
	}

	[Fact]
	public void CustomApiRegistrationMapsEveryApiAndChildField()
	{
		var api = Assert.Single(new CoreCustomApiAnalyzer().AnalyzeTypes([typeof(RegisteredApi)], "publisher"));

		Assert.Equal("InternalApiName", api.Name);
		Assert.Equal(typeof(RegisteredApi).FullName, api.PluginType.Name);
		Assert.Equal("publisher_ExternalApiName", api.UniqueName);
		Assert.Equal("API display name", api.DisplayName);
		Assert.Equal("API description", api.Description);
		Assert.Equal("contact", api.BoundEntityLogicalName);
		Assert.Equal("prvReadContact", api.ExecutePrivilegeName);
		Assert.Equal(BindingType.EntityCollection, api.BindingType);
		Assert.Equal(AllowedCustomProcessingStepType.SyncAndAsync, api.AllowedCustomProcessingStepType);
		Assert.Equal(UserId, api.OwnerId);
		Assert.True(api.IsFunction);
		Assert.True(api.EnabledForWorkflow);
		Assert.True(api.IsCustomizable);
		Assert.True(api.IsPrivate);
		Assert.Equal(Guid.Empty, api.Id);
		Assert.Equal(Guid.Empty, api.PluginType.Id);
		var request = Assert.Single(api.RequestParameters);
		Assert.Equal("InputName", request.Name);
		Assert.Equal("InputUnique", request.UniqueName);
		Assert.Equal("Input display", request.DisplayName);
		Assert.Equal("account", request.LogicalEntityName);
		Assert.Equal(CustomApiParameterType.EntityReference, request.Type);
		Assert.True(request.IsOptional);
		Assert.True(request.IsCustomizable);
		Assert.Equal(Guid.Empty, request.Id);
		var response = Assert.Single(api.ResponseProperties);
		Assert.Equal("OutputName", response.Name);
		Assert.Equal("OutputUnique", response.UniqueName);
		Assert.Equal("Output display", response.DisplayName);
		Assert.Equal("lead", response.LogicalEntityName);
		Assert.Equal(CustomApiParameterType.EntityCollection, response.Type);
		Assert.True(response.IsCustomizable);
		Assert.Equal(Guid.Empty, response.Id);
	}

	[Fact]
	public void CustomApiRegistrationUsesDefaultsForNullOptionalFieldsAndCollections()
	{
		var api = Assert.Single(new CoreCustomApiAnalyzer().AnalyzeTypes([typeof(NullFieldsApi)], "publisher"));

		Assert.Equal("", api.Name);
		Assert.Equal("publisher_", api.UniqueName);
		Assert.Equal("", api.DisplayName);
		Assert.Equal("", api.Description);
		Assert.Equal("", api.BoundEntityLogicalName);
		Assert.Equal("", api.ExecutePrivilegeName);
		Assert.Equal(Guid.Empty, api.OwnerId);
		Assert.Empty(api.RequestParameters);
		Assert.Empty(api.ResponseProperties);
	}

	private class RegisteredPlugin : IPluginDefinition
	{
		public IEnumerable<IPluginStepConfig> GetRegistrations()
		{
			var image = Substitute.For<IImageSpecification>();
			image.ImageName.Returns("Snapshot");
			image.EntityAlias.Returns("snapshotAlias");
			image.ImageType.Returns(ImageType.Both);
			image.Attributes.Returns("firstname,emailaddress1");
			var step = Substitute.For<IPluginStepConfig>();
			step.Name.Returns("Ignored registration name");
			step.EntityLogicalName.Returns("contact");
			step.EventOperation.Returns("Update");
			step.ExecutionStage.Returns(ExecutionStage.PostOperation);
			step.ExecutionMode.Returns(ExecutionMode.Asynchronous);
			step.Deployment.Returns(Deployment.Both);
			step.ExecutionOrder.Returns(7);
			step.FilteredAttributes.Returns("firstname,lastname");
			step.ImpersonatingUserId.Returns(UserId);
			step.AsyncAutoDelete.Returns(true);
			step.ImageSpecifications.Returns(new[] { image });
			return [step];
		}
	}

	private class NullFieldsPlugin : IPluginDefinition
	{
		public IEnumerable<IPluginStepConfig> GetRegistrations()
		{
			var step = Substitute.For<IPluginStepConfig>();
			step.EntityLogicalName.Returns((string)null!);
			step.EventOperation.Returns((string)null!);
			step.FilteredAttributes.Returns((string)null!);
			step.ExecutionStage.Returns(ExecutionStage.PreValidation);
			step.ImageSpecifications.Returns((IEnumerable<IImageSpecification>)null!);
			return [step];
		}
	}

	private class RegisteredApi : ICustomApiDefinition
	{
		public ICustomApiConfig GetRegistration()
		{
			var request = Substitute.For<IRequestParameter>();
			request.Name.Returns("InputName");
			request.UniqueName.Returns("InputUnique");
			request.DisplayName.Returns("Input display");
			request.LogicalEntityName.Returns("account");
			request.Type.Returns(CustomApiParameterType.EntityReference);
			request.IsOptional.Returns(true);
			request.IsCustomizable.Returns(true);
			var response = Substitute.For<IResponseProperty>();
			response.Name.Returns("OutputName");
			response.UniqueName.Returns("OutputUnique");
			response.DisplayName.Returns("Output display");
			response.LogicalEntityName.Returns("lead");
			response.Type.Returns(CustomApiParameterType.EntityCollection);
			response.IsCustomizable.Returns(true);
			var config = Substitute.For<ICustomApiConfig>();
			config.Name.Returns("InternalApiName");
			config.UniqueName.Returns("ExternalApiName");
			config.DisplayName.Returns("API display name");
			config.Description.Returns("API description");
			config.BoundEntityLogicalName.Returns("contact");
			config.ExecutePrivilegeName.Returns("prvReadContact");
			config.BindingType.Returns(BindingType.EntityCollection);
			config.AllowedCustomProcessingStepType.Returns(AllowedCustomProcessingStepType.SyncAndAsync);
			config.OwnerId.Returns(UserId);
			config.IsFunction.Returns(true);
			config.EnabledForWorkflow.Returns(true);
			config.IsCustomizable.Returns(true);
			config.IsPrivate.Returns(true);
			config.RequestParameters.Returns(new[] { request });
			config.ResponseProperties.Returns(new[] { response });
			return config;
		}
	}

	private class NullFieldsApi : ICustomApiDefinition
	{
		public ICustomApiConfig GetRegistration()
		{
			var config = Substitute.For<ICustomApiConfig>();
			config.Name.Returns((string)null!);
			config.UniqueName.Returns((string)null!);
			config.DisplayName.Returns((string)null!);
			config.Description.Returns((string)null!);
			config.BoundEntityLogicalName.Returns((string)null!);
			config.ExecutePrivilegeName.Returns((string)null!);
			config.RequestParameters.Returns((IEnumerable<IRequestParameter>)null!);
			config.ResponseProperties.Returns((IEnumerable<IResponseProperty>)null!);
			return config;
		}
	}
}
