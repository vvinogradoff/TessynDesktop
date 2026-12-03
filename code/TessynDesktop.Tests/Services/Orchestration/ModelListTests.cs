using System;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Models;
using Xunit;
using static TessynDesktop.Tests.Services.Orchestration.OrchestrationFixture;

namespace TessynDesktop.Tests.Services.Orchestration;

/// <summary>The golden <c>list_models</c> texts at policy level, TC.DOM.29 to TC.DOM.33 (FR.16.14).</summary>
/// <remarks>Created by Claude</remarks>
public sealed class ModelListTests : IAsyncLifetime
{
	private const string Header = "| Model | Name | Provider | Tier and role | Notes |\n|---|---|---|---|---|";
	private const string OllamaTwo = "Ollama: running, 2 models (checked 0 s ago).";

	private readonly OrchestrationFixture _f = new();

	public Task InitializeAsync() => _f.StartAsync();

	public Task DisposeAsync()
	{
		_f.Dispose();
		return Task.CompletedTask;
	}

	private Task<string> List(SessionNodeModel caller, bool all = false) => _f.Policy.BuildModelListAsync(caller, all, CancellationToken.None);

	[Fact]
	public async Task TC_DOM_29_Claude_caller_lists_its_models_up_to_its_tier_then_local_and_names_API()
	{
		var text = await List(_f.Cl);

		Assert.Equal(string.Join('\n',
			"You: claude-opus-5-5 (Opus 5.5), Claude (Anthropic), tier 3 (orchestrator).",
			Header,
			"| claude-opus-5-5 | Opus 5.5 | Claude (Anthropic) | 3 orchestrator |  |",
			"| claude-sonnet-5-5 | Sonnet 5.5 | Claude (Anthropic) | 2 worker |  |",
			"| claude-haiku-5-5 | Haiku 5.5 | Claude (Anthropic) | 1 light worker |  |",
			"| qwen3-coder:30b | qwen3-coder:30b | Local (Ollama) | 0 simplest tasks | free, tools |",
			"| gemma3:12b | gemma3:12b | Local (Ollama) | 0 simplest tasks | free, no tools: put everything in the prompt |",
			OllamaTwo,
			"You may also start API models when the user names the exact model for the task (list_models all=true lists them)."), text);
		Assert.DoesNotContain("claude-fable", text);
		Assert.DoesNotContain("api:", text.Replace("API models", string.Empty));
		Assert.DoesNotContain("gpt-x", text);
	}

	[Fact]
	public async Task TC_DOM_30_all_true_adds_the_API_models_of_other_endpoints_and_GPT_only_when_allowed()
	{
		var text = await List(_f.Cl, all: true);
		var second = text[(text.IndexOf("\n\n", StringComparison.Ordinal) + 2)..];

		Assert.Equal(string.Join('\n',
			Header,
			"| api:kimi-k3 | Kimi K3 | API: openrouter.ai, key 'openrouter' | 3 orchestrator | 256k context, reasoning; bills your openrouter.ai key 'openrouter' |",
			"| api:deepseek-flash | DeepSeek Flash | API: openrouter.ai, key 'openrouter' | 2 worker | 1M context, vision; bills your openrouter.ai key 'openrouter' |",
			"| api:other-host | Other Host | API: api.example.test, key 'openrouter' | 2 worker | bills your api.example.test key 'openrouter' |",
			"| api:other-key | Other Key | API: openrouter.ai, key 'deepseek' | 2 worker | bills your openrouter.ai key 'deepseek' |"), second);
		Assert.DoesNotContain("gpt-x", text);

		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.Gpt, ReachTarget.ApiOtherEndpoints));
		var withGpt = await List(_f.Cl, all: true);
		Assert.Contains("| gpt-x-astra | GPT-X-ASTRA | GPT (ChatGPT plan) | 3 orchestrator | vision, reasoning |", withGpt);
		Assert.Contains("| gpt-x-luna | GPT-X-LUNA | GPT (ChatGPT plan) | 1 light worker | vision, reasoning |", withGpt);
		Assert.Contains("You may also start GPT (ChatGPT plan), API models when", withGpt);
	}

	[Fact]
	public async Task TC_DOM_31_GPT_caller_lists_its_models_and_local_and_all_adds_no_table()
	{
		var text = await List(_f.Gp);

		Assert.Equal(string.Join('\n',
			"You: gpt-x-astra (GPT-X-ASTRA), GPT (ChatGPT plan), tier 3 (orchestrator).",
			Header,
			"| gpt-x-astra | GPT-X-ASTRA | GPT (ChatGPT plan) | 3 orchestrator | vision, reasoning |",
			"| gpt-x-sol | GPT-X-SOL | GPT (ChatGPT plan) | 2 worker | vision, reasoning |",
			"| gpt-x-terra | GPT-X-TERRA | GPT (ChatGPT plan) | 2 worker | vision, reasoning |",
			"| gpt-x-luna | GPT-X-LUNA | GPT (ChatGPT plan) | 1 light worker | vision, reasoning |",
			"| qwen3-coder:30b | qwen3-coder:30b | Local (Ollama) | 0 simplest tasks | free, tools |",
			"| gemma3:12b | gemma3:12b | Local (Ollama) | 0 simplest tasks | free, no tools: put everything in the prompt |",
			OllamaTwo,
			"Other providers: none allowed for you."), text);

		Assert.Equal(text, await List(_f.Gp, all: true));
	}

	[Fact]
	public async Task TC_DOM_32_API_caller_golden()
	{
		_f.Clock.Advance(TimeSpan.FromSeconds(12));
		var text = await List(_f.Ap);

		Assert.Equal(string.Join('\n',
			"You: api:kimi-k3 (Kimi K3), API: openrouter.ai, key 'openrouter', tier 3 (orchestrator).",
			Header,
			"| api:kimi-k3 | Kimi K3 | API: openrouter.ai, key 'openrouter' | 3 orchestrator | 256k context, reasoning; bills your openrouter.ai key 'openrouter' |",
			"| api:deepseek-flash | DeepSeek Flash | API: openrouter.ai, key 'openrouter' | 2 worker | 1M context, vision; bills your openrouter.ai key 'openrouter' |",
			"| qwen3-coder:30b | qwen3-coder:30b | Local (Ollama) | 0 simplest tasks | free, tools |",
			"| gemma3:12b | gemma3:12b | Local (Ollama) | 0 simplest tasks | free, no tools: put everything in the prompt |",
			"Ollama: running, 2 models (checked 12 s ago).",
			"Other providers: none allowed for you."), text);
	}

	[Fact]
	public async Task TC_DOM_33_Ollama_stopped_gives_the_not_answering_line_and_no_local_models()
	{
		_f.Ollama.Answers = false;
		_f.Clock.Advance(TimeSpan.FromSeconds(31));

		var text = await List(_f.Cl);

		Assert.Contains("Ollama: not answering at http://localhost:11434.", text);
		Assert.DoesNotContain("Local (Ollama)", text);
		Assert.DoesNotContain("qwen3", text);
	}

	[Fact]
	public async Task The_Local_cell_decides_whether_local_models_are_listed()
	{
		_f.SetReach(Row(ModelDomainKind.Claude, ReachTarget.ApiOtherEndpoints));
		var text = await List(_f.Cl);
		Assert.DoesNotContain("Local (Ollama)", text);
		Assert.Contains("Ollama: running", text); // the status line stays
	}

	[Fact]
	public async Task A_local_caller_lists_local_models_as_its_own_domain_once()
	{
		var text = await List(_f.Lo);
		Assert.StartsWith("You: qwen3-coder:30b (qwen3-coder:30b), Local (Ollama), tier 0 (simplest tasks).", text);
		Assert.Equal(1, System.Text.RegularExpressions.Regex.Matches(text, @"\| qwen3-coder:30b \|").Count);
		Assert.EndsWith("Other providers: none allowed for you.", text);
	}

	[Fact]
	public async Task A_caller_on_default_gets_the_default_line_with_the_default_tier()
	{
		var node = Node("d", "default");
		var text = await List(node);
		Assert.StartsWith("You: default, Claude (Anthropic), tier 2 (worker).", text);
		Assert.DoesNotContain("claude-opus", text);
		Assert.Contains("claude-sonnet-5-5", text);
	}
}
