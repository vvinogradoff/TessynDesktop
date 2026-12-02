namespace TessynDesktop.Models;

/// <summary>Identifies whether a model is hosted by Anthropic, a local Ollama instance (FR.12.14), OpenAI through Codex (FR.33.2) or is an API model behind the daemon gateway (FR.34.9; wire value "api").</summary>
public enum ModelProvider { Anthropic, Ollama, OpenAI, Api }
