using System.CommandLine;
using System.Text.Json;

namespace XrmSync;

/// <summary>Enumerates public help from the registered command tree, never from help text.</summary>
internal static class CliHelpPlan
{
	internal static string[][] Create(RootCommand root)
	{
		var invocations = new List<string[]>();
		Visit(root, ["xrmsync"]);
		return invocations.ToArray();

		void Visit(Command command, string[] path)
		{
			invocations.Add([..path, "--help"]);
			foreach (var child in command.Subcommands.Where(child => !child.Hidden))
				Visit(child, [..path, child.Name]);
		}
	}

	internal static void Write(RootCommand root, string path)
		=> File.WriteAllText(path, JsonSerializer.Serialize(Create(root)) + "\n");
}
