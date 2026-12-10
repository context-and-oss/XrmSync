using System.Linq.Expressions;
using System.Reflection;
using XrmPluginCore.Enums;
using XrmSync.Analyzer;
using XrmSync.Analyzer.Analyzers.XrmPluginCore;

namespace Tests.Plugins;

public class AnalyzerUtilityTests
{
	[Theory]
	[InlineData(ExecutionMode.Synchronous, ExecutionStage.PreValidation, "Create", "account", "Plugin: Synchronous PreValidation Create of account")]
	[InlineData(ExecutionMode.Synchronous, ExecutionStage.PreOperation, "Update", "contact", "Plugin: Synchronous Pre Update of contact")]
	[InlineData(ExecutionMode.Asynchronous, ExecutionStage.PostOperation, "Delete", "lead", "Plugin: Asynchronous Post Delete of lead")]
	[InlineData(ExecutionMode.Synchronous, ExecutionStage.PreOperation, "Create", null, "Plugin: Synchronous Pre Create of any Entity")]
	[InlineData(ExecutionMode.Synchronous, ExecutionStage.PreOperation, "Create", "", "Plugin: Synchronous Pre Create of any Entity")]
	[InlineData(ExecutionMode.Synchronous, (ExecutionStage)999, "Create", "account", "Plugin: Synchronous Unknown Create of account")]
	public void StepNameIncludesModeStageOperationAndEntity(ExecutionMode mode, ExecutionStage stage, string operation, string? entity, string expected)
	{
		Assert.Equal(expected, Harness.DescribeStep("Plugin", mode, stage, operation, entity));
	}

	[Fact]
	public void ReflectionReadsEnumsFromForeignContractsByTheirNumericValue()
	{
		// Simulates a registration with a different enum type across the load-context boundary.
		var registration = new ForeignRegistration();

		Assert.Equal(ExecutionMode.Asynchronous, Harness.Read<ExecutionMode>(registration, r => r.ExecutionMode));
		// The conversion expression also exercises UnaryExpression property-name extraction.
		Assert.Equal(1, Harness.Read<int>(registration, r => (int)r.ExecutionMode));
	}

	[Fact]
	public void ReflectionDefaultsNullPropertyValues()
	{
		Assert.Null(Harness.Read<string?>(new ForeignRegistration(), r => r.Name));
		Assert.Null(Harness.Read<Guid?>(new ForeignRegistration(), r => r.OwnerId));
	}

	[Fact]
	public void ReflectionReportsMissingPropertiesWithTypeAndPropertyName()
	{
		var ex = Assert.Throws<AnalysisException>(() => Harness.Read<string?>(new object(), r => r.Name));

		Assert.Contains("Property 'Name' not found", ex.Message);
		Assert.Contains(typeof(object).FullName!, ex.Message);
	}

	[Fact]
	public void ReflectionReportsIncompatiblePropertyTypes()
	{
		var ex = Assert.Throws<AnalysisException>(() => Harness.Read<string?>(new WrongRegistration(), r => r.Name));

		Assert.Contains("Property 'Name'", ex.Message);
		Assert.Contains(typeof(WrongRegistration).FullName!, ex.Message);
		Assert.Contains(typeof(string).FullName!, ex.Message);
	}

	[Fact]
	public void ReflectionRejectsExpressionsThatAreNotPropertyAccesses()
	{
		var ex = Assert.Throws<ArgumentException>(() => Harness.Read<string>(new ForeignRegistration(), r => r.Name + "suffix"));

		Assert.Equal("propertyExpression", ex.ParamName);
	}

	[Fact]
	public void RegistrationInvocationReportsMissingMethod()
	{
		var ex = Assert.Throws<AnalysisException>(() => Harness.Registration("MissingMethod", typeof(ForeignRegistration)));

		Assert.Contains(typeof(ForeignRegistration).FullName!, ex.Message);
		Assert.Contains("MissingMethod", ex.Message);
	}

	[Fact]
	public void RegistrationInvocationPreservesExceptionsFromPluginCode()
	{
		var ex = Assert.Throws<TargetInvocationException>(() => Harness.Registration("GetRegistration", typeof(ThrowingRegistration)));

		Assert.IsType<InvalidOperationException>(ex.InnerException);
		Assert.Equal("Registration failed", ex.InnerException.Message);
	}

	[Theory]
	[InlineData("plugin")]
	[InlineData("custom API")]
	public void CandidateValidationCollectsEveryConcreteConstructorError(string entityKind)
	{
		var ex = Assert.Throws<AggregateException>(() => Harness.Validate(
			[typeof(AbstractCandidate), typeof(NoDefaultConstructor), typeof(PrivateDefaultConstructor), typeof(ForeignRegistration)], entityKind));

		Assert.Collection(ex.InnerExceptions,
			error => { Assert.Contains(nameof(NoDefaultConstructor), error.Message); Assert.Contains(entityKind, error.Message); },
			error => { Assert.Contains(nameof(PrivateDefaultConstructor), error.Message); Assert.Contains(entityKind, error.Message); });
	}

	private abstract class AbstractCandidate { }

	private class NoDefaultConstructor
	{
		public NoDefaultConstructor(string value) { }
	}

	private class PrivateDefaultConstructor
	{
		private PrivateDefaultConstructor() { }
	}

	private class Harness : CoreAnalyzer
	{
		public static string DescribeStep(string name, ExecutionMode mode, ExecutionStage stage, string operation, string? entity) =>
			StepName(name, mode, stage, operation, entity);

		public static T? Read<T>(object registration, Expression<Func<ReferenceRegistration, T>> property) =>
			GetPropertyValue(registration, property);

		public static IEnumerable<Type> Validate(IEnumerable<Type> candidates, string kind) => ValidateCandidates(candidates, kind);

		public static object? Registration(string method, Type type) => GetRegistrationFromType<object>(method, type);
	}

	private class ReferenceRegistration
	{
		public ExecutionMode ExecutionMode { get; set; }
		public string? Name { get; set; }
		public Guid? OwnerId { get; set; }
	}

	private enum ForeignMode { Asynchronous = 1 }

	private class ForeignRegistration
	{
		public ForeignMode ExecutionMode => ForeignMode.Asynchronous;
		public string? Name => null;
		public Guid? OwnerId => null;
	}

	private class WrongRegistration
	{
		public int Name => 123;
	}

	private class ThrowingRegistration
	{
		public object GetRegistration() => throw new InvalidOperationException("Registration failed");
	}
}
