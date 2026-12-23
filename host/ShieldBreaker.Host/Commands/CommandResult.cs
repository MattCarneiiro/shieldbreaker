namespace ShieldBreaker.Host.Commands;

internal sealed record CommandResult(string? Message = null, bool ShouldExit = false);
