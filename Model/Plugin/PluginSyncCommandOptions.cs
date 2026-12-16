namespace XrmSync.Model.Plugin;

// Command-specific options that can be populated from CLI or profile
/// <param name="NoDelete">
/// Only create and update components — never delete components that no longer exist locally.
/// Records that must be recreated because an immutable property changed are still replaced.
/// </param>
/// <param name="KeepTypes">
/// Full names of plugin types to register even though they declare no steps of their own — for
/// types whose steps are created outside XrmSync (for example at runtime). Without this, a type
/// with no static step registrations is not synced at all.
/// </param>
public record PluginSyncCommandOptions(
	string AssemblyPath,
	string SolutionName,
	string? ManagedIdentityClientId = null,
	string? ManagedIdentityTenantId = null,
	bool AllowEmptyTypes = false,
	bool NoDelete = false,
	IReadOnlyList<string>? KeepTypes = null)
{
	public static PluginSyncCommandOptions Empty => new(string.Empty, string.Empty);

	/// <summary>
	/// True when either managed identity value has been supplied, indicating the
	/// managed identity should be ensured as part of the plugin sync.
	/// </summary>
	public bool HasManagedIdentity =>
		!string.IsNullOrWhiteSpace(ManagedIdentityClientId) || !string.IsNullOrWhiteSpace(ManagedIdentityTenantId);
}
