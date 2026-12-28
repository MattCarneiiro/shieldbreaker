# System tests

Reserve this directory for cross-component tests with synthetic data. Record hardware conditions separately.

## Integration tests

They live in [`host/ShieldBreaker.Host.Tests/Integration`](../host/ShieldBreaker.Host.Tests/Integration). They assemble the Host the same way as `Program.cs`, with a temporary configuration folder, a free port, a pairing made in memory and the real console. A test client talks to it over mutual TLS.

Keys, application launches, scripts, Docker, WSL, VS Code, Git and the agents are fakes. Tasks run real batch files in a temporary project.

| Test | Covers |
| --- | --- |
| `SessionTests` | A full paired session, and every registered request without its grant, with its grant and malformed |
| `ContractTests` | Every message in [`contracts/v1`](../contracts/README.md) against the Host: status, field names and JSON types |
| `FlowTests` | From a project to a task, its output and its result, and an agent session with approval and changes |
| `BrokenConfigurationTests` | A broken configuration file gives one warning, without paths or content |
| `StopTests` | Exiting the Host ends the session and the processes of a task and an agent |

On Android, [`ContractCoverageTest`](../client/app/src/test/java/io/github/mattcarneiiro/shieldbreaker/ContractCoverageTest.kt) fails when no client test refers to a contract example. It checks the reference, not what the test asserts.

Run the Host integration tests from the repository root.

```powershell
dotnet test host/ShieldBreaker.slnx -c Release --filter "FullyQualifiedName~Integration"
```

[`Test-All.ps1`](../scripts/README.md#run-all-tests) runs every test of both sides.

## What only the device covers

- Real keyboard and media keys, application launches and foreground detection.
- Real Docker, WSL, VS Code, Git, Codex and Claude Code.
- The tablet screens and touch.
- USB and Wi-Fi on hardware, first pairing and the Windows firewall.

[Project overview](../README.md)
