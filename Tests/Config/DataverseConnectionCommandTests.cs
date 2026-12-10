using System.Diagnostics;
using System.Text.Json;
using XrmSync.Commands;

namespace Tests.Config;

/// <summary>Exercises actual CLI parsing and configuration layers without requesting tokens.</summary>
public class DataverseConnectionCommandTests
{
	[Theory]
	[InlineData("--ci-mode", null)]
	[InlineData("--ci", "browser")]
	[InlineData("--ci-mode", "devicecode")]
	public async Task StandaloneSyncHardFailsInteractiveAuthenticationInCi(string ciFlag, string? type)
	{
		var result = await RunCli(new() { ["DataverseUrl"] = Url, ["DataverseCredentialType"] = type },
			["plugins", "--assembly", ToolPath, "--solution", "TestSolution", "--dry-run", ciFlag]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("not allowed in CI mode", result.Error);
		Assert.DoesNotContain(" at XrmSync.", result.Error);
	}

	[Fact]
	public async Task ConfiguredCiModeAlsoRejectsInteractiveAuthentication()
	{
		var result = await RunCli(new() { ["DataverseUrl"] = Url, ["XrmSync"] = new { CiMode = true } },
			["webresources", "--folder", ".", "--solution", "TestSolution"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("not allowed in CI mode", result.Error);
	}

	[Fact]
	public async Task IdentityCommandDoesNotTreatManagedIdentityTenantAsLoginTenant()
	{
		var result = await RunCli(new() { ["DataverseUrl"] = Url },
			["identity", "--operation", "ensure", "--assembly-name", "SamplePlugins", "--solution", "TestSolution",
			 "--client-id", Guid.NewGuid().ToString(), "--tenant-id", Guid.NewGuid().ToString(), "--ci-mode"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("not allowed in CI mode", result.Error);
	}

	[Fact]
	public async Task RootProfilePreflightRejectsInteractiveCiBeforeRunningAnyItems()
	{
		var config = ProfileConfig("browser");
		config["XrmSync"] = new
		{
			Profiles = new[]
			{
				new
				{
					Name = "mixed", SolutionName = "TestSolution",
					Sync = new object[]
					{
						new { Type = "PluginAnalysis", AssemblyPath = ToolPath, PublisherPrefix = "test" },
						new { Type = "Webresource", FolderPath = "." }
					}
				}
			}
		};
		var result = await RunCli(config, ["--ci-mode"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("not allowed in CI mode", result.Output + result.Error);
		Assert.DoesNotContain("Executing ", result.Output + result.Error);
	}

	[Theory]
	[InlineData(false)]
	[InlineData(true)]
	public async Task ConfigValidateReturnsFailureForUnknownCredentialTypeEvenWithoutProfiles(bool all)
	{
		var result = await RunCli(new() { ["DataverseUrl"] = Url, ["DataverseCredentialType"] = "invalid" },
			all ? ["config", "validate", "--all"] : ["config", "validate"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("DataverseCredentialType must be one of", result.Output);
		Assert.Contains("Validation: FAILED", result.Output);
	}

	[Fact]
	public async Task ConfigValidateRejectsBrokerWithoutSocketWithoutConnecting()
	{
		var result = await RunCli(ProfileConfig("broker"), ["config", "validate", "--all"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("DataverseTokenBrokerSocket", result.Output);
	}

	[Fact]
	public async Task ConfigValidateCiFlagRejectsDeviceCode()
	{
		var result = await RunCli(ProfileConfig("devicecode"), ["config", "validate", "--ci-mode"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("not allowed in CI mode", result.Output);
	}

	[Fact]
	public async Task EnvironmentOverridesJsonAndUsesCanonicalKeys()
	{
		var result = await RunCli(ProfileConfig("browser"), ["config", "validate", "--ci"],
			new() { ["DataverseCredentialType"] = "broker", ["DataverseTokenBrokerSocket"] = Path.Combine(Path.GetTempPath(), "does-not-need-to-exist.sock") });
		Assert.Equal(0, result.ExitCode);
		Assert.Contains("Credential Type: broker", result.Output);
		Assert.Contains("Validation: PASSED", result.Output);
	}

	[Fact]
	public async Task EnvironmentSpecificJsonOverridesBaseConfiguration()
	{
		var result = await RunCli(ProfileConfig("browser"), ["config", "validate", "--ci"],
			environmentJson: new() { ["DataverseCredentialType"] = "azcli" });
		Assert.Equal(0, result.ExitCode);
		Assert.Contains("Credential Type: azcli", result.Output);
	}

	[Fact]
	public async Task ConfigValidateFailsMissingUrlForSyncProfiles()
	{
		var config = ProfileConfig("azcli");
		config.Remove("DataverseUrl");
		var result = await RunCli(config, ["config", "validate"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("DataverseUrl (or DATAVERSE_URL) is required", result.Output);
	}

	[Fact]
	public async Task ConfigValidateDoesNotRequireAuthenticationForAnalysisOnlyProfilesInCi()
	{
		var config = new Dictionary<string, object?>
		{
			["XrmSync"] = new
			{
				CiMode = true,
				Profiles = new[] { new { Name = "analysis", Sync = new[] { new { Type = "PluginAnalysis", AssemblyPath = ToolPath, PublisherPrefix = "test" } } } }
			}
		};
		var result = await RunCli(config, ["config", "validate"]);
		Assert.Equal(0, result.ExitCode);
		Assert.Contains("Validation: PASSED", result.Output);
	}

	[Fact]
	public async Task ConfigValidateReturnsNonzeroForInvalidProfile()
	{
		var config = new Dictionary<string, object?>
		{
			["XrmSync"] = new { Profiles = new[] { new { Name = "invalid", Sync = new[] { new { Type = "PluginAnalysis", AssemblyPath = "missing.dll", PublisherPrefix = "test" } } } } }
		};
		var result = await RunCli(config, ["config", "validate", "--all"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("Validation: FAILED", result.Output);
	}

	[Fact]
	public async Task EnvironmentCiModeOverrideIsEnforcedBeforeAuthentication()
	{
		var result = await RunCli(new() { ["DataverseUrl"] = Url },
			["webresources", "--folder", ".", "--solution", "TestSolution"],
			new() { ["XrmSync__CiMode"] = "true" });
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("not allowed in CI mode", result.Error);
	}

	[Fact]
	public async Task InvalidConnectionSettingsAreReportedWithoutAnUnhandledStackTrace()
	{
		var result = await RunCli(new() { ["DataverseUrl"] = Url, ["DataverseCredentialType"] = "invalid" },
			["webresources", "--folder", ".", "--solution", "TestSolution"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("Configuration validation failed", result.Error);
		Assert.DoesNotContain("Unhandled exception", result.Error);
		Assert.DoesNotContain(" at XrmSync.", result.Error);
	}

	[Fact]
	public async Task AnalysisExecutionIgnoresInvalidAuthenticationSettingsInConfiguredCi()
	{
		var result = await RunCli(new()
		{
			["DataverseCredentialType"] = "invalid",
			["XrmSync"] = new { CiMode = true }
		}, ["analyze", "--assembly", ToolPath, "--prefix", "test"]);
		Assert.Equal(0, result.ExitCode);
		Assert.DoesNotContain("Dataverse connection", result.Error);
		using var json = JsonDocument.Parse(result.Output);
		Assert.Equal(JsonValueKind.Object, json.RootElement.ValueKind);
	}

	[Fact]
	public async Task ConfigValidateReturnsFailureForUnknownProfile()
	{
		var result = await RunCli(ProfileConfig("azcli"), ["config", "validate", "--profile", "missing"]);
		Assert.Equal(1, result.ExitCode);
		Assert.Contains("Profile 'missing' not found", result.Output);
	}

	private const string Url = "https://test.crm4.dynamics.com";
	private static string ToolPath => typeof(PluginSyncCommand).Assembly.Location;

	private static Dictionary<string, object?> ProfileConfig(string type) => new()
	{
		["DataverseUrl"] = Url,
		["DataverseCredentialType"] = type,
		["XrmSync"] = new
		{
			Profiles = new[] { new { Name = "sync", SolutionName = "TestSolution", Sync = new[] { new { Type = "Webresource", FolderPath = "." } } } }
		}
	};

	private static async Task<(int ExitCode, string Output, string Error)> RunCli(
		Dictionary<string, object?> config, string[] args,
		Dictionary<string, string?>? environment = null, Dictionary<string, object?>? environmentJson = null)
	{
		var directory = Directory.CreateTempSubdirectory("xrmsync-auth-tests-");
		try
		{
			await File.WriteAllTextAsync(Path.Combine(directory.FullName, "appsettings.json"), JsonSerializer.Serialize(config));
			if (environmentJson != null)
				await File.WriteAllTextAsync(Path.Combine(directory.FullName, "appsettings.AuthTest.json"), JsonSerializer.Serialize(environmentJson));
			var start = new ProcessStartInfo("dotnet")
			{
				WorkingDirectory = directory.FullName,
				RedirectStandardOutput = true,
				RedirectStandardError = true,
				UseShellExecute = false
			};
			start.ArgumentList.Add(ToolPath);
			foreach (var arg in args)
				start.ArgumentList.Add(arg);
			// Isolate process-local configuration without changing the test runner's environment or cwd.
			foreach (var key in start.Environment.Keys.Where(k => k.StartsWith("Dataverse", StringComparison.OrdinalIgnoreCase)
				|| k.StartsWith("DATAVERSE_", StringComparison.OrdinalIgnoreCase)
				|| k.StartsWith("XrmSync__", StringComparison.OrdinalIgnoreCase)).ToList())
				start.Environment.Remove(key);
			start.Environment["DOTNET_ENVIRONMENT"] = "AuthTest";
			if (environment != null)
				foreach (var (key, value) in environment)
					start.Environment[key] = value;
			using var process = Process.Start(start) ?? throw new InvalidOperationException("Could not start the CLI.");
			var output = process.StandardOutput.ReadToEndAsync();
			var error = process.StandardError.ReadToEndAsync();
			using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
			try
			{
				await process.WaitForExitAsync(timeout.Token);
			}
			catch (OperationCanceledException)
			{
				process.Kill(entireProcessTree: true);
				await process.WaitForExitAsync();
				throw new TimeoutException("CLI did not exit; authentication may have been attempted.");
			}
			return (process.ExitCode, await output, await error);
		}
		finally
		{
			directory.Delete(recursive: true);
		}
	}
}
