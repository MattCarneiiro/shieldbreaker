# Communication contracts

## Version 1 · Handshake

The client sends [hello](v1/hello.json). The host replies with [hello_ack](v1/hello_ack.json) using the same requestId. An acknowledgement confirms only that the host understands version 1. It grants no permissions.

Each message is one UTF-8 JSON object matching the [handshake schema](v1/handshake.schema.json). Use a fresh lowercase UUID v4 for each request. Match replies to an outstanding request on the same connection. Discard unexpected, repeated or mismatched replies. Reject duplicate JSON keys before validation. Reject unknown versions, types and fields without invoking any action.

The schema validates individual messages. Direction, request matching, duplicate keys and connection state require runtime checks. Transport, pairing and authentication are separate work. Never send commands, secrets or device identifiers in a handshake.

## USB framing

Use client 0.3.0 and the matching Host with [Test USB](../scripts/README.md). Each direction carries a four-byte big-endian length followed by exactly that many UTF-8 bytes. The length excludes the header and must be between 1 and 1024. Use no byte order mark. Encode the version as the integer token `1`. Both endpoints enforce that spelling in addition to the schema.

Read one request and one reply per connection. Close without a reply on invalid input. The client checks only the first reply, then closes even if it was invalid. No fallback to the 0.2.0 binary probe is supported.

## Offline check

From this directory in PowerShell 7.5 or later, run the following checks. Both examples should return true. Changing version to 2 should return false.

```powershell
Test-Json -Path v1/hello.json -SchemaFile v1/handshake.schema.json
Test-Json -Path v1/hello_ack.json -SchemaFile v1/handshake.schema.json
$message = Get-Content v1/hello.json -Raw | ConvertFrom-Json
$message.version = 2
Test-Json -Json ($message | ConvertTo-Json) -SchemaFile v1/handshake.schema.json -ErrorAction SilentlyContinue
```

[Project overview](../README.md)
