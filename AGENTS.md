# ShieldBreaker engineering rules

MattCarneiiro owns product decisions, technical review, acceptance and merges. Codex implements the approved scope. Silence and understanding never count as approval.

- Start with the knowledge repository's INDEX.md, STATUS.md and active task. Read only relevant evidence. One active feature across both repositories, including review. Never start the next feature automatically.
- Use English for project artifacts and Portuguese for conversation. Cover one topic at a time. For programming, explain a concept, show code, wait for the maintainer's explanation, check it and correct gaps before advancing. Skip exercises for infrastructure and Git.
- Gate 1. Present scope, exclusions, dependencies, alternatives, design, execution flow, file list, proposed code and interfaces, risks, rationale, tests and acceptance criteria. Wait for explicit approval before implementation.
- Gate 2. Present the complete diff, responsibilities, flow, test results, limitations and applicable PRs. Wait for human review and approval.
- Gate 3. Perform approved functional checks, including real hardware where needed. Show evidence and unmet criteria. Wait for explicit acceptance. Only the maintainer merges. Mark Done after integration.
- Review the initial documentation skeleton before the first commit. Thereafter use one branch and one PR per affected repository per feature. No direct main development, force pushes, automatic merges or visibility changes.
- Keep original diagnostics outside Git. Never publish private data, identifiers, credentials, raw logs or proprietary firmware. Obtain explicit authorization before installing tools or changing the device.

Keep the host in control of remote operations. Keep third-party secrets on the host. Treat stack choices as proposals until validated.
