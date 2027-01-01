using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using TessynDesktop.Services.ApiModels;

namespace TessynDesktop.Tests.ApiModels.Routing;

/// <summary>What one run of the fake <c>claude</c> saw.</summary>
/// <param name="Args">The command line arguments.</param>
/// <param name="Env">Every environment variable of the process.</param>
/// <param name="Found">False when it was started with <c>--resume</c> and the conversation is not in its config folder.</param>
/// <remarks>Created by Claude</remarks>
internal sealed record FakeCliRecord(string Args, IReadOnlyDictionary<string, string> Env, bool Found)
{
	public string? EnvOrNull(string name) => Env.TryGetValue(name, out var value) ? value : null;
}

/// <summary>
/// A stand-in for the <c>claude</c> executable (a .cmd around a PowerShell script, Windows only, as in the other process tests). It records
/// its arguments and environment, keeps a conversation as <c>&lt;CLAUDE_CONFIG_DIR&gt;\&lt;id&gt;.jsonl</c> (default folder when the variable is unset)
/// and answers with one result that claims a cost, so <c>--resume</c> across routes can be checked. In <c>persistent</c> mode it answers every
/// line of stdin until it is killed (Streaming Session Mode).
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class FakeClaudeCli : IDisposable
{
	private const string Script = """
		$rec = @{ args = ($args -join ' '); env = @{} }
		Get-ChildItem env: | ForEach-Object { $rec.env[$_.Name] = [string]$_.Value }
		$id = $null
		$model = ''
		for ($i = 0; $i -lt $args.Count; $i++) { if ($args[$i] -eq '--resume') { $id = $args[$i + 1] }; if ($args[$i] -eq '--model') { $model = $args[$i + 1] } }
		$mode = $null
		$modeFile = Join-Path $PSScriptRoot 'gateway-mode'
		if (Test-Path $modeFile) { $mode = (Get-Content $modeFile -Raw).Trim() }
		$cfg = $env:CLAUDE_CONFIG_DIR
		if (-not $cfg) { $cfg = Join-Path $PSScriptRoot 'default-home' }
		New-Item -ItemType Directory -Force $cfg | Out-Null
		$found = $true
		if ($id) { $found = Test-Path (Join-Path $cfg "$id.jsonl") }
		$rec.found = $found
		$n = @(Get-ChildItem $PSScriptRoot -Filter 'record-*.json').Count
		$tmp = Join-Path $PSScriptRoot "tmp-$n.json"
		($rec | ConvertTo-Json -Depth 4) | Set-Content -Encoding UTF8 $tmp
		Move-Item $tmp (Join-Path $PSScriptRoot "record-$n.json")
		function Answer {
			if (-not $found) {
				Write-Output ('{"type":"result","subtype":"error_during_execution","is_error":true,"errors":["No conversation found with session ID: ' + $id + '"]}')
				return
			}
			$sid = if ($id) { $id } else { [guid]::NewGuid().ToString() }
			Set-Content (Join-Path $cfg "$sid.jsonl") 'x'
			if ($mode) {
				# Gateway mode (FakeClaudeCli.GatewayMode): like the real CLI, call the gateway with the token, then answer with the numbers the provider reported.
				[System.Net.WebRequest]::DefaultWebProxy = $null
				$stream = if ($mode -eq 'hang' -or $mode -eq 'sse') { 'true' } else { 'false' }
				$extra = if ($mode -eq 'sse') { ',"thinking":{"type":"adaptive"},"output_config":{"effort":"high"},"tools":[{"name":"get_weather","description":"Weather of a city","input_schema":{"type":"object","properties":{"city":{"type":"string"}},"required":["city"]}}]' } else { '' }
				$body = '{"model":"' + $model + '","max_tokens":64,"stream":' + $stream + ',"messages":[{"role":"user","content":"hi"}]' + $extra + '}'
				$text = ''; $in = 0; $out = 0
				try {
					if ($mode -eq 'sse') {
						# A streamed, tool-carrying request: read the Anthropic events the gateway sends back (the translator's output for an OpenAI-type model).
						$resp = Invoke-WebRequest -UseBasicParsing -Method Post -Uri ($env:ANTHROPIC_BASE_URL + '/v1/messages?beta=true') -Headers @{ Authorization = ('Bearer ' + $env:ANTHROPIC_AUTH_TOKEN) } -ContentType 'application/json' -Body $body -TimeoutSec 600
						$think = ''; $answer = ''; $tools = ''
						foreach ($line in (([string]$resp.Content) -split "`n")) {
							if (-not $line.StartsWith('data: ')) { continue }
							$e = $line.Substring(6) | ConvertFrom-Json
							if ($e.type -eq 'message_start') { $in = [int]$e.message.usage.input_tokens }
							elseif ($e.type -eq 'message_delta') { $out = [int]$e.usage.output_tokens }
							elseif ($e.type -eq 'content_block_start' -and $e.content_block.type -eq 'tool_use') { $tools += ' [tool_use ' + $e.content_block.name + ']' }
							elseif ($e.type -eq 'content_block_delta' -and $e.delta.type -eq 'thinking_delta') { $think += $e.delta.thinking }
							elseif ($e.type -eq 'content_block_delta' -and $e.delta.type -eq 'text_delta') { $answer += $e.delta.text }
						}
						$text = 'thinking: ' + $think + ' | answer: ' + $answer + $tools
					} else {
					$resp = Invoke-RestMethod -Method Post -Uri ($env:ANTHROPIC_BASE_URL + '/v1/messages?beta=true') -Headers @{ Authorization = ('Bearer ' + $env:ANTHROPIC_AUTH_TOKEN) } -ContentType 'application/json' -Body $body -TimeoutSec 600
					$text = [string]$resp.content[0].text; $in = [int]$resp.usage.input_tokens; $out = [int]$resp.usage.output_tokens
					}
				} catch { $text = 'gateway error: ' + $_.Exception.Message }
				if ($mode -eq 'env') { $text = $text + "`n" + ((Get-ChildItem env: | Where-Object { $_.Name -like 'ANTHROPIC_*' -or $_.Name -like 'CLAUDE_*' } | ForEach-Object { $_.Name + '=' + $_.Value }) -join "`n") }
				# JSON by hand: ConvertTo-Json takes minutes on a text of the size of an environment dump (Windows PowerShell 5.1).
				$bs = [string][char]92
				$esc = $text.Replace($bs, $bs + $bs).Replace('"', '\"').Replace("`r", '').Replace("`n", '\n')
				$esc = [regex]::Replace($esc, '[\x00-\x1f]', ' ')
				Write-Output ('{"type":"assistant","message":{"content":[{"type":"text","text":"' + $esc + '"}]}}')
				Write-Output (@{ type = 'result'; subtype = 'success'; session_id = $sid; usage = @{ input_tokens = $in; output_tokens = $out }; total_cost_usd = 0.11 } | ConvertTo-Json -Depth 4 -Compress)
				return
			}
			Write-Output '{"type":"assistant","message":{"content":[{"type":"text","text":"ok"}]}}'
			Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":11,"output_tokens":22},"total_cost_usd":0.11}')
		}
		$turnFile = Join-Path $PSScriptRoot 'turn-mode'
		if (Test-Path $turnFile) {
			# Injection modes (FakeClaudeCli.TurnMode), as the 2026-12-19 spike recorded the CLI with --replay-user-messages: every stdin line is echoed
			# as an isReplay user event. The first turn waits for injected lines; every later line is answered at once.
			$mode = (Get-Content $turnFile -Raw).Trim().Split(':')
			$sid = [guid]::NewGuid().ToString()
			$stdinLog = Join-Path $PSScriptRoot 'stdin.log'
			$first = $true
			while ($null -ne ($line = [Console]::In.ReadLine())) {
				Add-Content -Encoding UTF8 $stdinLog $line
				if ($mode[0] -eq 'die') { exit 1 }
				$text = [string]($line | ConvertFrom-Json).message.content[0].text
				Write-Output ('{"isReplay":true,' + $line.Substring(1))
				if ($mode[0] -eq 'cumulative') {
					# ISSUE.019: the process reports a running total_cost_usd. A line's text is the total to report; "F:a,b" is a turn with an injected
					# message: the line after it is read, result a comes before its echo, result b (after the release file) ends the turn.
					if ($text.StartsWith('F:')) {
						$costs = $text.Substring(2).Split(',')
						Write-Output '{"type":"assistant","message":{"content":[{"type":"text","text":"first answer"}]}}'
						$more = [Console]::In.ReadLine()
						Add-Content -Encoding UTF8 $stdinLog $more
						Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":1,"output_tokens":2},"total_cost_usd":' + $costs[0] + '}')
						Write-Output ('{"isReplay":true,' + $more.Substring(1))
						while (-not (Test-Path (Join-Path $PSScriptRoot 'release'))) { Start-Sleep -Milliseconds 50 }
						Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":3,"output_tokens":4},"total_cost_usd":' + $costs[1] + '}')
					} else {
						Write-Output '{"type":"assistant","message":{"content":[{"type":"text","text":"ok"}]}}'
						Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":1,"output_tokens":2},"total_cost_usd":' + $text + '}')
					}
					continue
				}
				if (-not $first) {
					Write-Output ('{"type":"assistant","message":{"content":[{"type":"text","text":"next answer"}]}}')
					Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":1,"output_tokens":2},"total_cost_usd":0.2}')
					continue
				}
				$first = $false
				if ($mode[0] -eq 'absorb') {
					Write-Output '{"type":"assistant","message":{"content":[{"type":"text","text":"working"},{"type":"tool_use","id":"tu_1","name":"Bash","input":{"command":"ping"}}]}}'
					$lines = @(); $seen = @()
					for ($i = 0; $i -lt [int]$mode[1]; $i++) {
						$more = [Console]::In.ReadLine()
						Add-Content -Encoding UTF8 $stdinLog $more
						$lines += $more
						$injected = [string]($more | ConvertFrom-Json).message.content[0].text
						$seen += $injected.Substring(0, [Math]::Min(20, $injected.Length))
					}
					Write-Output '{"type":"user","message":{"role":"user","content":[{"type":"tool_result","tool_use_id":"tu_1","content":"pong"}]}}'
					foreach ($more in $lines) { Write-Output ('{"isReplay":true,' + $more.Substring(1)) }
					Write-Output ('{"type":"assistant","message":{"content":[{"type":"text","text":"saw: ' + ($seen -join ',') + '"}]}}')
					Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":11,"output_tokens":22},"total_cost_usd":0.11}')
				} else {
					Write-Output '{"type":"assistant","message":{"content":[{"type":"text","text":"first answer"}]}}'
					$more = [Console]::In.ReadLine()
					Add-Content -Encoding UTF8 $stdinLog $more
					if ($mode[0] -eq 'swallow') {
						# The injected line is read and never echoed: the first result, then silence until the next line.
						Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":11,"output_tokens":22},"total_cost_usd":0.11}')
						continue
					}
					if ($mode[0] -eq 'followon-error') {
						Write-Output ('{"type":"result","subtype":"error_during_execution","is_error":true,"session_id":"' + $sid + '","errors":["first part failed"]}')
					} else {
						Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":11,"output_tokens":22},"total_cost_usd":0.11}')
					}
					Write-Output ('{"type":"system","subtype":"init","session_id":"' + $sid + '"}')
					Write-Output ('{"isReplay":true,' + $more.Substring(1))
					Write-Output '{"type":"assistant","message":{"content":[{"type":"text","text":"following on"}]}}'
					while (-not (Test-Path (Join-Path $PSScriptRoot 'release'))) { Start-Sleep -Milliseconds 50 }
					$injected = [string]($more | ConvertFrom-Json).message.content[0].text
					Write-Output ('{"type":"assistant","message":{"content":[{"type":"text","text":"saw: ' + $injected + '"}]}}')
					# total_cost_usd is cumulative for the process.
					Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":5,"output_tokens":7},"total_cost_usd":0.15}')
				}
			}
			return
		}
		if ($env:FAKE_CLAUDE_PERSISTENT -or ($args -contains 'stream-json' -and $args -contains '--input-format')) {
			while ($null -ne ($line = [Console]::In.ReadLine())) { Answer }
		} else {
			[void][Console]::In.ReadLine()
			Answer
		}
		""";

	public string Dir { get; } = Path.Combine(Path.GetTempPath(), "fakeclaude-" + Guid.NewGuid().ToString("N"));

	/// <summary>The path to hand to the process manager as the <c>claude</c> path.</summary>
	public string ClaudePath => Path.Combine(Dir, "fake-claude.cmd");

	public FakeClaudeCli()
	{
		Directory.CreateDirectory(Dir);
		File.WriteAllText(Path.Combine(Dir, "fake.ps1"), Script);
		File.WriteAllText(ClaudePath, "@powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake.ps1\" %*\r\n");
	}

	/// <summary>
	/// Makes the fake call the gateway like the real CLI: a POST to <c>ANTHROPIC_BASE_URL/v1/messages?beta=true</c> with <c>ANTHROPIC_AUTH_TOKEN</c> as the bearer token, then
	/// an answer with the provider's text and token numbers. <c>"env"</c> appends the ANTHROPIC_ and CLAUDE_ variables of the process (the whole environment makes Windows PowerShell stall for minutes) to the answer text; <c>"hang"</c> asks for a stream; <c>"sse"</c> sends a streamed request with a tool and a thinking setting, and answers with the thinking text, the answer text and the tool names it read from the events.
	/// </summary>
	public string GatewayMode
	{
		set => File.WriteAllText(Path.Combine(Dir, "gateway-mode"), value);
	}

	/// <summary>
	/// Makes the persistent fake behave like the CLI with an injected message (FR.12.40): <c>"absorb:N"</c> waits in a tool call for N lines and
	/// ends with one result; <c>"followon"</c> answers, reads one line, emits the first result and runs the line as a follow-on turn that ends when
	/// <see cref="Release"/> is called; <c>"followon-error"</c> is the same with a failed first result. <c>"swallow"</c> answers, reads one line, emits the result and never echoes the line. <c>"die"</c> exits as soon as it has read a line. Not set: the behaviour above.
	/// </summary>
	public string TurnMode
	{
		set => File.WriteAllText(Path.Combine(Dir, "turn-mode"), value);
	}

	/// <summary>Lets the follow-on turn of <see cref="TurnMode"/> finish.</summary>
	public void Release() => File.WriteAllText(Path.Combine(Dir, "release"), "x");

	/// <summary>The stdin lines an injection mode read so far, in order.</summary>
	public IReadOnlyList<string> StdinLines()
	{
		var file = Path.Combine(Dir, "stdin.log");
		return File.Exists(file)
			? ReadShared(file).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r').TrimStart('\uFEFF')).ToArray()
			: [];
	}

	/// <summary>The default (no <c>CLAUDE_CONFIG_DIR</c>) conversation folder.</summary>
	public string DefaultHome => Path.Combine(Dir, "default-home");

	public IReadOnlyList<FakeClaudeRun> Runs()
	{
		var runs = new List<FakeClaudeRun>();
		foreach (var file in Directory.GetFiles(Dir, "record-*.json").OrderBy(f => int.Parse(Path.GetFileNameWithoutExtension(f)["record-".Length..])))
			runs.Add(new FakeClaudeRun(Read(file)));
		return runs;
	}

	public FakeCliRecord Single() => Assert.Single(Runs()).Record;

	/// <summary>Waits until the fake has started <paramref name="count"/> times.</summary>
	public async Task<IReadOnlyList<FakeClaudeRun>> WaitForRunsAsync(int count, int seconds = 30)
	{
		var until = DateTime.UtcNow.AddSeconds(seconds);
		while (DateTime.UtcNow < until)
		{
			var runs = Runs();
			if (runs.Count >= count)
				return runs;
			await Task.Delay(100);
		}
		throw new TimeoutException($"The fake claude did not start {count} time(s).");
	}

	/// <summary>Everything the fake recorded as one text, for scans.</summary>
	public string AllRecordsText() => string.Concat(Directory.GetFiles(Dir, "record-*.json").Select(ReadShared));

	private static string ReadShared(string file)
	{
		for (var attempt = 0; ; attempt++)
		{
			try
			{
				using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
				using var reader = new StreamReader(stream);
				return reader.ReadToEnd();
			}
			catch (IOException) when (attempt < 20)
			{
				Thread.Sleep(50);
			}
		}
	}

	private static FakeCliRecord Read(string file)
	{
		using var doc = JsonDocument.Parse(ReadShared(file));
		var root = doc.RootElement;
		var env = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
		foreach (var property in root.GetProperty("env").EnumerateObject())
			env[property.Name] = property.Value.GetString() ?? "";
		return new FakeCliRecord(root.GetProperty("args").GetString() ?? "", env, root.GetProperty("found").GetBoolean());
	}

	public void Dispose()
	{
		// ISSUE.017: the fake's processes can hold files in the folder for a moment after the kill; retry the delete under a deadline.
		for (var attempt = 0; attempt < 40; attempt++)
		{
			try { Directory.Delete(Dir, recursive: true); return; }
			catch (IOException) { }
			catch (UnauthorizedAccessException) { }
			Thread.Sleep(250);
		}
	}
}

/// <summary>One recorded start of the fake <c>claude</c>.</summary>
internal sealed record FakeClaudeRun(FakeCliRecord Record);

/// <summary>A token registry that remembers every mint (and passes everything on).</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class RecordingTokenRegistry : IApiGatewayTokenRegistry
{
	private readonly ApiGatewayTokenRegistry _inner = new();

	public List<(string NodeId, string ModelId, string Token)> Minted { get; } = [];

	public string Mint(string nodeId, string modelId)
	{
		var token = _inner.Mint(nodeId, modelId);
		lock (Minted)
			Minted.Add((nodeId, modelId, token));
		return token;
	}

	public void Revoke(string token) => _inner.Revoke(token);

	public ApiGatewayGrant? Validate(string? token) => _inner.Validate(token);

	/// <summary>Waits for a token to be revoked (the process's exit event arrives a moment after its output ends).</summary>
	public async Task<bool> WaitRevokedAsync(string token, int seconds = 10)
	{
		var until = DateTime.UtcNow.AddSeconds(seconds);
		while (DateTime.UtcNow < until)
		{
			if (_inner.Validate(token) == null)
				return true;
			await Task.Delay(50);
		}
		return false;
	}
}

/// <summary>A key store that fails the test when a key value is read: the launch path must only ask whether a key exists.</summary>
/// <remarks>Created by Claude</remarks>
internal sealed class ReadTrapKeyStore(IApiKeyStore inner) : IApiKeyStore
{
	public int Loads { get; private set; }

	public IReadOnlyList<string> ListNames() => inner.ListNames();
	public bool Exists(string name) => inner.Exists(name);

	public string? Load(string name)
	{
		Loads++;
		return inner.Load(name);
	}

	public void Save(string name, string value) => inner.Save(name, value);
	public bool Delete(string name) => inner.Delete(name);

	public Task<ApiKeyStoreResponse> GetAuthorizedAsync(string name, string url, CancellationToken cancellationToken) =>
		inner.GetAuthorizedAsync(name, url, cancellationToken);
}
