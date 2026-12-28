using System.Text.Json;

namespace ShieldBreaker.Host;

/// <summary>
/// Translates Claude Code in its stream-json mode: one process per conversation, one JSON object per line. Claude
/// Code asks over the same lines before a tool that its permission mode doesn't allow. Without a store, no
/// conversation is remembered.
/// </summary>
internal sealed class ClaudeCodeAdapter(AgentTransportFactory start, ClaudeSessionStore? saved = null) : IAgentAdapter
{
    public AgentKind Kind => AgentKind.ClaudeCode;

    /// <summary>Only the conversations that this Host opened, because Claude Code has no command that lists them.</summary>
    public Task<IReadOnlyList<SavedAgentSession>> ListSaved(AgentDefinition agent, string folder, CancellationToken stop) =>
        Task.FromResult(saved?.List(folder) ?? []);

    public IAgentConnection Open(AgentDefinition agent, string folder, string? savedId, IAgentSink sink)
    {
        // The ID becomes a command line argument, so only the form that Claude Code uses is accepted.
        if (savedId is not null && !Guid.TryParseExact(savedId, "D", out _))
            throw new InvalidOperationException("Not a Claude Code conversation ID.");
        string id = savedId ?? Guid.NewGuid().ToString();
        var connection = new Connection(folder, id, savedId is not null, saved, sink);
        string[] arguments =
        [
            "-p", "--input-format", "stream-json", "--output-format", "stream-json", "--verbose",
            "--permission-prompt-tool", "stdio",
            "--permission-mode", agent.Access == AgentAccess.Write ? "acceptEdits" : "manual",
            savedId is null ? "--session-id" : "--resume", id
        ];
        connection.Attach(start(new(agent.Program, arguments, folder), connection.Receive, connection.Exit));
        return connection;
    }

    private sealed class Connection(string folder, string id, bool resumed, ClaudeSessionStore? saved, IAgentSink sink)
        : IAgentConnection
    {
        private const string InitializeId = "init";
        private const int TitleChars = 80;
        private static readonly JsonElement NoInput = JsonSerializer.SerializeToElement(new { });

        private readonly Lock gate = new();
        // The input of each tool that waits for an answer. An allow sends it back unchanged.
        private readonly Dictionary<string, JsonElement> approvals = new(StringComparer.Ordinal);
        private readonly HashSet<string> askedIds = new(StringComparer.Ordinal);
        private readonly HashSet<string> toolIds = new(StringComparer.Ordinal);
        private readonly ClaudeEdits edits = new(path => Relative(folder, path));
        private IAgentTransport? transport;
        private string? heldPrompt;
        private bool ready;
        private bool running;
        private bool interrupting;
        private bool closed;
        private int interrupts;

        internal void Attach(IAgentTransport opened)
        {
            lock (gate)
            {
                transport = opened;
                // The program can end or fail before the factory returns.
                if (closed) opened.Dispose();
                else Send(new { type = "control_request", request_id = InitializeId, request = new { subtype = "initialize" } });
            }
        }

        public void Prompt(string text)
        {
            lock (gate)
            {
                if (closed) return;
                running = true;
                interrupting = false;
                edits.Clear();
                if (ready) SendPrompt(text);
                else heldPrompt = text;
            }
        }

        public void Interrupt()
        {
            lock (gate)
            {
                if (closed || !running) return;
                if (heldPrompt is null)
                {
                    interrupting = true;
                    Send(new
                    {
                        type = "control_request",
                        request_id = $"interrupt-{++interrupts}",
                        request = new { subtype = "interrupt" }
                    });
                    return;
                }
                // The program never saw the prompt, so the turn ends here.
                heldPrompt = null;
                running = false;
            }
            sink.TurnEnded(AgentTurn.Interrupted);
        }

        public void Answer(string approvalId, bool allow)
        {
            lock (gate)
            {
                if (closed || !approvals.Remove(approvalId, out var input)) return;
                object decision = allow
                    ? new { behavior = "allow", updatedInput = input }
                    : new { behavior = "deny", message = "Declined by the user." };
                Send(new
                {
                    type = "control_response",
                    response = new { subtype = "success", request_id = approvalId, response = decision }
                });
            }
        }

        public void Dispose()
        {
            lock (gate)
            {
                closed = true;
                approvals.Clear();
                heldPrompt = null;
                transport?.Dispose();
            }
        }

        /// <summary>Messages arrive one at a time. Unknown types and fields are ignored.</summary>
        internal void Receive(JsonElement message)
        {
            lock (gate)
                if (closed) return;
            switch (Text(message, "type"))
            {
                case "control_response":
                    Initialized(Field(message, "response"));
                    break;
                case "control_request":
                    Asked(message);
                    break;
                case "control_cancel_request":
                    Cancelled(Text(message, "request_id"));
                    break;
                case "assistant":
                    Answered(message);
                    break;
                case "user":
                    foreach (var change in edits.Returned(message)) sink.Changed(change);
                    break;
                case "result":
                    Finished(message);
                    break;
            }
        }

        internal void Exit(int? exitCode)
        {
            string[] open;
            lock (gate)
            {
                if (closed) return;
                closed = true;
                open = [.. approvals.Keys];
                approvals.Clear();
            }
            foreach (string approval in open) sink.ApprovalClosed(approval);
            if (!ready && exitCode is not (null or 0)) Forget();
            string error = ready ? "Claude Code stopped." : OpenError(null);
            sink.Exited(exitCode is null ? error : $"{error} Exit code {exitCode}.");
        }

        private void Initialized(JsonElement response)
        {
            if (ready || Text(response, "request_id") != InitializeId) return;
            if (Text(response, "subtype") != "success")
            {
                Refused(Text(response, "error"));
                return;
            }
            sink.Ready(id);
            lock (gate)
            {
                ready = true;
                if (heldPrompt is not null) SendPrompt(heldPrompt);
                heldPrompt = null;
            }
        }

        private void Asked(JsonElement message)
        {
            if (Text(message, "request_id") is not { } requestId) return;
            var request = Field(message, "request");
            if (Text(request, "subtype") != "can_use_tool" || Text(request, "tool_name") is not { } tool)
            {
                lock (gate)
                    Send(new
                    {
                        type = "control_response",
                        response = new { subtype = "error", request_id = requestId, error = "Not supported" }
                    });
                return;
            }
            var input = Field(request, "input");
            lock (gate)
            {
                if (!askedIds.Add(requestId)) return;
                approvals[requestId] = input.ValueKind == JsonValueKind.Object ? input.Clone() : NoInput;
            }
            // The sink may answer before this call returns.
            sink.RequestApproval(Approval(requestId, tool, input));
        }

        private void Cancelled(string? requestId)
        {
            lock (gate)
                if (requestId is null || !approvals.Remove(requestId)) return;
            sink.ApprovalClosed(requestId);
        }

        private void Answered(JsonElement message)
        {
            var content = Field(Field(message, "message"), "content");
            if (content.ValueKind != JsonValueKind.Array) return;
            // Subagents change files too.
            foreach (var block in content.EnumerateArray())
                if (Text(block, "type") == "tool_use") edits.Asked(block);
            // Subagents report their own steps. The main conversation reports what came of them.
            if (Text(message, "parent_tool_use_id") is not null) return;
            // The result repeats the text of a failed request, and it becomes the error of the turn.
            bool failed = Field(message, "error").ValueKind is not (JsonValueKind.Undefined or JsonValueKind.Null);
            foreach (var block in content.EnumerateArray())
            {
                string? type = Text(block, "type");
                if (type == "text" && !failed && Text(block, "text") is { } text)
                    sink.Event(AgentEventKind.Message, text);
                else if (type == "tool_use" && Text(block, "name") is { } name &&
                    (Text(block, "id") is not { } use || toolIds.Add(use)))
                    sink.Event(AgentEventKind.Activity, Activity(name, Field(block, "input")));
            }
        }

        private void Finished(JsonElement message)
        {
            // An expired sign-in, for example, reports success and is_error together.
            bool success = Text(message, "subtype") == "success" &&
                Field(message, "is_error").ValueKind != JsonValueKind.True;
            if (!ready)
            {
                if (!success) Refused(Reason(message));
                return;
            }
            bool interrupted;
            lock (gate)
            {
                if (!running) return;
                running = false;
                interrupted = interrupting;
            }
            // An edit without a result by now was not applied in this turn.
            edits.Clear();
            if (success)
            {
                // Saved first, so that the list holds the conversation when the turn is over.
                saved?.Save(id, folder);
                sink.TurnEnded(AgentTurn.Completed);
            }
            else if (interrupted) sink.TurnEnded(AgentTurn.Interrupted);
            else sink.TurnEnded(AgentTurn.Failed, Reason(message) ?? "Claude Code could not finish the turn.");
        }

        /// <summary>Ends a conversation that the program did not open.</summary>
        private void Refused(string? reason)
        {
            lock (gate)
            {
                if (closed) return;
                closed = true;
                transport?.Dispose();
            }
            Forget();
            sink.Exited(OpenError(reason));
        }

        /// <summary>A conversation that can't be continued leaves the list.</summary>
        private void Forget()
        {
            if (resumed) saved?.Remove(id);
        }

        private string OpenError(string? reason)
        {
            string error = resumed ? "Claude Code could not continue this conversation."
                : "Claude Code could not open the conversation.";
            return string.IsNullOrWhiteSpace(reason) ? error : $"{error} {reason}";
        }

        private void Send(object message) => transport?.Send(message);

        private void SendPrompt(string text) =>
            Send(new { type = "user", message = new { role = "user", content = text } });

        private string Activity(string tool, JsonElement input) => tool switch
        {
            "Bash" or "PowerShell" when Text(input, "command") is { } command => $"{tool}: {command}",
            "Edit" or "Write" or "Read" when Text(input, "file_path") is { } path => $"{tool}: {Relative(folder, path)}",
            _ => tool
        };

        /// <summary>The title names the tool and its target. The detail holds everything the tool would do.</summary>
        private AgentApproval Approval(string requestId, string tool, JsonElement input)
        {
            string? target = Text(input, "command");
            if (target is null &&
                (Text(input, "file_path") ?? Text(input, "notebook_path") ?? Text(input, "path")) is { } path)
                target = AgentApprovalText.ShortPath(folder, path);
            target ??= Text(input, "url");
            // Escaped before it is cut, so that nothing hidden ends the title.
            string title = target is null ? tool : Short($"{tool}: {AgentApprovalText.Escape(target)}");
            return new(requestId, title, ClaudeApproval.Detail(tool, input, target, folder));
        }

        private static string Relative(string folder, string path)
        {
            try
            {
                return Path.IsPathFullyQualified(path) ? Path.GetRelativePath(folder, path) : path;
            }
            catch (ArgumentException)
            {
                return path;
            }
        }

        private static string Short(string text)
        {
            int end = text.AsSpan().IndexOfAny('\r', '\n');
            string line = end < 0 ? text : text[..end];
            if (end < 0 && line.Length <= TitleChars) return line;
            int length = Math.Min(line.Length, TitleChars);
            if (length > 0 && char.IsHighSurrogate(line[length - 1])) length--;
            return line[..length] + "…";
        }

        private static string? Reason(JsonElement result)
        {
            if (Text(result, "result") is { } text && !string.IsNullOrWhiteSpace(text)) return text;
            var errors = Field(result, "errors");
            if (errors.ValueKind != JsonValueKind.Array) return null;
            string joined = string.Join('\n', errors.EnumerateArray()
                .Where(error => error.ValueKind == JsonValueKind.String).Select(error => error.GetString()));
            return string.IsNullOrWhiteSpace(joined) ? null : joined;
        }

        private static JsonElement Field(JsonElement element, string name) =>
            element.ValueKind == JsonValueKind.Object && element.TryGetProperty(name, out var field) ? field : default;

        private static string? Text(JsonElement element, string name) =>
            Field(element, name) is { ValueKind: JsonValueKind.String } field ? field.GetString() : null;
    }
}
