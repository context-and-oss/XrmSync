using Microsoft.Extensions.DependencyInjection;
using System.CommandLine;
using XrmSync.Constants;
using XrmSync.Extensions;
using XrmSync.Options;

namespace XrmSync.Commands;

internal class ConfigValidateCommand : XrmSyncCommandBase
{
	private static readonly Option<bool> AllOption = CliOptions.Config.All.CreateOption<bool>();

	public ConfigValidateCommand() : base("validate", "Validate configuration from appsettings.json")
	{
		AddSharedOptions();
		Add(AllOption);
		Add(CommandOptions.CiMode);

		SetAction(ExecuteAsync);
	}

	private async Task<int> ExecuteAsync(ParseResult parseResult, CancellationToken cancellationToken)
	{
		var all = parseResult.GetValue(AllOption);

		// Validate the configuration offline, optionally overriding CI mode for preflight.
		var serviceProvider = GetConfigValidateServices()
			.AddXrmSyncConfiguration(new ExecutionContext(null, null, null, null, parseResult.GetValue(CommandOptions.Profile)))
			.AddOptions(null, parseResult.GetValue(CommandOptions.CiMode), null)
			.BuildServiceProvider();

		try
		{
			var output = serviceProvider.GetRequiredService<IConfigValidationOutput>();

			var valid = all
				? await output.OutputAllValidationResults(cancellationToken)
				: await output.OutputValidationResult(cancellationToken);

			return valid ? E_OK : E_ERROR;
		}
		catch (Exception ex)
		{
			Console.Error.WriteLine($"Configuration validation error:{Environment.NewLine}{ex.Message}");
			return E_ERROR;
		}
	}

	private static IServiceCollection GetConfigValidateServices(IServiceCollection? services = null)
	{
		services ??= new ServiceCollection();

		services.AddSingleton<IConfigValidationOutput, ConfigValidationOutput>();

		return services;
	}
}
