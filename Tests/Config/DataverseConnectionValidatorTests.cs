using DataverseConnection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using XrmSync.Model;
using XrmSync.Options;

namespace Tests.Config;

public class DataverseConnectionValidatorTests
{
	private const string Url = "https://test.crm4.dynamics.com";

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData(" ")]
	[InlineData("browser")]
	[InlineData(" BROWSER ")]
	[InlineData("devicecode")]
	[InlineData(" DeviceCode ")]
	public void CiRejectsInteractiveCredentialsIncludingDefault(string? type)
	{
		var config = Configuration(("DataverseUrl", Url), ("DataverseCredentialType", type));
		Assert.Contains(DataverseConnectionValidator.Validate(config, true), e => e.Contains("not allowed in CI mode"));
	}

	[Theory]
	[InlineData("browser")]
	[InlineData("devicecode")]
	[InlineData("azcli")]
	[InlineData("broker")]
	public void ExplicitCredentialsAreAcceptedOutsideCi(string type)
	{
		var config = Configuration(("DataverseUrl", Url), ("DataverseCredentialType", type),
			("DataverseTokenBrokerSocket", Path.Combine(Path.GetTempPath(), "dataverse.sock")));
		Assert.Empty(DataverseConnectionValidator.Validate(config, false));
	}

	[Theory]
	[InlineData("azcli")]
	[InlineData(" AZCLI ")]
	[InlineData("broker")]
	[InlineData(" Broker ")]
	public void CiAllowsOnlySelectedHeadlessCredentials(string type)
	{
		var config = Configuration(("DataverseUrl", Url), ("DataverseCredentialType", type),
			("DataverseTokenBrokerSocket", Path.Combine(Path.GetTempPath(), "dataverse.sock")));
		Assert.Empty(DataverseConnectionValidator.Validate(config, true));
	}

	[Theory]
	[InlineData("InteractiveBrowserCredential")]
	[InlineData("DefaultAzureCredential")]
	[InlineData("invalid")]
	[InlineData("4")]
	public void UnknownCredentialTypesAreRejected(string type)
	{
		var config = Configuration(("DataverseUrl", Url), ("DataverseCredentialType", type));
		Assert.Contains(DataverseConnectionValidator.Validate(config, false), e => e.Contains("must be one of"));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("relative.sock")]
	[InlineData("/tmp/socket\0")]
	public void BrokerRequiresAnAbsoluteSocketPath(string? socket)
	{
		var config = Configuration(("DataverseUrl", Url), ("DataverseCredentialType", "broker"),
			("DataverseTokenBrokerSocket", socket));
		Assert.Contains(DataverseConnectionValidator.Validate(config, true), e => e.Contains("DataverseTokenBrokerSocket"));
	}

	[Fact]
	public void UnusedBrokerSettingsDoNotAffectOtherCredentials()
	{
		var config = Configuration(("DataverseUrl", Url), ("DataverseCredentialType", "azcli"),
			("DataverseTokenBrokerSocket", "relative.sock"));
		Assert.Empty(DataverseConnectionValidator.Validate(config, true));
	}

	[Theory]
	[InlineData(null)]
	[InlineData("")]
	[InlineData("relative")]
	[InlineData("http://test.crm4.dynamics.com")]
	[InlineData("https://user:password@test.crm4.dynamics.com")]
	[InlineData("https://test.crm4.dynamics.com?secret=value")]
	[InlineData("https://test.crm4.dynamics.com#fragment")]
	public void MissingOrInvalidEnvironmentUrlsAreRejectedWithoutEchoingTheValue(string? url)
	{
		var config = Configuration(("DataverseUrl", url), ("DataverseCredentialType", "azcli"));
		var error = Assert.Single(DataverseConnectionValidator.Validate(config, true));
		Assert.Contains("DataverseUrl", error);
		Assert.DoesNotContain("password", error);
		Assert.DoesNotContain("secret=value", error);
	}

	[Theory]
	[InlineData(null)]
	[InlineData("browser")]
	[InlineData("devicecode")]
	[InlineData("azcli")]
	[InlineData("broker")]
	public void ConfigurationResolutionMatchesTheActualLibraryBinder(string? type)
	{
		var config = Configuration(("DATAVERSE_URL", Url), ("DATAVERSE_CREDENTIAL_TYPE", type),
			("DataverseTenantId", " 11111111-1111-1111-1111-111111111111 "),
			("DataverseTokenBrokerSocket", Path.Combine(Path.GetTempPath(), "dataverse.sock")));
		var options = BindWithLibrary(config);
		Assert.Equal(options.DataverseUrl, DataverseConnectionValidator.GetUrl(config));
		Assert.Equal("11111111-1111-1111-1111-111111111111", options.TenantId);
		Assert.Equal(config["DataverseTokenBrokerSocket"], options.TokenBrokerSocket);
		var expectedType = DataverseConnectionValidator.GetCredentialType(config) switch
		{
			"browser" => DataverseCredentialType.InteractiveBrowserCredential,
			"devicecode" => DataverseCredentialType.DeviceCodeCredential,
			"azcli" => DataverseCredentialType.AzureCliCredential,
			_ => DataverseCredentialType.Broker
		};
		Assert.Equal(expectedType, options.CredentialType);
	}

	[Fact]
	public void CanonicalKeysTakePrecedenceOverLegacyKeys()
	{
		var config = Configuration(("DataverseUrl", Url), ("DATAVERSE_URL", "https://other.crm.dynamics.com"),
			("DataverseCredentialType", "broker"), ("DATAVERSE_CREDENTIAL_TYPE", "browser"),
			("DataverseTokenBrokerSocket", Path.Combine(Path.GetTempPath(), "dataverse.sock")));
		var options = BindWithLibrary(config);
		Assert.Equal(Url, options.DataverseUrl);
		Assert.Equal(DataverseCredentialType.Broker, options.CredentialType);
		Assert.Empty(DataverseConnectionValidator.Validate(config, true));
	}

	[Fact]
	public void BlankCanonicalKeysFallBackToLegacyKeys()
	{
		var config = Configuration(("DataverseUrl", " "), ("DATAVERSE_URL", Url),
			("DataverseCredentialType", " "), ("DATAVERSE_CREDENTIAL_TYPE", "azcli"));
		var options = BindWithLibrary(config);
		Assert.Equal(Url, options.DataverseUrl);
		Assert.Equal(DataverseCredentialType.AzureCliCredential, options.CredentialType);
		Assert.Empty(DataverseConnectionValidator.Validate(config, true));
	}

	[Fact]
	public void MissingTenantPreservesLibraryDefaults()
	{
		var options = BindWithLibrary(Configuration(("DataverseUrl", Url)));
		Assert.Null(options.TenantId);
		Assert.Equal(DataverseCredentialType.InteractiveBrowserCredential, options.CredentialType);
	}

	[Fact]
	public void LoginTenantIsNotInferredFromManagedIdentitySettings()
	{
		var config = Configuration(("DataverseUrl", Url), ("AZURE_TENANT_ID", Guid.NewGuid().ToString()),
			("XrmSync:Profiles:0:Sync:0:ManagedIdentityTenantId", Guid.NewGuid().ToString()));
		Assert.Null(BindWithLibrary(config).TenantId);
	}

	[Fact]
	public void TenantDomainIsPassedThroughRatherThanRejectedAsANonGuid()
	{
		var config = Configuration(("DataverseUrl", Url), ("DataverseTenantId", "contoso.onmicrosoft.com"));
		Assert.Empty(DataverseConnectionValidator.Validate(config, false));
		Assert.Equal("contoso.onmicrosoft.com", BindWithLibrary(config).TenantId);
	}

	[Fact]
	public void OnlyDataverseSyncItemsRequireAConnection()
	{
		Assert.False(DataverseConnectionValidator.RequiresConnection(new("analysis", "", [new PluginAnalysisSyncItem("test.dll", "test", false)])));
		Assert.False(DataverseConnectionValidator.RequiresConnection(new("empty", "", [])));
		Assert.True(DataverseConnectionValidator.RequiresConnection(new("plugins", "test", [new PluginSyncItem("test.dll")])));
		Assert.True(DataverseConnectionValidator.RequiresConnection(new("webresources", "test", [new WebresourceSyncItem("test")])));
		Assert.True(DataverseConnectionValidator.RequiresConnection(new("identity", "test", [IdentitySyncItem.Empty])));
	}

	private static IConfiguration Configuration(params (string Key, string? Value)[] values) =>
		new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>(v.Key, v.Value))).Build();

	private static DataverseOptions BindWithLibrary(IConfiguration configuration)
	{
		DataverseOptions? bound = null;
		using var services = new ServiceCollection().AddSingleton(configuration)
			.AddDataverseFactory(options => bound = options).BuildServiceProvider();
		// Factory registration binds options without creating a ServiceClient or requesting tokens.
		services.GetRequiredService<IServiceClientFactory>();
		return Assert.IsType<DataverseOptions>(bound);
	}
}
