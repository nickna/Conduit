namespace ConduitLLM.Core.Models.Audio;

/// <summary>A complete SSE frame, including its terminating blank line, and any provider accounting evidence.</summary>
public sealed record AudioTranscriptionStreamEvent(string Frame, Usage? Usage = null, string? ErrorData = null);
