using System.Reflection;
using CL.Storage;
using CL.Storage.Configuration;
using CodeLogic;
using StorageHub.Agent;
using StorageHub.Ipc;
using StorageHub.Ipc.Windows;
using StorageHub.Agent.Scheduling;
using StorageHub.Agent.Sync;
using StorageHub.Agent.Transfers;
using StorageHub.Agent.Host;
using StorageHub.Agent.Windows;
using StorageHub.Application;
using StorageHub.Contracts.Ipc;
using StorageHub.Infrastructure.Windows;
using StorageHub.Persistence;
using StorageHub.Persistence.Connections;
using StorageHub.Persistence.Credentials;
using StorageHub.Persistence.Scheduling;
using StorageHub.Persistence.Sync;
using StorageHub.Persistence.Transfers;
using StorageHub.Persistence.Trust;
using StorageHub.Storage.CodeLogic;
using StorageHub.Sync;

// The one platform branch in this file. Everything below asks the platform rather than the
// operating system, so the composition is the same on both and CA1416 reports any line that
// forgets - which is how the twenty-two Windows assumptions that used to live here were found.
if (!OperatingSystem.IsWindows() && !OperatingSystem.IsLinux())
{
    Console.Error.WriteLine("The StorageHub agent runs on Windows and Linux.");
    return 3;
}

// The selection lives in AgentPlatforms, because the desktop needs the same answer and answering
// it twice is how the two came to disagree about the autostart entry's name.
if (!AgentPlatforms.TryCreate(out var agentPlatform, out var hostPlatform) ||
    agentPlatform is null || hostPlatform is null)
{
    Console.Error.WriteLine("The StorageHub agent runs on Windows and Linux.");
    return 3;
}

// The mode decides three things that must agree: where the data lives, what protects the vault, and
// which endpoint the desktop looks for. Resolving it through the platform keeps them from drifting
// apart - a service that picked the machine pipe but the user's data root would present an empty
// installation and fail every credential read.
AgentHostMode hostMode;
try
{
    hostMode = hostPlatform.ResolveHostMode(args);
}
catch (PlatformNotSupportedException error)
{
    Console.Error.WriteLine(error.Message);
    return 3;
}

var applicationVersion = GetApplicationVersion();
var shutdown = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var resolvedPaths = agentPlatform.ResolvePaths(hostMode);
var configuredStorageHubRoot = Environment.GetEnvironmentVariable(AgentHostLayout.DataRootVariable);
if (string.IsNullOrWhiteSpace(configuredStorageHubRoot))
{
    configuredStorageHubRoot = resolvedPaths.DataRoot;
}

// Refuse to start where something else already owns this machine's agent.
if (hostPlatform.DescribeStartupRefusal(hostMode) is { } refusal)
{
    Console.Error.WriteLine(refusal);
    return 4;
}

var normalEndpoint = agentPlatform.ResolveEndpoint(hostMode, AgentIpcChannel.Normal);
var secretEndpoint = agentPlatform.ResolveEndpoint(hostMode, AgentIpcChannel.Secret);

hostPlatform.AttachToServiceManager(hostMode, shutdown);

IAgentDataDirectory agentDataDirectory;
try
{
    agentDataDirectory = hostPlatform.AcquireDataDirectory(hostMode, configuredStorageHubRoot);
}
catch (AgentDataDirectoryException error)
{
    Console.Error.WriteLine($"StorageHub Agent data directory rejected: {error.Message}");
    return 1;
}

using var agentDataDirectoryLifetime = agentDataDirectory;
var storageHubRoot = agentDataDirectory.RootDirectory;
var agentRoot = agentDataDirectory.AgentDirectory;
// The platform owns what protects the vault, which mode decides. Composing it here rather than
// naming DPAPI at the call site is what lets the same line serve a Linux host once the composition
// root moves out of this Windows-only assembly.
// WithDataRoot rather than a with-expression on DataRoot alone: the runtime root was derived from
// the root the platform resolved first, and the leased directory is the one that is real.
var agentPaths = resolvedPaths.WithDataRoot(storageHubRoot);
var transferConfiguration = AgentTransferConfiguration.Load(
    Path.Combine(storageHubRoot, "Desktop"));
var startupProgress = new AgentStartupProgress(AgentStartupProgress.PathIn(agentPaths), applicationVersion);
startupProgress.Report(AgentStartupStages.Launched);
var runtimeSecretFileMaterializer = agentPlatform.CreateRuntimeSecretFileMaterializer(agentPaths);
try
{
    // Sweeping key material left by a previous run. Reported rather than thrown: the data
    // directory above says why it refused and exits with a code, and this failing with a stack
    // trace instead is the difference between a diagnosable start and a mystery -- which is
    // exactly how it read when the runtime root pointed at a directory owned by somebody else.
    // The data-root lock is already held, so nothing here can belong to a live agent: whatever a
    // crashed run left is plaintext key material, and waiting a day to remove it helps no one.
    _ = runtimeSecretFileMaterializer.ScavengeOrphans(TimeSpan.FromMinutes(1));
}
catch (Exception error) when (error is IOException or UnauthorizedAccessException)
{
    Console.Error.WriteLine(
        $"StorageHub Agent runtime directory rejected: {agentPaths.RuntimeSecretsDirectory}. {error.Message}");
    return 1;
}

var initialization = await CodeLogic.CodeLogic.InitializeAsync(options =>
{
    options.FrameworkRootPath = agentDataDirectory.FrameworkDirectory;
    options.ApplicationRootPath = agentRoot;
    options.AppVersion = applicationVersion;
    options.HandleShutdownSignals = false;
});

if (!initialization.Success || initialization.ShouldExit)
{
    Console.Error.WriteLine($"StorageHub Agent startup failed: {initialization.Message}");
    return 1;
}

startupProgress.Report(AgentStartupStages.Framework);
await Libraries.LoadAsync<StorageLibrary>();
// Until CL.Storage ships RuntimeOnly mode, disabling configured connections is
// the only safe bootstrap: runtime backends are registered by StorageHub and no
// provider credential is ever written through CodeLogic configuration.
var liveSettings = transferConfiguration.ToLiveSettings();
var storageSpeedLimits = new StorageSpeedLimits(
    liveSettings.TotalUploadBytesPerSecond,
    liveSettings.TotalDownloadBytesPerSecond);
Libraries.OverrideConfig<StorageConfig>("CL.Storage", "storage", config =>
{
    config.Enabled = false;
    // The desktop's total speed limits, shared by every connection. The library runs this again
    // each time its section is reloaded, which is how StorageSpeedLimits changes them while the
    // agent runs: from the values held there, never from anything written to disk.
    config.MaxTotalUploadBytesPerSecond = storageSpeedLimits.Upload;
    config.MaxTotalDownloadBytesPerSecond = storageSpeedLimits.Download;
});

// What the library says about its connections -- a retry, a dropped session, a new one opening --
// kept as the changes the connection cards and the activity log show. Subscribed before anything
// is registered, so the first outage is not missed.
var connectionLinks = new ConnectionLinkTracker();
var connectionLinkJournal = new ConnectionLinkJournal(connectionLinks);
using var connectionLinkFeed = new CodeLogicConnectionLinkFeed(CodeLogic.CodeLogic.GetEventBus(), connectionLinks);

var agentInstanceId = Guid.NewGuid();
AgentRuntimeCoordinator? coordinator = null;
var databaseOptions = new SqliteDatabaseOptions(
    Path.Combine(agentRoot, "storagehub.db"));
var databaseSubsystem = new DatabaseAgentSubsystem(databaseOptions);
using var vaultSubsystem = new SecretVaultAgentSubsystem(
    Path.Combine(agentRoot, "vault"),
    () => agentPlatform.CreateSecretProtector(hostMode, agentPaths));
var schedulerDatabase = new SingleWriterSqliteDatabase(databaseOptions);
var schedulerStore = new SqliteScheduledSyncJobStore(schedulerDatabase);
var scheduleManagementRepository = new SqliteSyncScheduleManagementRepository(schedulerDatabase);
var schedulerDispatchStore = new SqliteScheduledSyncDispatchStore(schedulerDatabase);
await using var schedulerSubsystem = new SchedulerAgentSubsystem(
    schedulerStore,
    new DurableScheduledSyncJobRunner(schedulerDispatchStore));
var transferDatabase = new SingleWriterSqliteDatabase(databaseOptions);
var transferStore = new SqliteTransferJobStore(transferDatabase);
var transferTrustStore = new SqliteTrustStore(transferDatabase);
var transferProfiles = new SqliteConnectionProfileRepository(databaseOptions);
// One connector for the subsystem, so a profile's registration -- and with it the storage
// library's listing snapshot and pooled session -- survives between calls instead of being
// rebuilt for each one.
await using var transferConnector = new SharedConnectionProfileConnector(
    () => new CodeLogicConnectionProfileConnector(
        new CodeLogicStorageSessionFactory(
            Libraries.Get<StorageLibrary>() ??
            throw new InvalidOperationException("CL.Storage is not configured.")),
        vaultSubsystem.Vault,
        transferTrustStore,
        runtimeSecretFileMaterializer,
        profileLookup: (id, cancellationToken) => transferProfiles.GetAsync(id, cancellationToken: cancellationToken)));
var transferEndpointConnector = new CodeLogicTransferEndpointConnector(
    transferProfiles,
    transferConnector.Get);
await using var transferQueueSubsystem = new TransferQueueAgentSubsystem(
    transferStore,
    transferEndpointConnector,
    new TransferQueueWorkerOptions
    {
        AdaptiveConcurrency = liveSettings.TransferLimits.Adaptive,
        MinimumConcurrency = liveSettings.TransferLimits.Minimum,
        MaximumConcurrency = liveSettings.TransferLimits.Maximum,
        PerConnectionConcurrency = liveSettings.TransferLimits.PerConnection
    },
    onInterrupted: profile => connectionLinks.Interrupted(profile, DateTimeOffset.UtcNow));
await using var storageCommands = new StorageIpcCommandService(
    databaseOptions,
    () => vaultSubsystem.Vault,
    runtimeSecretFileMaterializer,
    () => new CodeLogicStorageSessionFactory(
        Libraries.Get<StorageLibrary>() ??
        throw new InvalidOperationException("CL.Storage is not configured.")),
    links: connectionLinkJournal);
var profileCommands = new ConnectionProfileIpcCommandService(databaseOptions);
var groupCommands = new ConnectionGroupIpcCommandService(databaseOptions);
var keyStoreCommands = new KeyStoreIpcCommandService(
    new SqliteKeyStoreRepository(databaseOptions),
    () => vaultSubsystem.Vault);
var trustCommands = new ConnectionTrustIpcCommandService(databaseOptions);
var transferCommands = new TransferQueueIpcCommandService(
    transferStore,
    transferStore,
    transferQueueSubsystem);
// On every platform. Its import review is what files dropped in from Explorer, Nautilus or
// Dolphin go through, reading them and saying which are already there before anything is
// queued, as 1.x's did. Its Explorer drop half is only ever asked for on Windows, where the drop
// broker is; elsewhere nothing calls it.
IAgentIpcCommandHandler? shellTransferCommands = new ShellTransferIpcCommandService(
    transferStore,
    transferEndpointConnector,
    timeProvider: null,
    transferQueueSubsystem);
var syncProfiles = new SqliteSyncProfileRepository(transferDatabase);
var syncBaselines = new SqliteSyncBaselineStore(transferDatabase);
var syncPlans = new SqliteSyncPlanStore(transferDatabase);
var syncRuns = new SqliteSyncRunStore(transferDatabase);
var syncConflicts = new SqliteSyncConflictStore(transferDatabase);
await using var syncSharedConnector = new SharedConnectionProfileConnector(
    () => new CodeLogicConnectionProfileConnector(
        new CodeLogicStorageSessionFactory(
            Libraries.Get<StorageLibrary>() ??
            throw new InvalidOperationException("CL.Storage is not configured.")),
        vaultSubsystem.Vault,
        transferTrustStore,
        runtimeSecretFileMaterializer,
        profileLookup: (id, cancellationToken) => transferProfiles.GetAsync(id, cancellationToken: cancellationToken)));
var syncConnector = new CodeLogicSyncEndpointConnector(
    transferProfiles,
    syncSharedConnector.Get);
var syncOrchestration = new SyncOrchestrationService(
    syncProfiles,
    syncBaselines,
    syncPlans,
    syncRuns,
    syncConflicts,
    syncConnector);
var syncOutbox = new SqliteReliableOutboxStore(transferDatabase);
var syncExecution = new SqliteSyncExecutionStore(transferDatabase);
var syncAuditEvents = new SqliteAuditEventStore(transferDatabase);
var syncOutboxProcessor = new SyncOutboxEventProcessor(
    syncOrchestration,
    syncProfiles,
    syncPlans,
    syncExecution,
    syncConnector,
    syncAuditEvents);
await using var syncOutboxSubsystem = new SyncOutboxAgentSubsystem(
    syncOutbox,
    syncOutboxProcessor,
    new SyncOutboxWorkerOptions
    {
        AdaptiveConcurrency = liveSettings.AdaptiveConcurrency,
        MinimumConcurrency = liveSettings.MinimumConcurrency,
        MaximumConcurrency = liveSettings.MaximumSyncConcurrency
    });

// Settings the desktop changes while the agent runs, each handed to what runs by it. None stops
// anything under way: concurrency decides what starts next, and a speed limit reaches each
// transfer as it opens its stream.
using var liveSettingsHub = new AgentLiveSettingsHub(liveSettings);
liveSettingsHub.Add("transfer-concurrency", (settings, _) =>
{
    var (adaptive, minimum, maximum, perConnection) = settings.TransferLimits;
    transferQueueSubsystem.ApplyConcurrency(new TransferConcurrencyLimits(adaptive, minimum, maximum, perConnection));
    return ValueTask.FromResult(true);
});
liveSettingsHub.Add("sync-concurrency", (settings, _) =>
{
    syncOutboxSubsystem.ApplyConcurrency(
        settings.AdaptiveConcurrency,
        settings.MinimumConcurrency,
        settings.MaximumSyncConcurrency);
    return ValueTask.FromResult(true);
});
liveSettingsHub.Add(
    AgentSettingsIpcCommandService.SpeedLimitsConsumer,
    (settings, cancellationToken) => storageSpeedLimits.ApplyAsync(
        settings.TotalUploadBytesPerSecond,
        settings.TotalDownloadBytesPerSecond,
        cancellationToken));
var syncCommands = new SyncManagementIpcCommandService(
    syncProfiles,
    syncOrchestration,
    syncRuns,
    syncPlans,
    syncConflicts);
var scheduleCommands = new ScheduleManagementIpcCommandService(scheduleManagementRepository);
await using var objectInspectorCommands = new ObjectInspectorIpcCommandService(syncConnector);
var itemAttributeCommands = new ItemAttributeIpcCommandService(syncConnector);
// The FTP command console, from a pane on an FTP or FTPS connection: one command at a time, on a
// control connection of its own, with the saved account read from the vault here.
var ftpConsoleCommands = new FtpConsoleIpcCommandService(syncConnector);
// Compare folders, from the panes: a saved connection opened as sync opens it, or a folder on this
// PC approved as a transfer's would be.
await using var folderCompareCommands = new FolderCompareIpcCommandService(syncConnector);
// Leftover working files, from Tools: found in the folders the queue wrote to, and removed only
// when no unfinished transfer writes there and no sync is running.
using var stagingCleanupCommands = new StagingCleanupIpcCommandService(
    transferStore,
    syncConnector,
    () => syncOutboxSubsystem.ActiveCount);
await using var sshTerminalCommands = new SshTerminalIpcCommandService(
    transferProfiles,
    () => vaultSubsystem.Vault,
    transferTrustStore);
var requestHandler = new AgentIpcRequestHandler(
    () => CreateStatusSnapshot(
        coordinator,
        agentInstanceId,
        transferQueueSubsystem.ActiveExecutionCount,
        syncOutboxSubsystem.ActiveCount,
        applicationVersion),
    BuildCommandHandlers(
        storageCommands,
        profileCommands,
        groupCommands,
        keyStoreCommands,
        trustCommands,
        transferCommands,
        syncCommands,
        scheduleCommands,
        objectInspectorCommands,
        itemAttributeCommands,
        ftpConsoleCommands,
        folderCompareCommands,
        stagingCleanupCommands,
        sshTerminalCommands,
        new AgentControlIpcCommandService(
            () => shutdown.TrySetResult(),
            Environment.ProcessId),
        new AgentSettingsIpcCommandService(liveSettingsHub, transferQueueSubsystem, syncOutboxSubsystem),
        shellTransferCommands));
var ipc = new IpcServerSubsystem(
    agentPlatform.Transport,
    new IpcServerOptions
    {
        Endpoint = normalEndpoint,
        AgentVersion = applicationVersion,
        AgentInstanceId = agentInstanceId,
        // The desktop intentionally owns independent clients for workspaces, queue,
        // sync, settings, connection management, terminals, and status. Eight slots
        // caused healthy clients to look offline while idle forms retained sessions.
        MaxConcurrentClients = 64,
        RequestTimeout = TimeSpan.FromMinutes(2),
        SessionIdleTimeout = TimeSpan.FromMinutes(3)
    },
    agentPlatform.PeerAuthorizer,
    requestHandler.HandleSessionAsync);
var secretRequestHandler = new AgentSecretIpcRequestHandler(
    new SecretVaultIpcCommandService(() => vaultSubsystem.Vault));
var secretIpc = new IpcServerSubsystem(
    agentPlatform.Transport,
    new IpcServerOptions
    {
        Endpoint = secretEndpoint,
        AgentVersion = applicationVersion,
        AgentInstanceId = agentInstanceId,
        MaxConcurrentClients = 8,
        RequestTimeout = TimeSpan.FromSeconds(30),
        FrameKind = IpcFrameKind.Secret
    },
    agentPlatform.PeerAuthorizer,
    secretRequestHandler.HandleSessionAsync);
await using var runtimeCoordinator = new AgentRuntimeCoordinator(
    [
        ipc,
        secretIpc,
        databaseSubsystem,
        vaultSubsystem,
        transferQueueSubsystem,
        syncOutboxSubsystem,
        schedulerSubsystem
    ]);
coordinator = runtimeCoordinator;
runtimeCoordinator.Progress = startupProgress.Report;
CodeLogic.CodeLogic.RegisterApplication(new StorageHubApplication(runtimeCoordinator, applicationVersion));

try
{
    await CodeLogic.CodeLogic.ConfigureAsync();
    await CodeLogic.CodeLogic.StartAsync();

    if (initialization.RunHealthCheck || args.Contains("--health", StringComparer.OrdinalIgnoreCase))
    {
        var report = await CodeLogic.CodeLogic.GetHealthAsync();
        Console.WriteLine(report.ToConsoleString());
        return report.IsHealthy ? 0 : 2;
    }

    if (args.Contains("--run-once", StringComparer.OrdinalIgnoreCase))
    {
        Console.WriteLine("StorageHub Agent initialized successfully.");
        return 0;
    }

    Console.WriteLine("StorageHub Agent is running. Press Ctrl+C to stop.");
    Console.CancelKeyPress += (_, eventArgs) =>
    {
        eventArgs.Cancel = true;
        shutdown.TrySetResult();
    };

    await shutdown.Task.ConfigureAwait(false);
    return 0;
}
catch (Exception error)
{
    Console.Error.WriteLine($"StorageHub Agent failed: {error.GetType().Name}");
    return 1;
}
finally
{
    await CodeLogic.CodeLogic.StopAsync();
}

/// <summary>
/// Composes the handlers, leaving out any the platform does not have.
/// </summary>
/// <remarks>
/// Only the Explorer drop broker is optional today. Registering a stub that reports failure would
/// be worse than not registering it: the desktop asks the agent what it supports, and a handler
/// that answers is a handler that exists.
/// </remarks>
static CompositeAgentIpcCommandHandler BuildCommandHandlers(params IAgentIpcCommandHandler?[] handlers) =>
    new([.. handlers.Where(handler => handler is not null).Select(handler => handler!)]);

static string GetApplicationVersion()
{
    var assembly = Assembly.GetExecutingAssembly();
    var informationalVersion = assembly
        .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
        .InformationalVersion;
    if (!string.IsNullOrWhiteSpace(informationalVersion))
    {
        var metadataSeparator = informationalVersion.IndexOf('+', StringComparison.Ordinal);
        return metadataSeparator < 0
            ? informationalVersion
            : informationalVersion[..metadataSeparator];
    }

    return assembly.GetName().Version?.ToString(3) ?? "0.1.0";
}

static AgentStatusSnapshot CreateStatusSnapshot(
    AgentRuntimeCoordinator? coordinator,
    Guid agentInstanceId,
    int activeTransfers,
    int activeSyncRuns,
    string agentVersion)
{
    var state = coordinator?.State switch
    {
        ApplicationOperationalState.Ready => AgentLifecycleState.Ready,
        ApplicationOperationalState.RecoveryOnly => AgentLifecycleState.Degraded,
        ApplicationOperationalState.Faulted => AgentLifecycleState.Faulted,
        ApplicationOperationalState.Stopping or ApplicationOperationalState.Stopped => AgentLifecycleState.Stopping,
        _ => AgentLifecycleState.Starting
    };

    return new AgentStatusSnapshot(
        agentInstanceId,
        state,
        DateTimeOffset.UtcNow,
        ActiveTransfers: activeTransfers,
        ActiveSyncRuns: activeSyncRuns,
        coordinator?.HealthMessage,
        agentVersion);
}
