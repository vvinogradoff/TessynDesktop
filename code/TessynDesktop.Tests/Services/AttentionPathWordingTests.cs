using System.Linq;
using System.Reflection;
using System.Text.Json.Nodes;
using TessynDesktop.Services;
using Xunit;

namespace TessynDesktop.Tests.Services;

/// <summary>TC.DS.74 to TC.DS.76 (FR.23.4, FR.23.10, 2026-11-25): agents give file paths relative to the working directory or absolute, never a bare file name.</summary>
/// <remarks>Created by Claude</remarks>
public sealed class AttentionPathWordingTests
{
	private static JsonNode PostTool() =>
		((JsonNode)typeof(AgentMcpServer).GetMethod("HandleToolsList", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, null)!)["tools"]!.AsArray()
		.Single(t => (string?)t!["name"] == "post_attention")!;

	[Fact]
	public void TheGuidance_NamesTheRule_ForTextAndFileRefs_AndDocuments()
	{
		var text = Constants.Instructions.AttentionGuidance;

		Assert.Contains("Give every file path, in the text of an item and in `file` references alike, either relative to your working directory", text);
		Assert.Contains("or absolute (prefer absolute for a file outside the working directory); never a bare file name or a path relative to some other folder", text);
		Assert.Contains("a document the user should read or edit (a `.md`, a plan, a report) always give such a path", text);
	}

	[Fact]
	public void TheToolDescription_AndSchema_SayTheSame()
	{
		var post = PostTool();
		var description = (string)post["description"]!;

		Assert.Contains("never a bare file name", description);
		Assert.Contains("relative to your working directory or absolute", description);
		Assert.Contains("for a document the user should read or edit always such a path", description);
		var kindEntry = description.IndexOf("kind=entry", System.StringComparison.Ordinal);
		var kindFile = description.IndexOf("kind=file", System.StringComparison.Ordinal);
		var kindUrl = description.IndexOf("kind=url links a page. File paths written in an item", System.StringComparison.Ordinal);
		Assert.True(kindEntry >= 0 && kindEntry < kindFile && kindFile < kindUrl, "kind=entry, kind=file, kind=url stay one sequence, the path rule follows as its own sentence");

		var item = post["inputSchema"]!["properties"]!["items"]!["items"]!["properties"]!;
		Assert.Contains("never a bare file name", (string)item["body"]!["description"]!);
		var refs = item["refs"]!;
		Assert.Contains("never a bare file name", (string)refs["description"]!);
		var path = (string)refs["items"]!["properties"]!["path"]!["description"]!;
		Assert.Contains("with a folder separator", path);
		Assert.Contains("never a bare file name or a path relative to another folder", path);
	}

	[Fact]
	public void TheOrchestrationSkill_ClaudeAndCodex_TellWorkersToReturnUsablePaths()
	{
		foreach (var skill in new[] { Constants.Agent.OrchestrationSkillMarkdown, Constants.Agent.CodexOrchestrationSkillMarkdown })
		{
			Assert.DoesNotContain("return the path instead", skill);
			Assert.DoesNotContain("return the path rather", skill);
			Assert.Equal(2, skill.Split("never a bare file name").Length - 1);
			Assert.Contains("a folder separator such as `out/report.md`", skill);
		}
	}

	[Fact]
	public void TheWording_MatchesWhatTheClientMarks_ARelativePathNeedsASeparator()
	{
		// FR.26.7 (LocalPathDetector): "docs/plan.md" is marked, a bare "plan.md" only inside backticks; the guidance's own example has a separator.
		Assert.Contains("`docs/plan.md`", Constants.Instructions.AttentionGuidance);
		Assert.Contains("with a folder separator", Constants.Instructions.AttentionGuidance);
	}
}
