# Communication contracts

## Version 1 · Handshake

The client sends [hello](v1/hello.json). The host replies with [hello_ack](v1/hello_ack.json) using the same requestId. An acknowledgement confirms only that the host understands version 1. It grants no permissions.

Each message is one UTF-8 JSON object matching the [handshake schema](v1/handshake.schema.json). Use a fresh lowercase UUID v4 for each request. Match replies to an outstanding request on the same connection. Discard unexpected, repeated or mismatched replies. Reject duplicate JSON keys before validation. Reject unknown versions, types and fields without invoking any action.

The schema validates individual messages. Direction, request matching, duplicate keys and connection state require runtime checks. Transport, pairing and authentication are separate work. Never send commands, secrets or device identifiers in a handshake.

## Version 1 · Identify

Client 0.4.0 adds a separate [identify](v1/identify.json) request. Only **Identify** sends the installation UUID. The [reply](v1/identify_ack.json) carries the same request ID and an integer device number from 1 through 64. Never include the installation UUID in a hello, reply or log. See the [identity schema](v1/identity.schema.json).

Use distinct lowercase UUID v4 values for the fresh request ID and the stable installation ID. Reject duplicate fields before validation. Check direction, ID equality with the outstanding request, and integer spelling at runtime. The number applies only to the current Host run. A copied identifier can be replayed. Never grant access based on it.

## USB framing

Both exchanges use the [USB launcher](../scripts/README.md). Each direction carries a four-byte big-endian length followed by exactly that many UTF-8 bytes. The length excludes the header and must be between 1 and 1024. Use no byte order mark. Encode the version as the integer token `1`. Both endpoints enforce that spelling in addition to the schema.

For hello and identify, read one request and one reply per connection. Close without a reply on invalid input. The client checks only the first reply, then closes even if it was invalid. No fallback to the 0.2.0 binary probe is supported.

## Authenticated USB

Use [USB enrollment](../scripts/README.md) to pin one certificate at each endpoint over a trusted ADB connection. Enrollment uses no application protocol frames. The authenticated listener requires mutual TLS 1.2 before accepting a framed v1 request. **Verify** sends a fresh hello over that connection and checks its acknowledgement. A failed TLS handshake ends the attempt. Neither a device number nor an earlier successful diagnostic authorizes a connection.

## Authenticated Wi-Fi

The [Wi-Fi listener](../scripts/README.md) reuses both enrolled certificate pins, TLS 1.2 and the length prefix on TCP 38472. It supports hello and heartbeat. Enrollment and installation ID messages stay off the Wi-Fi path.

## Version 1 · Heartbeat

On either authenticated transport, the client can start with a [heartbeat](v1/heartbeat.json). The Host replies with [heartbeat_ack](v1/heartbeat_ack.json) and the same requestId. Only heartbeat requests may follow on this connection. Use the [schema](v1/heartbeat.schema.json) and the same framing, strict JSON and fresh request ID rules as hello. The plaintext USB listener rejects heartbeats.

The client waits five seconds after each matching reply before sending the next request. It allows three seconds to read a reply and keeps only one request outstanding. The Host allows 15 seconds after each reply for the next exchange. Reconnecting requires a new mutually authenticated connection and a fresh heartbeat. A heartbeat grants no authority to execute actions.

## Offline check

From this directory in PowerShell 7.5 or later, run the following checks. All six examples should return true. Changing version to 2 should return false.

```powershell
Test-Json -Path v1/hello.json -SchemaFile v1/handshake.schema.json
Test-Json -Path v1/hello_ack.json -SchemaFile v1/handshake.schema.json
Test-Json -Path v1/identify.json -SchemaFile v1/identity.schema.json
Test-Json -Path v1/identify_ack.json -SchemaFile v1/identity.schema.json
Test-Json -Path v1/heartbeat.json -SchemaFile v1/heartbeat.schema.json
Test-Json -Path v1/heartbeat_ack.json -SchemaFile v1/heartbeat.schema.json
$message = Get-Content v1/hello.json -Raw | ConvertFrom-Json
$message.version = 2
Test-Json -Json ($message | ConvertTo-Json) -SchemaFile v1/handshake.schema.json -ErrorAction SilentlyContinue
```

[Project overview](../README.md)
