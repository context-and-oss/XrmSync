using Microsoft.Extensions.Configuration;
using XrmSync.Model;
using XrmSync.Model.Exceptions;

namespace XrmSync.Options;

/// <summary>
/// Validates the flat connection settings before AddDataverse resolves a ServiceClient.
/// Keep key precedence and credential aliases aligned with DataverseConnection's configuration binder.
/// Authentication itself remains the library's responsibility; validation never requests a token.
/// </summary>
internal static class DataverseConnectionValidator
{
	public static string? GetUrl(IConfiguration configuration) =>
		GetValue(configuration, "DataverseUrl", "DATAVERSE_URL");

	public static string GetCredentialType(IConfiguration configuration)
	{
		var value = GetValue(configuration, "DataverseCredentialType", "DATAVERSE_CREDENTIAL_TYPE");
		return string.IsNullOrWhiteSpace(value) ? "browser" : value.Trim().ToLowerInvariant();
	}

	public static bool RequiresConnection(ProfileConfiguration profile) =>
		profile.Sync.Any(item => item is PluginSyncItem or WebresourceSyncItem or IdentitySyncItem);

	public static bool HasSettings(IConfiguration configuration) =>
		!string.IsNullOrWhiteSpace(GetUrl(configuration))
		|| !string.IsNullOrWhiteSpace(GetValue(configuration, "DataverseCredentialType", "DATAVERSE_CREDENTIAL_TYPE"))
		|| !string.IsNullOrWhiteSpace(configuration["DataverseTenantId"])
		|| !string.IsNullOrWhiteSpace(configuration["DataverseTokenBrokerSocket"]);

	public static List<string> Validate(IConfiguration configuration, bool ciMode)
	{
		var errors = new List<string>();
		var credentialType = GetCredentialType(configuration);
		if (credentialType is not ("browser" or "devicecode" or "azcli" or "broker"))
			errors.Add("DataverseCredentialType must be one of: browser, devicecode, azcli, broker.");

		// An omitted type is browser, so it must fail in CI too. Never silently change credentials.
		if (ciMode && credentialType is ("browser" or "devicecode"))
			errors.Add("Browser/device-code authentication is not allowed in CI mode (--ci-mode/--ci or XrmSync:CiMode). Set DataverseCredentialType to azcli or broker with an already configured headless identity.");

		var url = GetUrl(configuration);
		if (string.IsNullOrWhiteSpace(url))
		{
			errors.Add("DataverseUrl (or DATAVERSE_URL) is required for Dataverse commands.");
		}
		else if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)
			|| uri.Scheme != Uri.UriSchemeHttps || string.IsNullOrEmpty(uri.Host)
			|| !string.IsNullOrEmpty(uri.UserInfo) || !string.IsNullOrEmpty(uri.Query)
			|| !string.IsNullOrEmpty(uri.Fragment))
		{
			errors.Add("DataverseUrl must be an absolute HTTPS environment URL without user information, a query, or a fragment.");
		}

		if (credentialType == "broker")
		{
			var socket = configuration["DataverseTokenBrokerSocket"];
			if (string.IsNullOrWhiteSpace(socket) || !Path.IsPathFullyQualified(socket) || socket.Contains('\0'))
				errors.Add("DataverseTokenBrokerSocket must be an absolute Unix-domain socket path when DataverseCredentialType is broker.");
		}

		// TenantId is deliberately left to Azure Identity (which also accepts tenant domains).
		// Broker ignores it; do not reinterpret managed-identity CLI IDs as login credentials.
		return errors;
	}

	public static void ValidateOrThrow(IConfiguration configuration, bool ciMode)
	{
		var errors = Validate(configuration, ciMode);
		if (errors.Count > 0)
			throw new OptionsValidationException("Dataverse connection", errors);
	}

	private static string? GetValue(IConfiguration configuration, string key, string legacyKey) =>
		!string.IsNullOrWhiteSpace(configuration[key]) ? configuration[key] : configuration[legacyKey];
}
