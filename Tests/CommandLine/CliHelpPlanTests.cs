using System.CommandLine;
using XrmSync;
using XrmSync.Commands;

namespace Tests.CommandLine;

public class CliHelpPlanTests
{
	[Fact]
	public void EnumeratesRootAndNestedRegistrationsButNotHiddenCommands()
	{
		var root = new RootCommand();
		var parent = new Command("parent");
		parent.Add(new Command("child"));
		parent.Add(new Command("private") { Hidden = true });
		root.Add(parent);
		Assert.Equal(
			["xrmsync --help", "xrmsync parent --help", "xrmsync parent child --help"],
			CliHelpPlan.Create(root).Select(args => string.Join(' ', args)));
		// Adding a registration automatically extends the plan; no parallel list to maintain.
		parent.Add(new Command("new-child"));
		Assert.Contains(CliHelpPlan.Create(root), args => args.SequenceEqual(["xrmsync", "parent", "new-child", "--help"]));
	}

	[Fact]
	public void RegisteredConfigIncludesItsPublicNestedHelp()
	{
		var root = new CommandLineBuilder().AddCommand(new ConfigCommand()).Build();
		var plan = CliHelpPlan.Create(root);
		Assert.Contains(plan, args => args.SequenceEqual(["xrmsync", "config", "validate", "--help"]));
		Assert.Contains(plan, args => args.SequenceEqual(["xrmsync", "config", "list", "--help"]));
		Assert.All(plan, args => Assert.Equal("--help", args[^1]));
	}
}
