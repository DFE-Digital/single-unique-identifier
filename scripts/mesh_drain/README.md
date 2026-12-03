# MESH Mailbox Drain (INT / Sandbox Only)

`drain.cs` acknowledges all messages currently waiting in an NHS MESH **INT** (or local `mesh_sandbox`) mailbox without downloading or parsing their payloads.

Use this when a backlog has built up in INT (for example, while no supplier webhooks are registered) and the scheduled Notification Service job times out trying to read every message.

## Safety guards

- **INT / loopback only:** Hard-refuses any `MailboxBaseUrl` other than `msg.intspineservices.nhs.uk` or `localhost` / loopback. It cannot run against LIVE.
- **No payload downloads:** Lists message IDs via `GET /inbox` (v2 paged) and calls `PUT /inbox/{id}/status/acknowledged` directly. No PII is ever downloaded or logged.
- **Confirmation required:** Prompts you to type the mailbox ID before acknowledging anything (or use `--dry-run` to inspect the count only).

## Configuration

The script reuses `SUI.NotificationService.Mesh` (`NhsMeshConfig`) and shares `SUI.NotificationService`'s user-secrets ID, so if you already configured INT locally per `Apps/NotificationService/README.md`, no extra setup is needed.

You can supply `NhsMeshConfig` either via `dotnet user-secrets` (from `Apps/NotificationService/src/SUI.NotificationService`) or via environment variables:

```bash
export NhsMeshConfig__MailboxBaseUrl="https://msg.intspineservices.nhs.uk"
export NhsMeshConfig__MailboxId="<MAILBOX_ID>"
export NhsMeshConfig__MailboxPassword="<MAILBOX_PASSWORD>"
export NhsMeshConfig__SharedKey="<SHARED_KEY>"
export NhsMeshConfig__MailboxMTLSPfx="$(base64 -i <client.pfx>)"
export NhsMeshConfig__MailboxMTLSPfxPassword="<PFX_PASSWORD_IF_ANY>"
export NhsMeshConfig__MailboxRootCA="$(base64 -i <nhs-int-root.pem>)"
export NhsMeshConfig__MailboxIntermediateCA="$(base64 -i <nhs-int-intermediate.pem>)"
export NhsMeshConfig__AcceptLocalDevCert="false"
```

## Run against MESH INT

### On Linux

```bash
# 1. Check how many messages are waiting (acknowledges nothing)
dotnet run scripts/mesh_drain/drain.cs -- --dry-run

# 2. Drain the mailbox (prompts for mailbox ID confirmation)
dotnet run scripts/mesh_drain/drain.cs

# Or drain sequentially one message at a time (if NHS rate-limits parallel requests)
dotnet run scripts/mesh_drain/drain.cs -- --concurrency 1

# Or drain only a fixed number of messages (e.g. 50)
dotnet run scripts/mesh_drain/drain.cs -- --limit 50
```

### On macOS (via Linux Docker container)

On macOS, `.NET` fails the NHS INT TLS handshake with `RevocationStatusUnknown` because macOS checks OCSP only and `ocsp.nhs.uk` rejects INT certs (see `Apps/NotificationService/README.md`). Run the script inside the Linux .NET 10 SDK container so `.NET` falls back to NHS CRLs:

```bash
# Dry run (using ~/.microsoft/usersecrets from your host)
docker run --rm -it \
  -v "$PWD:/src" \
  -v "$HOME/.microsoft/usersecrets:/root/.microsoft/usersecrets:ro" \
  -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet run scripts/mesh_drain/drain.cs -- --dry-run

# Drain the mailbox
docker run --rm -it \
  -v "$PWD:/src" \
  -v "$HOME/.microsoft/usersecrets:/root/.microsoft/usersecrets:ro" \
  -w /src \
  mcr.microsoft.com/dotnet/sdk:10.0 \
  dotnet run scripts/mesh_drain/drain.cs -- --concurrency 8
```

If using environment variables instead of user secrets, pass them with `--env-file <file>` (never commit the env file).

## Test locally against `mesh_sandbox`

```bash
docker compose up -d --wait mesh_sandbox
dotnet pwsh ./scripts/send-mesh-test-message.ps1
dotnet run scripts/mesh_drain/drain.cs -- --sandbox --dry-run
dotnet run scripts/mesh_drain/drain.cs -- --sandbox
```
