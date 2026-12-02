#!/usr/bin/env dotnet
#:project ../../Apps/NotificationService/src/SUI.NotificationService.Mesh/SUI.NotificationService.Mesh.csproj
#:package Microsoft.Extensions.Hosting@10.0.10
#:package System.CommandLine@2.0.15
#:property UserSecretsId=5d9a4f52-6e63-4e99-866d-8a22ce16d783
#:property PublishAot=false

// Acknowledges all messages currently waiting in an NHS MESH INT (or local sandbox) mailbox
// without downloading or parsing message bodies. Reuses SUI.NotificationService.Mesh for mTLS,
// NHSMESH HMAC authentication, v2 inbox paging, and transient retries.
//
// See README.md in this folder for setup and Docker usage on macOS.

using System.CommandLine;
using System.Diagnostics;
using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SUI.NotificationService.Application.Interfaces;
using SUI.NotificationService.Mesh;
using SUI.NotificationService.Mesh.Configuration;

// Hard allowlist: this script must NEVER be able to target MESH LIVE.
const string IntMeshHost = "msg.intspineservices.nhs.uk";
const int MinConcurrency = 1;
const int MaxConcurrency = 20;
const int ProgressInterval = 50;

var dryRunOption = new Option<bool>("--dry-run")
{
    Description = "Count messages in the mailbox without acknowledging any.",
};

var sandboxOption = new Option<bool>("--sandbox")
{
    Description = "Use local mesh_sandbox defaults (https://localhost:8700, mailbox X26ABC1).",
};

var concurrencyOption = new Option<int>("--concurrency")
{
    Description = $"Number of concurrent acknowledge requests ({MinConcurrency}-{MaxConcurrency}).",
    DefaultValueFactory = _ => 8,
};

var limitOption = new Option<int?>("--limit")
{
    Description = "Maximum number of messages to acknowledge (omit to drain all).",
};

var synchronousOption = new Option<bool>("--synchronous", "--sync")
{
    Description =
        "Acknowledge messages sequentially one at a time instead of in parallel (ignores --concurrency).",
};

var rootCommand = new RootCommand(
    "Drain messages from an NHS MESH INT (or local sandbox) mailbox by acknowledging them directly."
)
{
    dryRunOption,
    sandboxOption,
    concurrencyOption,
    limitOption,
    synchronousOption,
};

rootCommand.SetAction(
    async (parseResult, cancellationToken) =>
    {
        var dryRun = parseResult.GetValue(dryRunOption);
        var useSandbox = parseResult.GetValue(sandboxOption);
        var concurrency = parseResult.GetValue(concurrencyOption);
        var limit = parseResult.GetValue(limitOption);
        var synchronous = parseResult.GetValue(synchronousOption);

        if (concurrency < MinConcurrency || concurrency > MaxConcurrency)
        {
            Console.Error.WriteLine(
                $"--concurrency must be between {MinConcurrency} and {MaxConcurrency}."
            );
            return 1;
        }

        if (limit is <= 0)
        {
            Console.Error.WriteLine("--limit must be at least 1.");
            return 1;
        }

        return await RunDrainAsync(
            dryRun,
            useSandbox,
            concurrency,
            limit,
            synchronous,
            cancellationToken
        );
    }
);

return await rootCommand.Parse(args).InvokeAsync();

static async Task<int> RunDrainAsync(
    bool dryRun,
    bool useSandbox,
    int concurrency,
    int? limit,
    bool synchronous,
    CancellationToken cancellationToken
)
{
    var builder = Host.CreateEmptyApplicationBuilder(new HostApplicationBuilderSettings());

    if (useSandbox)
    {
        builder.Configuration.AddInMemoryCollection(
            new Dictionary<string, string?>
            {
                [$"{NhsMeshConfig.SectionName}:{nameof(NhsMeshConfig.MailboxBaseUrl)}"] =
                    "https://localhost:8700",
                [$"{NhsMeshConfig.SectionName}:{nameof(NhsMeshConfig.MailboxId)}"] = "X26ABC1",
                [$"{NhsMeshConfig.SectionName}:{nameof(NhsMeshConfig.MailboxPassword)}"] =
                    "password",
                [$"{NhsMeshConfig.SectionName}:{nameof(NhsMeshConfig.SharedKey)}"] = "TestKey",
                [$"{NhsMeshConfig.SectionName}:{nameof(NhsMeshConfig.AcceptLocalDevCert)}"] =
                    "true",
            }
        );
    }
    else
    {
        // Always load SUI.NotificationService's user secrets so running in Linux/Docker doesn't
        // depend on DOTNET_ENVIRONMENT=Development. Env vars (NhsMeshConfig__*) still override.
        builder.Configuration.AddUserSecrets(Assembly.GetExecutingAssembly(), optional: true);
    }

    builder.Configuration.AddEnvironmentVariables();

    builder.Logging.ClearProviders();
    builder.Logging.AddSimpleConsole(options =>
    {
        options.SingleLine = true;
        options.TimestampFormat = "HH:mm:ss ";
    });
    builder.Logging.SetMinimumLevel(LogLevel.Warning);

    builder.Services.AddMeshIntegration();

    using var host = builder.Build();

    NhsMeshConfig meshConfig;
    try
    {
        meshConfig = host.Services.GetRequiredService<IOptions<NhsMeshConfig>>().Value;
    }
    catch (OptionsValidationException ex)
    {
        Console.Error.WriteLine("Invalid NhsMeshConfig:");
        foreach (var failure in ex.Failures)
        {
            Console.Error.WriteLine($"  - {failure}");
        }
        return 1;
    }

    if (!IsAllowedTarget(meshConfig.MailboxBaseUrl, out var targetUri))
    {
        Console.Error.WriteLine(
            $"Refusing to run against '{meshConfig.MailboxBaseUrl}'. "
                + $"This script only allows MESH INT ({IntMeshHost}) or loopback (localhost)."
        );
        return 1;
    }

    var meshClient = host.Services.GetRequiredService<IMeshInboxClient>();

    Console.WriteLine($"Target:  {targetUri.GetLeftPart(UriPartial.Authority)}");
    Console.WriteLine($"Mailbox: {meshConfig.MailboxId}");
    Console.WriteLine("Listing inbox message IDs...");

    IReadOnlyList<string> messageIds;
    try
    {
        messageIds = await meshClient.GetMessageIdsAsync(cancellationToken);
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        Console.WriteLine("Cancelled while listing inbox.");
        return 2;
    }

    Console.WriteLine($"Found {messageIds.Count} message(s) in inbox.");

    var toAcknowledge =
        limit is { } max && max < messageIds.Count ? messageIds.Take(max).ToList() : messageIds;

    if (messageIds.Count == 0 || dryRun)
    {
        if (dryRun && messageIds.Count > 0)
        {
            var dryRunDetail =
                toAcknowledge.Count < messageIds.Count
                    ? $" Would acknowledge {toAcknowledge.Count} of {messageIds.Count} message(s)."
                    : string.Empty;
            Console.WriteLine($"Dry run complete.{dryRunDetail} No messages were acknowledged.");
        }
        return 0;
    }

    var countPrompt =
        toAcknowledge.Count < messageIds.Count
            ? $"{toAcknowledge.Count} of {messageIds.Count}"
            : $"all {messageIds.Count}";

    Console.Write(
        $"Type the mailbox ID ({meshConfig.MailboxId}) to acknowledge {countPrompt} message(s): "
    );
    var confirmation = Console.ReadLine()?.Trim();
    if (!string.Equals(confirmation, meshConfig.MailboxId, StringComparison.Ordinal))
    {
        Console.WriteLine("Confirmation did not match mailbox ID. Aborted.");
        return 0;
    }

    var acknowledged = 0;
    var failed = 0;
    var stopwatch = Stopwatch.StartNew();

    var modeDescription = synchronous ? "synchronous" : $"parallel, concurrency={concurrency}";
    Console.WriteLine($"Acknowledging {toAcknowledge.Count} message(s) ({modeDescription})...");

    async Task AcknowledgeOneAsync(string messageId, CancellationToken ct)
    {
        try
        {
            await meshClient.AcknowledgeMessageAsync(messageId, ct);
            var done = Interlocked.Increment(ref acknowledged);
            if (done % ProgressInterval == 0)
            {
                var currentFailed = Volatile.Read(ref failed);
                Console.WriteLine(
                    $"  Progress: {done}/{toAcknowledge.Count} acknowledged ({currentFailed} failed, {stopwatch.Elapsed:mm\\:ss})"
                );
            }
        }
        catch (Exception ex)
            when (ex is HttpRequestException or TimeoutException
                || (ex is TaskCanceledException && !ct.IsCancellationRequested)
            )
        {
            Interlocked.Increment(ref failed);
            Console.Error.WriteLine($"  Failed to acknowledge {messageId}: {ex.GetType().Name}");
        }
    }

    try
    {
        if (synchronous)
        {
            foreach (var messageId in toAcknowledge)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await AcknowledgeOneAsync(messageId, cancellationToken);
            }
        }
        else
        {
            await Parallel.ForEachAsync(
                toAcknowledge,
                new ParallelOptions
                {
                    MaxDegreeOfParallelism = concurrency,
                    CancellationToken = cancellationToken,
                },
                (messageId, ct) => new ValueTask(AcknowledgeOneAsync(messageId, ct))
            );
        }
    }
    catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
    {
        Console.WriteLine(
            $"Cancelled after {stopwatch.Elapsed:mm\\:ss}. Acknowledged: {acknowledged}, Failed: {failed}."
        );
        return 2;
    }

    stopwatch.Stop();
    Console.WriteLine(
        $"Done in {stopwatch.Elapsed:mm\\:ss}. Acknowledged: {acknowledged}, Failed: {failed}."
    );

    if (toAcknowledge.Count < messageIds.Count)
    {
        Console.WriteLine(
            $"Stopped at --limit {limit}. {messageIds.Count - acknowledged} message(s) remain from the initial listing."
        );
    }

    if (failed > 0)
    {
        Console.Error.WriteLine("Re-run the script to retry any remaining messages.");
        return 1;
    }

    return 0;
}

static bool IsAllowedTarget(string mailboxBaseUrl, out Uri uri)
{
    if (!Uri.TryCreate(mailboxBaseUrl, UriKind.Absolute, out uri!))
    {
        return false;
    }

    return uri.IsLoopback
        || string.Equals(uri.Host, IntMeshHost, StringComparison.OrdinalIgnoreCase);
}
