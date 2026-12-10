using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using NSubstitute;
using XrmSync.Commands;
using XrmSync.Dataverse.Interfaces;
using XrmSync.Extensions;
using XrmSync.Model;
using XrmSync.Options;

namespace Tests.Config;

public class DataverseConnectionExecutionTests
{
	[Theory]
	[InlineData(null)]
	[InlineData("browser")]
	[InlineData("devicecode")]
	public async Task CiRejectsBeforeResolvingConnectionOrInvokingAction(string? type)
	{
		var resolved = false;
		var ran = false;
		using var services = Services(type, true)
			.AddSingleton<IDataverseReader>(_ => { resolved = true; throw new InvalidOperationException("Must not authenticate"); })
			.BuildServiceProvider();
		var result = await Harness.Run(services, (_, _) => { ran = true; return Task.FromResult(true); });
		Assert.False(result);
		Assert.False(resolved);
		Assert.False(ran);
	}

	[Theory]
	[InlineData("azcli", true)]
	[InlineData("broker", true)]
	[InlineData("browser", false)]
	[InlineData("devicecode", false)]
	public async Task AllowedCredentialsReachTheConnectionAndAction(string type, bool ciMode)
	{
		var reader = Substitute.For<IDataverseReader>();
		reader.ConnectedHost.Returns("https://test.crm.dynamics.com");
		var ran = false;
		using var services = Services(type, ciMode).AddSingleton(reader).BuildServiceProvider();
		Assert.True(await Harness.Run(services, (_, _) => { ran = true; return Task.FromResult(true); }));
		Assert.True(ran);
	}

	[Fact]
	public async Task ConnectionConstructionFailureIsCaughtAndActionIsNotInvoked()
	{
		var ran = false;
		using var services = Services("broker", true)
			.AddSingleton<IDataverseReader>(_ => throw new InvalidOperationException("Unable to acquire a token from the configured token broker."))
			.BuildServiceProvider();
		Assert.False(await Harness.Run(services, (_, _) => { ran = true; return Task.FromResult(true); }));
		Assert.False(ran);
	}

	[Fact]
	public async Task ConfigurationIsValidatedBeforeResolvingConnection()
	{
		var resolved = false;
		var validator = Substitute.For<IConfigurationValidator>();
		validator.When(v => v.Validate(ConfigurationScope.All))
			.Do(_ => throw new XrmSync.Model.Exceptions.OptionsValidationException("Invalid profile"));
		using var services = Services("azcli", true).AddSingleton(validator)
			.AddSingleton<IDataverseReader>(_ => { resolved = true; throw new InvalidOperationException(); })
			.BuildServiceProvider();
		Assert.False(await Harness.Run(services, (_, _) => Task.FromResult(true), scope: ConfigurationScope.All));
		Assert.False(resolved);
	}

	[Fact]
	public async Task AnalysisOnlyExecutionDoesNotValidateOrResolveAuthenticationEvenInCi()
	{
		var resolved = false;
		using var services = Services("invalid", true)
			.AddSingleton<IDataverseReader>(_ => { resolved = true; throw new InvalidOperationException(); })
			.BuildServiceProvider();
		Assert.True(await Harness.Run(services, (_, _) => Task.FromResult(true), requiresDataverse: false));
		Assert.False(resolved);
	}

	[Theory]
	[InlineData(false, true, false)]
	[InlineData(true, null, false)]
	[InlineData(true, false, true)]
	public async Task GuardUsesEffectiveCiModeAfterCliOverrides(bool configuredCi, bool? overrideCi, bool allowed)
	{
		var config = Configuration("browser", configuredCi);
		using var services = new ServiceCollection()
			.AddXrmSyncConfiguration(ExecutionContext.Empty)
			.AddSingleton<IConfigReader>(new TestConfigReader(config))
			.AddOptions(null, overrideCi, null)
			.AddSingleton(Substitute.For<IDataverseReader>())
			.AddLogging()
			.BuildServiceProvider();
		Assert.Equal(allowed, await Harness.Run(services, (_, _) => Task.FromResult(true)));
	}

	private static ServiceCollection Services(string? type, bool ciMode)
	{
		var services = new ServiceCollection();
		services.AddSingleton(Configuration(type));
		services.AddSingleton(Options.Create(ExecutionContext.Empty with { CiMode = ciMode }));
		services.AddSingleton(Substitute.For<IConfigurationValidator>());
		services.AddLogging();
		return services;
	}

	private static IConfiguration Configuration(string? type, bool ciMode = false) => new ConfigurationBuilder().AddInMemoryCollection(
		new Dictionary<string, string?>
		{
			["DataverseUrl"] = "https://test.crm.dynamics.com",
			["XrmSync:CiMode"] = ciMode.ToString(),
			["DataverseCredentialType"] = type,
			["DataverseTokenBrokerSocket"] = Path.Combine(Path.GetTempPath(), "dataverse.sock")
		}).Build();

	private sealed class TestConfigReader(IConfiguration configuration) : IConfigReader
	{
		public IConfiguration GetConfiguration() => configuration;
	}

	private sealed class Harness() : XrmSyncCommandBase("test", "test")
	{
		public static Task<bool> Run(IServiceProvider services,
			Func<IServiceProvider, CancellationToken, Task<bool>> action,
			bool requiresDataverse = true, ConfigurationScope scope = ConfigurationScope.None) =>
			RunAction(services, scope, action, CancellationToken.None, requiresDataverse);
	}
}
