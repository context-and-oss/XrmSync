namespace XrmSync.Options;

internal interface IConfigValidationOutput
{
	Task<bool> OutputValidationResult(CancellationToken cancellationToken = default);
	Task<bool> OutputAllValidationResults(CancellationToken cancellationToken = default);
	Task OutputConfigList(CancellationToken cancellationToken = default);
}
