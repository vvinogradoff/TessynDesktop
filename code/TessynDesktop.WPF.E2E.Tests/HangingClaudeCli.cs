using System.Diagnostics;
using System.Text.Json;

namespace TessynDesktop.WPF.E2E.Tests;

/// <summary>One recorded start of <see cref="HangingClaudeCli"/>.</summary>
/// <param name="StartedUtc">When the fake started.</param>
/// <param name="Args">Its command line.</param>
/// <param name="Prompt">The whole prompt it read from stdin.</param>
/// <param name="Pid">Its PowerShell process id.</param>
/// <param name="Resume">The id after <c>--resume</c>, or null.</param>
/// <param name="SessionId">The conversation id it announced in its <c>init</c> event.</param>
/// <remarks>Created by Claude</remarks>
internal sealed record HangingClaudeRun(DateTime StartedUtc, string Args, string Prompt, int Pid, string? Resume, string SessionId);

/// <summary>
/// A stand-in <c>claude</c> for the daemon-level FR.36 E2E (TC.RCV.50, TC.RCV.51), used by the BUILT daemon host through the data root's <c>ClaudePath</c>.
/// Every start is recorded as <c>run-*.json</c> (command line, prompt, pid, start time); it announces an <c>init</c> event with a conversation id (the id after
/// <c>--resume</c> when there is one). What it does after that depends on markers in the prompt, and ONLY on a start that is not a <c>--resume</c> (so a resumed
/// turn always ends at once):
/// <list type="bullet">
/// <item><c>SPAWN-WORKER:&lt;name&gt;:&lt;prompt&gt;</c> calls the daemon's cmx MCP server <c>spawn_session</c> (token and url from the <c>--mcp-config</c> file) and so
/// waits for the worker's first turn, as a real supervisor does;</item>
/// <item><c>HANGHERE</c> never ends by itself (until it is killed);</item>
/// <item><c>ORPHAN-SECONDS:&lt;n&gt;</c> ends after n seconds and writes <c>orphan-ended.txt</c> (a UTC timestamp) just before its result.</item>
/// </list>
/// </summary>
/// <remarks>Created by Claude</remarks>
internal sealed class HangingClaudeCli : IDisposable
{
	private const string Script = """
		$dir = $PSScriptRoot
		$prompt = [Console]::In.ReadToEnd()
		$resume = $null; $mcp = $null
		for ($i = 0; $i -lt $args.Count; $i++) {
			if ($args[$i] -eq '--resume') { $resume = $args[$i + 1] }
			if ($args[$i] -eq '--mcp-config') { $mcp = $args[$i + 1] }
		}
		$sid = if ($resume) { $resume } else { [guid]::NewGuid().ToString() }
		$rec = @{ args = ($args -join ' '); prompt = $prompt; pid = $PID; startedUtc = [DateTime]::UtcNow.ToString('o'); sessionId = $sid; resume = $resume }
		$name = 'run-' + [DateTime]::UtcNow.Ticks + '-' + $PID
		$tmp = Join-Path $dir ($name + '.tmp')
		($rec | ConvertTo-Json -Depth 4) | Set-Content -Encoding UTF8 $tmp
		Move-Item $tmp (Join-Path $dir ($name + '.json'))
		$ErrorActionPreference = 'SilentlyContinue'
		# Like the real CLI the conversation is a transcript under <home>\projects\<slug of the working directory>\<id>.jsonl; the daemon only resumes (--resume) a conversation it finds there.
		$home1 = Join-Path ([Environment]::GetFolderPath('UserProfile')) '.claude'
		$cfgHome = if ($env:CLAUDE_CONFIG_DIR) { $env:CLAUDE_CONFIG_DIR } else { $home1 }
		$slug = ((Get-Location).Path.TrimEnd('\', '/') -replace '[^A-Za-z0-9-]', '-')
		$projDir = Join-Path (Join-Path $cfgHome 'projects') $slug
		New-Item -ItemType Directory -Force $projDir | Out-Null
		Set-Content -Path (Join-Path $projDir ($sid + '.jsonl')) '{"type":"user","message":{"role":"user","content":"x"}}'
		Write-Output ('{"type":"system","subtype":"init","session_id":"' + $sid + '"}')
		$text = 'ok'
		if (-not $resume) {
			if ($prompt -match 'SPAWN-WORKER:(\w+):(\S+)') {
				$cfg = Get-Content $mcp -Raw | ConvertFrom-Json
				$cmx = $cfg.mcpServers.cmx
				$token = $cmx.headers.'X-CMX-Token'
				$body = '{"jsonrpc":"2.0","id":1,"method":"tools/call","params":{"name":"spawn_session","arguments":{"name":"' + $Matches[1] + '","model":"haiku","prompt":"' + $Matches[2] + '"}}}'
				[System.Net.WebRequest]::DefaultWebProxy = $null
				try {
					$resp = Invoke-RestMethod -Method Post -Uri $cmx.url -Headers @{ 'X-CMX-Token' = $token } -ContentType 'application/json' -Body $body -TimeoutSec 900
					Set-Content (Join-Path $dir 'spawn-error.txt') ('response: ' + ($resp | ConvertTo-Json -Depth 6 -Compress))
					$text = 'spawned'
				} catch { $text = 'spawn failed'; Set-Content (Join-Path $dir 'spawn-error.txt') (($_ | Out-String) + ' url=' + $cmx.url + ' mcp=' + $mcp) }
			}
			elseif ($prompt -match 'HANGHERE') { Start-Sleep -Seconds 86400 }
			elseif ($prompt -match 'ORPHAN-SECONDS:(\d+)') {
				Start-Sleep -Seconds ([int]$Matches[1])
				Set-Content (Join-Path $dir 'orphan-ended.txt') ([DateTime]::UtcNow.ToString('o'))
			}
		}
		Write-Output ('{"type":"assistant","message":{"content":[{"type":"text","text":"' + $text + '"}]}}')
		Write-Output ('{"type":"result","subtype":"success","session_id":"' + $sid + '","usage":{"input_tokens":1,"output_tokens":1},"total_cost_usd":0.01}')
		""";

	public string Dir { get; } = Path.Combine(Path.GetTempPath(), "hangingclaude-" + Guid.NewGuid().ToString("N"));

	/// <summary>The path for the data root's <c>ClaudePath</c> setting.</summary>
	public string ClaudePath => Path.Combine(Dir, "fake-claude.cmd");

	/// <summary>When the orphan case's fake ended (null while it is still running).</summary>
	public DateTime? OrphanEndedUtc
	{
		get
		{
			var file = Path.Combine(Dir, "orphan-ended.txt");
			if (!File.Exists(file))
				return null;
			try { return DateTime.Parse(File.ReadAllText(file).Trim(), null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime(); }
			catch (IOException) { return null; }
			catch (FormatException) { return null; }
		}
	}

	public HangingClaudeCli()
	{
		Directory.CreateDirectory(Dir);
		File.WriteAllText(Path.Combine(Dir, "fake.ps1"), Script);
		File.WriteAllText(ClaudePath, "@powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0fake.ps1\" %*\r\n");
	}

	/// <summary>Every recorded start, oldest first.</summary>
	public IReadOnlyList<HangingClaudeRun> Runs()
	{
		var runs = new List<HangingClaudeRun>();
		foreach (var file in Directory.GetFiles(Dir, "run-*.json"))
		{
			try
			{
				using var doc = JsonDocument.Parse(File.ReadAllText(file));
				var root = doc.RootElement;
				var resume = root.TryGetProperty("resume", out var r) && r.ValueKind == JsonValueKind.String ? r.GetString() : null;
				runs.Add(new HangingClaudeRun(
					DateTime.Parse(root.GetProperty("startedUtc").GetString()!, null, System.Globalization.DateTimeStyles.RoundtripKind).ToUniversalTime(),
					root.GetProperty("args").GetString() ?? "", root.GetProperty("prompt").GetString() ?? "", root.GetProperty("pid").GetInt32(), resume,
					root.GetProperty("sessionId").GetString() ?? ""));
			}
			catch (IOException) { }
			catch (JsonException) { }
		}

		return [.. runs.OrderBy(run => run.StartedUtc)];
	}

	/// <summary>Stops every fake that is still running, with its children (a PC restart takes them too).</summary>
	public void KillAll()
	{
		foreach (var run in Runs())
		{
			try
			{
				using var process = Process.GetProcessById(run.Pid);
				// A reused pid is somebody else's process: only the one that started just before the fake wrote its record is ours.
				var started = process.StartTime.ToUniversalTime();
				if (started <= run.StartedUtc && started >= run.StartedUtc - TimeSpan.FromSeconds(60))
					process.Kill(entireProcessTree: true);
			}
			catch (ArgumentException) { }
			catch (InvalidOperationException) { }
			catch (System.ComponentModel.Win32Exception) { }
		}
	}

	public void Dispose()
	{
		KillAll();
		try { Directory.Delete(Dir, recursive: true); }
		catch (IOException) { }
		catch (UnauthorizedAccessException) { }
	}
}
