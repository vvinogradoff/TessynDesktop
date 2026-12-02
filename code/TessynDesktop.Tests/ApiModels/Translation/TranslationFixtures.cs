using System.Runtime.CompilerServices;
using System.Text.Json.Nodes;

namespace TessynDesktop.Tests.ApiModels.Translation;

/// <summary>Loads the recorded OpenAI fixtures and the scrubbed claude CLI captures that sit next to the tests.</summary>
internal static class TranslationFixtures
{
	public static string Path(string relative, [CallerFilePath] string thisFile = "") =>
		System.IO.Path.Combine(System.IO.Path.GetDirectoryName(thisFile)!, "Fixtures", relative);

	public static string OpenAi(string file) => File.ReadAllText(Path(System.IO.Path.Combine("OpenAi", file)));

	public static JsonNode OpenAiJson(string file) => JsonNode.Parse(OpenAi(file))!;

	public static string Cli(string file) => File.ReadAllText(Path(System.IO.Path.Combine("Cli", file)));

	/// <summary>Case names like "C2-one-tool-call" for every fixture that has the given suffix.</summary>
	public static IEnumerable<object[]> Cases(string suffix) =>
		Directory.GetFiles(Path("OpenAi"), "*" + suffix)
			.Select(f => System.IO.Path.GetFileName(f)[..^suffix.Length])
			.OrderBy(n => n, StringComparer.Ordinal)
			.Select(n => new object[] { n });

	public static int Status(string caseAndMode)
	{
		var meta = JsonNode.Parse(OpenAi(caseAndMode + ".meta.json"))!;
		return (int)meta["status"]!;
	}

	public static IEnumerable<object[]> StreamCases() => Cases(".stream.response.sse").Select(c => new object[] { c[0] });

	public static IEnumerable<object[]> SuccessfulNonStreamCases() =>
		Cases(".nostream.response.json").Where(c => Status(c[0] + ".nostream") == 200);

	public static IEnumerable<object[]> FailedCases() =>
		Cases(".nostream.response.json").Concat(Cases(".stream.response.json"))
			.Select(c => new object[] { c[0] }).Distinct(new CaseComparer());

	private sealed class CaseComparer : IEqualityComparer<object[]>
	{
		public bool Equals(object[]? x, object[]? y) => (string)x![0] == (string)y![0];

		public int GetHashCode(object[] obj) => ((string)obj[0]).GetHashCode();
	}
}
