using System.Collections.Immutable;
using System.Globalization;
using System.Net;
using System.Text.RegularExpressions;
using StorageHub.Domain.Identifiers;
using StorageHub.Security;

namespace StorageHub.Application.Connections;

public enum ConnectionProfileType
{
    Storage = 0,
    Client = 1
}

public enum ConnectionProviderKind
{
    Local = 1,
    S3 = 2,
    Ftp = 3,
    Ftps = 4,
    Sftp = 5,
    Ssh = 6,
    WebDav = 7,
    AzureBlob = 8,
    GoogleCloudStorage = 9,
    OpenStackSwift = 10
}

public enum TlsCertificatePolicy
{
    Unspecified = 0,
    SystemTrust = 1,
    Pinned = 2,
    TrustOnFirstUse = 3
}

public enum SshHostKeyPolicy
{
    Unspecified = 0,
    Pinned = 1,
    TrustOnFirstUse = 2
}

public enum FtpsTlsMode
{
    Explicit = 1,
    Implicit = 2
}

/// <summary>How an FTP server's directory listings are read. Auto asks the server and guesses.</summary>
public enum FtpListingFormat
{
    Auto = 0,
    MachineReadable = 1,
    Unix = 2,
    UnixAlternative = 3,
    Windows = 4,
    Vms = 5,
    IbmZos = 6,
    NonStop = 7
}

/// <summary>Who opens an FTP data connection: the client (passive, which works through NAT) or the server.</summary>
public enum FtpDataConnectionMode
{
    Passive = 0,
    Active = 1
}

/// <summary>
/// How a WebDAV server wants a user name and password presented. Basic sends them with every
/// request, which is why it needs HTTPS or an acknowledged plain-HTTP endpoint; the others answer
/// the server's challenge instead.
/// </summary>
public enum HttpCredentialScheme
{
    Basic = 1,
    Digest = 2,
    Ntlm = 3,
    Negotiate = 4
}

public enum SftpPrivateKeyFormat
{
    OpenSsh = 1,
    Pem = 2,
    Pkcs8 = 3,
    Putty = 4,
    SshCom = 5
}

public sealed record ConnectionDefaultPaths
{
    public ConnectionDefaultPaths(string? homePath = null, string? uploadPath = null, string? downloadPath = null)
    {
        HomePath = NormalizeOptional(homePath, nameof(homePath));
        UploadPath = NormalizeOptional(uploadPath, nameof(uploadPath));
        DownloadPath = NormalizeOptional(downloadPath, nameof(downloadPath));
    }

    public string? HomePath { get; }
    public string? UploadPath { get; }
    public string? DownloadPath { get; }

    private static string? NormalizeOptional(string? value, string parameterName)
    {
        var normalized = value?.Trim();
        if (normalized?.Length > 2_048)
        {
            throw new ArgumentOutOfRangeException(parameterName, "A default path cannot exceed 2,048 characters.");
        }

        if (normalized is not null && (normalized.Any(char.IsControl) ||
            normalized.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(static part => part == "..")))
        {
            throw new ArgumentException("A default path cannot contain control characters or parent traversal.", parameterName);
        }

        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}

public sealed record ConnectionProfileMetadata
{
    private static readonly Regex AccentColorPattern = new(
        "^#[0-9A-Fa-f]{6}$",
        RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    public ConnectionProfileMetadata(
        string displayName,
        string? folderPath = null,
        IEnumerable<string>? tags = null,
        bool isFavorite = false,
        ConnectionDefaultPaths? defaultPaths = null,
        string? iconKey = null,
        string? accentColor = null,
        string? notes = null,
        Guid? groupId = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(displayName);
        var normalizedName = displayName.Trim();
        if (normalizedName.Length > 128)
        {
            throw new ArgumentOutOfRangeException(nameof(displayName), "The display name cannot exceed 128 characters.");
        }
        if (normalizedName.Any(char.IsControl))
        {
            throw new ArgumentException("The display name cannot contain control characters.", nameof(displayName));
        }

        DisplayName = normalizedName;
        FolderPath = NormalizeOptional(folderPath, 512, nameof(folderPath));
        Tags = NormalizeTags(tags);
        IsFavorite = isFavorite;
        DefaultPaths = defaultPaths ?? new ConnectionDefaultPaths();
        IconKey = NormalizeOptional(iconKey, 64, nameof(iconKey));
        AccentColor = NormalizeAccentColor(accentColor);
        Notes = NormalizeOptional(notes, 4_096, nameof(notes), allowLayoutControls: true);
        GroupId = groupId == Guid.Empty ? null : groupId;
    }

    public string DisplayName { get; }
    public string? FolderPath { get; }
    public ImmutableArray<string> Tags { get; }
    public bool IsFavorite { get; }
    public ConnectionDefaultPaths DefaultPaths { get; }
    public string? IconKey { get; }
    public string? AccentColor { get; }
    public string? Notes { get; }

    /// <summary>
    /// The connection group it is filed in, or null for Ungrouped. The group is the agent's own
    /// record (<see cref="ConnectionGroup"/>), so this is a reference and nothing more: a group that
    /// is deleted takes its connections back to Ungrouped rather than taking them with it.
    /// </summary>
    public Guid? GroupId { get; init; }

    private static ImmutableArray<string> NormalizeTags(IEnumerable<string>? tags)
    {
        if (tags is null)
        {
            return [];
        }

        var normalized = tags
            .Select(static tag => tag?.Trim() ?? string.Empty)
            .Where(static tag => tag.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToImmutableArray();
        if (normalized.Length > 64 || normalized.Any(static tag => tag.Length > 64))
        {
            throw new ArgumentOutOfRangeException(nameof(tags), "At most 64 tags of 64 characters are allowed.");
        }
        if (normalized.Any(static tag => tag.Any(char.IsControl)))
        {
            throw new ArgumentException("Tags cannot contain control characters.", nameof(tags));
        }

        return normalized;
    }

    private static string? NormalizeAccentColor(string? accentColor)
    {
        var normalized = NormalizeOptional(accentColor, 7, nameof(accentColor));
        if (normalized is not null && !AccentColorPattern.IsMatch(normalized))
        {
            throw new ArgumentException("The accent color must use #RRGGBB notation.", nameof(accentColor));
        }

        return normalized?.ToUpperInvariant();
    }

    private static string? NormalizeOptional(
        string? value,
        int maximumLength,
        string parameterName,
        bool allowLayoutControls = false)
    {
        var normalized = value?.Trim();
        if (normalized?.Length > maximumLength)
        {
            throw new ArgumentOutOfRangeException(parameterName, $"The value cannot exceed {maximumLength} characters.");
        }

        if (normalized is not null && normalized.Any(character => char.IsControl(character) &&
            (!allowLayoutControls || character is not '\r' and not '\n' and not '\t')))
        {
            throw new ArgumentException("The value contains unsupported control characters.", parameterName);
        }

        return string.IsNullOrEmpty(normalized) ? null : normalized;
    }
}

public sealed record ConnectionRetryPolicy
{
    public ConnectionRetryPolicy(int maximumAttempts, TimeSpan initialDelay, TimeSpan maximumDelay)
    {
        if (maximumAttempts is < 0 or > 20)
        {
            throw new ArgumentOutOfRangeException(nameof(maximumAttempts));
        }

        if (initialDelay < TimeSpan.Zero || initialDelay > TimeSpan.FromMinutes(5))
        {
            throw new ArgumentOutOfRangeException(nameof(initialDelay));
        }

        if (maximumDelay < initialDelay || maximumDelay > TimeSpan.FromHours(1))
        {
            throw new ArgumentOutOfRangeException(nameof(maximumDelay));
        }

        MaximumAttempts = maximumAttempts;
        InitialDelay = initialDelay;
        MaximumDelay = maximumDelay;
    }

    public int MaximumAttempts { get; }
    public TimeSpan InitialDelay { get; }
    public TimeSpan MaximumDelay { get; }
}

/// <summary>
/// A proxy a connection is routed through: an HTTP proxy (CONNECT) or a SOCKS4 or SOCKS5 one, with
/// an optional sign-in whose password is kept in the vault like any other connection secret.
/// </summary>
/// <remarks>
/// HTTPS is accepted here so a stored profile that names one still loads, but no provider can speak
/// TLS to a proxy, so the connector refuses it rather than silently connecting in the clear.
/// </remarks>
public sealed record ConnectionProxy
{
    private const int MaximumUsernameLength = 256;

    public ConnectionProxy(Uri endpoint, string? username = null, SecretReference? passwordReference = null)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        if (!endpoint.IsAbsoluteUri || endpoint.Scheme is not ("http" or "https" or "socks4" or "socks5"))
        {
            throw new ArgumentException(
                "The proxy must be an absolute HTTP, HTTPS, SOCKS4, or SOCKS5 URI.",
                nameof(endpoint));
        }

        if (!string.IsNullOrEmpty(endpoint.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Query) ||
            !string.IsNullOrEmpty(endpoint.Fragment) ||
            endpoint.AbsolutePath is not ("" or "/"))
        {
            throw new ArgumentException(
                "Proxy endpoints cannot contain credentials, query parameters, fragments, or paths; " +
                "give the user name and password separately.",
                nameof(endpoint));
        }

        if (endpoint.IsDefaultPort && endpoint.Scheme is "socks4" or "socks5")
        {
            throw new ArgumentException("A SOCKS proxy needs its port.", nameof(endpoint));
        }

        var normalizedUsername = string.IsNullOrWhiteSpace(username) ? null : username.Trim();
        if (normalizedUsername is { Length: > MaximumUsernameLength } ||
            normalizedUsername?.Any(char.IsControl) == true)
        {
            throw new ArgumentException("The proxy user name is too long or contains control characters.", nameof(username));
        }

        if (passwordReference is not null && normalizedUsername is null)
        {
            throw new ArgumentException("A proxy password needs a user name.", nameof(passwordReference));
        }

        if (passwordReference is not null && endpoint.Scheme == "socks4")
        {
            throw new ArgumentException("SOCKS4 has no passwords; use SOCKS5 to sign in.", nameof(passwordReference));
        }

        Endpoint = endpoint;
        Username = normalizedUsername;
        PasswordReference = passwordReference;
    }

    public Uri Endpoint { get; }
    public string? Username { get; }
    public SecretReference? PasswordReference { get; }
}

public sealed record ConnectionBandwidthLimits
{
    public ConnectionBandwidthLimits(long? uploadBytesPerSecond, long? downloadBytesPerSecond)
    {
        Validate(uploadBytesPerSecond, nameof(uploadBytesPerSecond));
        Validate(downloadBytesPerSecond, nameof(downloadBytesPerSecond));
        UploadBytesPerSecond = uploadBytesPerSecond;
        DownloadBytesPerSecond = downloadBytesPerSecond;
    }

    public long? UploadBytesPerSecond { get; }
    public long? DownloadBytesPerSecond { get; }

    private static void Validate(long? value, string parameterName)
    {
        if (value is <= 0)
        {
            throw new ArgumentOutOfRangeException(parameterName, "A bandwidth limit must be positive.");
        }
    }
}

public sealed record ConnectionOperationalOptions
{
    public ConnectionOperationalOptions(
        TimeSpan connectTimeout,
        TimeSpan operationTimeout,
        ConnectionRetryPolicy retry,
        ConnectionProxy? proxy,
        ConnectionBandwidthLimits bandwidth,
        string encodingName)
    {
        if (connectTimeout < TimeSpan.FromSeconds(1) || connectTimeout > TimeSpan.FromMinutes(10))
        {
            throw new ArgumentOutOfRangeException(nameof(connectTimeout));
        }

        if (operationTimeout < TimeSpan.FromSeconds(1) || operationTimeout > TimeSpan.FromHours(24))
        {
            throw new ArgumentOutOfRangeException(nameof(operationTimeout));
        }

        ArgumentNullException.ThrowIfNull(retry);
        ArgumentNullException.ThrowIfNull(bandwidth);
        ArgumentException.ThrowIfNullOrWhiteSpace(encodingName);
        if (encodingName.Length > 64)
        {
            throw new ArgumentOutOfRangeException(nameof(encodingName));
        }

        ConnectTimeout = connectTimeout;
        OperationTimeout = operationTimeout;
        Retry = retry;
        Proxy = proxy;
        Bandwidth = bandwidth;
        EncodingName = encodingName.Trim().ToLowerInvariant();
    }

    public TimeSpan ConnectTimeout { get; }
    public TimeSpan OperationTimeout { get; }
    public ConnectionRetryPolicy Retry { get; }
    public ConnectionProxy? Proxy { get; }
    public ConnectionBandwidthLimits Bandwidth { get; }
    public string EncodingName { get; }
}

public abstract record ConnectionEndpoint
{
    protected ConnectionEndpoint(ConnectionProviderKind provider) => Provider = provider;
    public ConnectionProviderKind Provider { get; }

    protected static string ValidateHost(string host)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(host);
        var value = host.Trim().TrimEnd('.').Trim('[', ']');
        if (IPAddress.TryParse(value, out var address))
        {
            return address.ToString().ToLowerInvariant();
        }

        if (value.Length > 253 || value.Any(static character =>
            char.IsControl(character) || char.IsWhiteSpace(character) || character is '/' or '\\' or '@' or ':' or '?' or '#'))
        {
            throw new ArgumentException("The endpoint host is invalid.", nameof(host));
        }

        try
        {
            var normalized = new IdnMapping().GetAscii(value).ToLowerInvariant();
            return Uri.CheckHostName(normalized) == UriHostNameType.Unknown
                ? throw new ArgumentException("The endpoint host is invalid.", nameof(host))
                : normalized;
        }
        catch (ArgumentException)
        {
            throw new ArgumentException("The endpoint host is invalid.", nameof(host));
        }
    }

    protected static int ValidatePort(int port) => port is >= 1 and <= 65_535
        ? port
        : throw new ArgumentOutOfRangeException(nameof(port));

    protected static void RejectCredentialBearingUri(Uri endpoint, string parameterName)
    {
        if (!string.IsNullOrEmpty(endpoint.UserInfo) ||
            !string.IsNullOrEmpty(endpoint.Query) ||
            !string.IsNullOrEmpty(endpoint.Fragment))
        {
            throw new ArgumentException(
                "Endpoint URLs cannot contain credentials, query parameters, or fragments.",
                parameterName);
        }
    }

    protected static string NormalizeProviderRoot(string? rootPath, string parameterName)
    {
        if (string.IsNullOrWhiteSpace(rootPath))
        {
            return string.Empty;
        }

        var normalized = rootPath.Trim().Normalize().Replace('\\', '/').Trim('/');
        if (normalized.Length > 8_192 || normalized.Any(char.IsControl) ||
            normalized.Split('/', StringSplitOptions.RemoveEmptyEntries)
                .Any(static part => part is "." or ".."))
        {
            throw new ArgumentException("The provider root is invalid or contains parent traversal.", parameterName);
        }

        return normalized;
    }
}

public sealed record LocalEndpoint : ConnectionEndpoint
{
    public LocalEndpoint(string rootPath) : base(ConnectionProviderKind.Local)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootPath);
        if (!Path.IsPathFullyQualified(rootPath))
        {
            throw new ArgumentException("The local root must be an absolute drive or UNC path.", nameof(rootPath));
        }

        RootPath = Path.GetFullPath(rootPath.Trim());
    }

    public string RootPath { get; }
}

public sealed record S3Endpoint : ConnectionEndpoint
{
    public S3Endpoint(
        string bucket,
        string region,
        Uri? serviceEndpoint = null,
        bool forcePathStyle = false,
        TlsCertificatePolicy tlsPolicy = TlsCertificatePolicy.SystemTrust,
        bool allowInsecureHttp = false,
        string? rootPrefix = null)
        : base(ConnectionProviderKind.S3)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
        ArgumentException.ThrowIfNullOrWhiteSpace(region);
        var normalizedBucket = bucket.Trim();
        var normalizedRegion = region.Trim();
        if (normalizedBucket.Length is < 3 or > 255 ||
            normalizedBucket.Any(static character => char.IsControl(character) || char.IsWhiteSpace(character) || character is '/' or '\\'))
        {
            throw new ArgumentException("The S3 bucket name is invalid.", nameof(bucket));
        }
        if (normalizedRegion.Length > 128 || normalizedRegion.Any(static character => char.IsControl(character) || char.IsWhiteSpace(character)))
        {
            throw new ArgumentException("The S3 region is invalid.", nameof(region));
        }
        if (serviceEndpoint is not null && !serviceEndpoint.IsAbsoluteUri)
        {
            throw new ArgumentException("The S3 service endpoint must be absolute.", nameof(serviceEndpoint));
        }


        if (serviceEndpoint is not null)
        {
            RejectCredentialBearingUri(serviceEndpoint, nameof(serviceEndpoint));
            if (serviceEndpoint.Scheme == Uri.UriSchemeHttp && !allowInsecureHttp)
            {
                throw new ArgumentException(
                    "An HTTP S3 endpoint is insecure and requires explicit acknowledgement.",
                    nameof(allowInsecureHttp));
            }

            if (!string.Equals(serviceEndpoint.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(serviceEndpoint.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase))
            {
                throw new ArgumentException("The S3 endpoint must use HTTP or HTTPS.", nameof(serviceEndpoint));
            }
        }

        ValidateTlsPolicy(tlsPolicy);
        Bucket = normalizedBucket;
        Region = normalizedRegion;
        ServiceEndpoint = serviceEndpoint;
        ForcePathStyle = forcePathStyle;
        TlsPolicy = tlsPolicy;
        AllowInsecureHttp = serviceEndpoint?.Scheme == Uri.UriSchemeHttp && allowInsecureHttp;
        RootPrefix = NormalizeProviderRoot(rootPrefix, nameof(rootPrefix));
    }

    public string Bucket { get; }
    public string Region { get; }
    public Uri? ServiceEndpoint { get; }
    public bool ForcePathStyle { get; }
    public TlsCertificatePolicy TlsPolicy { get; }
    public bool AllowInsecureHttp { get; }
    public string RootPrefix { get; }

    private static void ValidateTlsPolicy(TlsCertificatePolicy policy)
    {
        if (!Enum.IsDefined(policy) || policy == TlsCertificatePolicy.Unspecified)
        {
            throw new ArgumentOutOfRangeException(nameof(policy), "An S3 TLS certificate policy is required.");
        }
    }
}

/// <summary>
/// How to talk to one FTP server, beyond where it is: the time zone it lists in, how to read its
/// listings, and whether data connections are passive or active.
/// </summary>
/// <remarks>
/// None of this changes which files the connection sees, so none of it is part of the root identity.
/// </remarks>
public sealed record FtpServerOptions
{
    public static FtpServerOptions Default { get; } = new();

    public FtpServerOptions(
        string? serverTimeZone = null,
        FtpListingFormat listingFormat = FtpListingFormat.Auto,
        FtpDataConnectionMode dataConnectionMode = FtpDataConnectionMode.Passive,
        int? activePortMinimum = null,
        int? activePortMaximum = null,
        IPAddress? activeExternalAddress = null)
    {
        var timeZone = string.IsNullOrWhiteSpace(serverTimeZone) ? null : serverTimeZone.Trim();
        if (timeZone is not null &&
            (timeZone.Length > 64 || !TimeZoneInfo.TryFindSystemTimeZoneById(timeZone, out _)))
        {
            throw new ArgumentException("The server time zone is not one this system knows.", nameof(serverTimeZone));
        }

        if (!Enum.IsDefined(listingFormat))
        {
            throw new ArgumentOutOfRangeException(nameof(listingFormat));
        }

        if (!Enum.IsDefined(dataConnectionMode))
        {
            throw new ArgumentOutOfRangeException(nameof(dataConnectionMode));
        }

        if (activePortMinimum is null != activePortMaximum is null ||
            activePortMinimum is < 1024 or > 65_535 ||
            activePortMaximum is < 1024 or > 65_535 ||
            activePortMinimum > activePortMaximum)
        {
            throw new ArgumentException(
                "An active port range needs both ends, from 1024 to 65535, lowest first.",
                nameof(activePortMinimum));
        }

        if (dataConnectionMode == FtpDataConnectionMode.Passive &&
            (activePortMinimum is not null || activeExternalAddress is not null))
        {
            throw new ArgumentException(
                "Active ports and an external address only apply to active mode.",
                nameof(dataConnectionMode));
        }

        ServerTimeZone = timeZone;
        ListingFormat = listingFormat;
        DataConnectionMode = dataConnectionMode;
        ActivePortMinimum = activePortMinimum;
        ActivePortMaximum = activePortMaximum;
        ActiveExternalAddress = activeExternalAddress;
    }

    /// <summary>An IANA or Windows time-zone id for a server that lists local times; null when it lists UTC.</summary>
    public string? ServerTimeZone { get; }
    public FtpListingFormat ListingFormat { get; }
    public FtpDataConnectionMode DataConnectionMode { get; }
    public int? ActivePortMinimum { get; }
    public int? ActivePortMaximum { get; }
    /// <summary>The address announced in active mode, for a client behind NAT.</summary>
    public IPAddress? ActiveExternalAddress { get; }
}

public sealed record FtpEndpoint : ConnectionEndpoint
{
    public FtpEndpoint(
        string host,
        int port,
        bool allowInsecurePlainText,
        string? rootPath = null,
        FtpServerOptions? serverOptions = null)
        : base(ConnectionProviderKind.Ftp)
    {
        if (!allowInsecurePlainText)
        {
            throw new ArgumentException(
                "Plain FTP is insecure and requires explicit acknowledgement.",
                nameof(allowInsecurePlainText));
        }

        Host = ValidateHost(host);
        Port = ValidatePort(port);
        AllowInsecurePlainText = true;
        RootPath = NormalizeProviderRoot(rootPath, nameof(rootPath));
        ServerOptions = serverOptions ?? FtpServerOptions.Default;
    }

    public string Host { get; }
    public int Port { get; }
    public bool AllowInsecurePlainText { get; }
    public string RootPath { get; }
    public FtpServerOptions ServerOptions { get; }
}

public sealed record FtpsEndpoint : ConnectionEndpoint
{
    public FtpsEndpoint(
        string host,
        int port,
        FtpsTlsMode tlsMode,
        TlsCertificatePolicy tlsPolicy,
        SecretReference? clientCertificatePfxReference = null,
        SecretReference? clientCertificatePasswordReference = null,
        string? rootPath = null,
        FtpServerOptions? serverOptions = null)
        : base(ConnectionProviderKind.Ftps)
    {
        if (!Enum.IsDefined(tlsMode))
        {
            throw new ArgumentOutOfRangeException(nameof(tlsMode));
        }

        if (!Enum.IsDefined(tlsPolicy) || tlsPolicy == TlsCertificatePolicy.Unspecified)
        {
            throw new ArgumentOutOfRangeException(nameof(tlsPolicy), "An FTPS TLS certificate policy is required.");
        }

        ValidateReference(clientCertificatePfxReference, nameof(clientCertificatePfxReference));
        ValidateReference(clientCertificatePasswordReference, nameof(clientCertificatePasswordReference));
        if (clientCertificatePasswordReference is not null && clientCertificatePfxReference is null)
        {
            throw new ArgumentException(
                "A client-certificate password reference requires a PFX reference.",
                nameof(clientCertificatePasswordReference));
        }

        // A PFX may legitimately carry no password. The reverse is still nonsense: a password
        // reference without material to unlock describes nothing.

        Host = ValidateHost(host);
        Port = ValidatePort(port);
        TlsMode = tlsMode;
        TlsPolicy = tlsPolicy;
        ClientCertificatePfxReference = clientCertificatePfxReference;
        ClientCertificatePasswordReference = clientCertificatePasswordReference;
        RootPath = NormalizeProviderRoot(rootPath, nameof(rootPath));
        ServerOptions = serverOptions ?? FtpServerOptions.Default;
    }

    public string Host { get; }
    public int Port { get; }
    public FtpsTlsMode TlsMode { get; }
    public TlsCertificatePolicy TlsPolicy { get; }
    public SecretReference? ClientCertificatePfxReference { get; }
    public SecretReference? ClientCertificatePasswordReference { get; }
    public string RootPath { get; }
    public FtpServerOptions ServerOptions { get; }

    private static void ValidateReference(SecretReference? reference, string parameterName)
    {
        if (reference is { } value && !SecretReference.TryParse(value.Value, out _))
        {
            throw new ArgumentException("The PFX secret reference is invalid.", parameterName);
        }
    }
}

/// <summary>
/// What an SFTP server may need beyond where it is: a jump host to reach it through, the SSH
/// algorithms it is limited to, and how many sessions it is opened with.
/// </summary>
/// <remarks>
/// None of this changes which files the connection sees, so none of it is part of the root identity.
/// The algorithm lists are kept as the comma-separated text they are typed as, in preference order,
/// so two options with the same lists compare equal.
/// </remarks>
public sealed record SftpServerOptions
{
    /// <summary>The most sessions a connection may hold open at once; servers usually allow ten.</summary>
    public const int MaximumSessionLimit = 64;

    /// <summary>The longest keep-alive interval, in seconds, that the storage library accepts.</summary>
    public const int MaximumKeepAliveSeconds = 3_600;

    public static SftpServerOptions Default { get; } = new();

    public SftpServerOptions(
        ConnectionProfileId? jumpConnectionId = null,
        string? keyExchangeAlgorithms = null,
        string? ciphers = null,
        string? macAlgorithms = null,
        string? hostKeyAlgorithms = null,
        int? maximumSessions = null,
        int? keepAliveSeconds = null)
    {
        if (jumpConnectionId is { IsEmpty: true })
        {
            throw new ArgumentException("A jump connection must name a saved connection.", nameof(jumpConnectionId));
        }

        if (maximumSessions is < 1 or > MaximumSessionLimit)
        {
            throw new ArgumentOutOfRangeException(
                nameof(maximumSessions),
                $"A session limit is from 1 to {MaximumSessionLimit}.");
        }

        if (keepAliveSeconds is < 1 or > MaximumKeepAliveSeconds)
        {
            throw new ArgumentOutOfRangeException(
                nameof(keepAliveSeconds),
                $"A keep-alive is from 1 to {MaximumKeepAliveSeconds} seconds.");
        }

        JumpConnectionId = jumpConnectionId;
        KeyExchangeAlgorithms = NormalizeAlgorithms(keyExchangeAlgorithms, nameof(keyExchangeAlgorithms));
        Ciphers = NormalizeAlgorithms(ciphers, nameof(ciphers));
        MacAlgorithms = NormalizeAlgorithms(macAlgorithms, nameof(macAlgorithms));
        HostKeyAlgorithms = NormalizeAlgorithms(hostKeyAlgorithms, nameof(hostKeyAlgorithms));
        MaximumSessions = maximumSessions;
        KeepAliveSeconds = keepAliveSeconds;
    }

    /// <summary>A saved SFTP or SSH connection the server is reached through, or null to connect directly.</summary>
    public ConnectionProfileId? JumpConnectionId { get; }

    /// <summary>Allowed key exchanges, comma-separated in preference order; null keeps the library's.</summary>
    public string? KeyExchangeAlgorithms { get; }
    public string? Ciphers { get; }
    public string? MacAlgorithms { get; }
    public string? HostKeyAlgorithms { get; }

    /// <summary>The most sessions open at once, in use or idle; null keeps the library's eight.</summary>
    public int? MaximumSessions { get; }

    /// <summary>How often an idle session is kept alive, in seconds; null sends no keep-alives.</summary>
    public int? KeepAliveSeconds { get; }

    /// <summary>One of the comma-separated lists as names, empty when it is not set.</summary>
    public static IReadOnlyList<string> Split(string? algorithms) => algorithms is null
        ? []
        : algorithms.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);

    /// <summary>
    /// Names as SSH writes them, such as curve25519-sha256 or aes256-gcm@openssh.com. Whether
    /// the library implements each one is checked when the connection is opened, where the
    /// library's own list is.
    /// </summary>
    private static string? NormalizeAlgorithms(string? value, string parameterName)
    {
        var names = Split(value);
        if (names.Count == 0)
        {
            return null;
        }

        if (names.Count > 32 || names.Any(static name => name.Length > 64 || !name.All(static character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '.' or '@' or '_' or '+')))
        {
            throw new ArgumentException("An SSH algorithm list is invalid.", parameterName);
        }

        return string.Join(',', names.Distinct(StringComparer.Ordinal));
    }
}

public sealed record SftpEndpoint : ConnectionEndpoint
{
    public SftpEndpoint(
        string host,
        int port,
        SshHostKeyPolicy hostKeyPolicy,
        string? rootPath = null,
        SftpServerOptions? serverOptions = null)
        : base(ConnectionProviderKind.Sftp)
    {
        if (!Enum.IsDefined(hostKeyPolicy) || hostKeyPolicy == SshHostKeyPolicy.Unspecified)
        {
            throw new ArgumentOutOfRangeException(nameof(hostKeyPolicy), "An SFTP host-key policy is required.");
        }

        Host = ValidateHost(host);
        Port = ValidatePort(port);
        HostKeyPolicy = hostKeyPolicy;
        RootPath = NormalizeProviderRoot(rootPath, nameof(rootPath));
        ServerOptions = serverOptions ?? SftpServerOptions.Default;
    }

    public string Host { get; }
    public int Port { get; }
    public SshHostKeyPolicy HostKeyPolicy { get; }
    public string RootPath { get; }
    public SftpServerOptions ServerOptions { get; }
}

public sealed record SshClientEndpoint : ConnectionEndpoint
{
    public SshClientEndpoint(string host, int port, SshHostKeyPolicy hostKeyPolicy)
        : base(ConnectionProviderKind.Ssh)
    {
        if (!Enum.IsDefined(hostKeyPolicy) || hostKeyPolicy == SshHostKeyPolicy.Unspecified)
        {
            throw new ArgumentOutOfRangeException(nameof(hostKeyPolicy), "An SSH host-key policy is required.");
        }

        Host = ValidateHost(host);
        Port = ValidatePort(port);
        HostKeyPolicy = hostKeyPolicy;
    }

    public string Host { get; }
    public int Port { get; }
    public SshHostKeyPolicy HostKeyPolicy { get; }
}

/// <summary>
/// A WebDAV server: the URL of the collection the connection opens on, and how its HTTPS
/// certificate is trusted, as an FTPS server's is.
/// </summary>
/// <remarks>
/// The URL keeps its path, because a WebDAV share usually lives below the server root (Nextcloud's
/// <c>/remote.php/dav/files/me/</c>, for one). Its host and port are where a pinned certificate is
/// recorded, as for FTPS. Plain HTTP is refused unless acknowledged, and a pin or a client
/// certificate on a plain-HTTP endpoint is refused outright: neither protects anything there.
/// </remarks>
public sealed record WebDavEndpoint : ConnectionEndpoint
{
    public WebDavEndpoint(
        Uri serverUrl,
        TlsCertificatePolicy tlsPolicy,
        bool allowInsecureHttp = false,
        HttpCredentialScheme credentialScheme = HttpCredentialScheme.Basic,
        SecretReference? clientCertificatePfxReference = null,
        SecretReference? clientCertificatePasswordReference = null,
        string? rootPath = null)
        : base(ConnectionProviderKind.WebDav)
    {
        ArgumentNullException.ThrowIfNull(serverUrl);
        if (!serverUrl.IsAbsoluteUri ||
            (serverUrl.Scheme != Uri.UriSchemeHttp && serverUrl.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(serverUrl.Host))
        {
            throw new ArgumentException("The WebDAV URL must be an absolute HTTP or HTTPS URL.", nameof(serverUrl));
        }

        RejectCredentialBearingUri(serverUrl, nameof(serverUrl));
        if (serverUrl.AbsoluteUri.Length > 2_048)
        {
            throw new ArgumentOutOfRangeException(nameof(serverUrl), "The WebDAV URL cannot exceed 2,048 characters.");
        }

        var isHttp = serverUrl.Scheme == Uri.UriSchemeHttp;
        if (isHttp && !allowInsecureHttp)
        {
            throw new ArgumentException(
                "A plain-HTTP WebDAV endpoint is insecure and requires explicit acknowledgement.",
                nameof(allowInsecureHttp));
        }

        if (!Enum.IsDefined(tlsPolicy) || tlsPolicy == TlsCertificatePolicy.Unspecified)
        {
            throw new ArgumentOutOfRangeException(nameof(tlsPolicy), "A WebDAV TLS certificate policy is required.");
        }

        if (!Enum.IsDefined(credentialScheme))
        {
            throw new ArgumentOutOfRangeException(nameof(credentialScheme));
        }

        ValidateReference(clientCertificatePfxReference, nameof(clientCertificatePfxReference));
        ValidateReference(clientCertificatePasswordReference, nameof(clientCertificatePasswordReference));
        if (clientCertificatePasswordReference is not null && clientCertificatePfxReference is null)
        {
            throw new ArgumentException(
                "A client-certificate password reference requires a PFX reference.",
                nameof(clientCertificatePasswordReference));
        }

        if (isHttp && (tlsPolicy != TlsCertificatePolicy.SystemTrust || clientCertificatePfxReference is not null))
        {
            throw new ArgumentException(
                "A certificate pin or a client certificate needs an HTTPS WebDAV URL.",
                nameof(tlsPolicy));
        }

        ServerUrl = serverUrl;
        Host = ValidateHost(serverUrl.IdnHost);
        Port = serverUrl.Port;
        TlsPolicy = tlsPolicy;
        AllowInsecureHttp = isHttp;
        CredentialScheme = credentialScheme;
        ClientCertificatePfxReference = clientCertificatePfxReference;
        ClientCertificatePasswordReference = clientCertificatePasswordReference;
        RootPath = NormalizeProviderRoot(rootPath, nameof(rootPath));
    }

    public Uri ServerUrl { get; }

    /// <summary>The URL's host, normalised as other endpoints' are, where a certificate pin is kept.</summary>
    public string Host { get; }

    /// <summary>The URL's port, its scheme's default when it names none.</summary>
    public int Port { get; }

    public TlsCertificatePolicy TlsPolicy { get; }
    public bool AllowInsecureHttp { get; }
    public HttpCredentialScheme CredentialScheme { get; }
    public SecretReference? ClientCertificatePfxReference { get; }
    public SecretReference? ClientCertificatePasswordReference { get; }

    /// <summary>A folder below the URL that the connection treats as its root, or empty for the URL itself.</summary>
    public string RootPath { get; }

    private static void ValidateReference(SecretReference? reference, string parameterName)
    {
        if (reference is { } value && !SecretReference.TryParse(value.Value, out _))
        {
            throw new ArgumentException("The PFX secret reference is invalid.", parameterName);
        }
    }
}

/// <summary>
/// An Azure Blob Storage container: its name, the Blob service it lives in, and a prefix below it
/// that the connection treats as its root.
/// </summary>
/// <remarks>
/// The service URL is absent exactly when the connection signs in with a connection string, which
/// names its own endpoint. Otherwise it is an HTTPS URL such as
/// <c>https://account.blob.core.windows.net/</c>: CL.Storage sends a shared key, a SAS token or an
/// Azure identity only over HTTPS. Plain HTTP can therefore only come from a connection string,
/// such as an Azurite emulator's, and has to be acknowledged here before the connector lets one
/// through.
/// </remarks>
public sealed record AzureBlobEndpoint : ConnectionEndpoint
{
    public AzureBlobEndpoint(
        string container,
        Uri? serviceUri = null,
        bool allowInsecureHttp = false,
        string? rootPrefix = null)
        : base(ConnectionProviderKind.AzureBlob)
    {
        Container = ValidateContainer(container);
        if (serviceUri is not null)
        {
            if (!serviceUri.IsAbsoluteUri || serviceUri.Scheme != Uri.UriSchemeHttps ||
                string.IsNullOrEmpty(serviceUri.Host))
            {
                throw new ArgumentException("The Azure Blob service URL must be an absolute HTTPS URL.", nameof(serviceUri));
            }

            RejectCredentialBearingUri(serviceUri, nameof(serviceUri));
            if (serviceUri.AbsoluteUri.Length > 2_048)
            {
                throw new ArgumentOutOfRangeException(nameof(serviceUri), "The Azure Blob service URL cannot exceed 2,048 characters.");
            }

            if (allowInsecureHttp)
            {
                throw new ArgumentException(
                    "Plain HTTP can only come from a connection string; a service URL is always HTTPS.",
                    nameof(allowInsecureHttp));
            }
        }

        ServiceUri = serviceUri;
        AllowInsecureHttp = allowInsecureHttp;
        RootPrefix = NormalizeProviderRoot(rootPrefix, nameof(rootPrefix));
    }

    /// <summary>The container, named as Azure requires: 3 to 63 lower-case letters, digits and single hyphens.</summary>
    public string Container { get; }

    /// <summary>The Blob service URL, or null when a connection string supplies it.</summary>
    public Uri? ServiceUri { get; }

    /// <summary>Whether a connection string may name a plain-HTTP endpoint, as a local emulator's does.</summary>
    public bool AllowInsecureHttp { get; }

    public string RootPrefix { get; }

    private static string ValidateContainer(string container)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(container);
        var value = container.Trim();
        if (value.Length is < 3 or > 63 ||
            !value.All(static character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) || character == '-') ||
            value[0] == '-' || value[^1] == '-' ||
            value.Contains("--", StringComparison.Ordinal))
        {
            throw new ArgumentException(
                "The Azure container name must be 3 to 63 lower-case letters, digits and single hyphens.",
                nameof(container));
        }

        return value;
    }
}

/// <summary>
/// A Google Cloud Storage bucket: its name, an optional JSON API endpoint other than Google's, and a
/// prefix below the bucket that the connection treats as its root.
/// </summary>
/// <remarks>
/// With no service URL the connection talks to <c>https://storage.googleapis.com</c>. One is given
/// for a private endpoint or an emulator such as fake-gcs-server; CL.Storage appends the
/// <c>storage/v1/</c> path itself. Plain HTTP is refused unless acknowledged, as WebDAV's is.
/// </remarks>
public sealed record GoogleCloudStorageEndpoint : ConnectionEndpoint
{
    public GoogleCloudStorageEndpoint(
        string bucket,
        Uri? serviceUri = null,
        bool allowInsecureHttp = false,
        string? rootPrefix = null)
        : base(ConnectionProviderKind.GoogleCloudStorage)
    {
        Bucket = ValidateBucket(bucket);
        var isHttp = false;
        if (serviceUri is not null)
        {
            if (!serviceUri.IsAbsoluteUri ||
                (serviceUri.Scheme != Uri.UriSchemeHttp && serviceUri.Scheme != Uri.UriSchemeHttps) ||
                string.IsNullOrEmpty(serviceUri.Host))
            {
                throw new ArgumentException(
                    "The Cloud Storage service URL must be an absolute HTTP or HTTPS URL.", nameof(serviceUri));
            }

            RejectCredentialBearingUri(serviceUri, nameof(serviceUri));
            if (serviceUri.AbsoluteUri.Length > 2_048)
            {
                throw new ArgumentOutOfRangeException(
                    nameof(serviceUri), "The Cloud Storage service URL cannot exceed 2,048 characters.");
            }

            isHttp = serviceUri.Scheme == Uri.UriSchemeHttp;
            if (isHttp && !allowInsecureHttp)
            {
                throw new ArgumentException(
                    "A plain-HTTP Cloud Storage endpoint is insecure and requires explicit acknowledgement.",
                    nameof(allowInsecureHttp));
            }
        }

        ServiceUri = serviceUri;
        AllowInsecureHttp = isHttp;
        RootPrefix = NormalizeProviderRoot(rootPrefix, nameof(rootPrefix));
    }

    /// <summary>The bucket, named as Google requires.</summary>
    public string Bucket { get; }

    /// <summary>The JSON API endpoint, or null for Google's own.</summary>
    public Uri? ServiceUri { get; }

    /// <summary>Whether the service URL is plain HTTP, which was acknowledged when it was given.</summary>
    public bool AllowInsecureHttp { get; }

    public string RootPrefix { get; }

    /// <summary>
    /// Google's bucket naming rules: 3 to 63 lower-case letters, digits, hyphens and underscores,
    /// starting and ending with a letter or digit; with dots, up to 222 characters in parts of at
    /// most 63; and never beginning with "goog".
    /// </summary>
    public static bool IsValidBucketName(string value) =>
        value.Length is >= 3 and <= 222 &&
        (value.Contains('.', StringComparison.Ordinal) || value.Length <= 63) &&
        value.All(static character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character) ||
            character is '-' or '_' or '.') &&
        char.IsAsciiLetterOrDigit(value[0]) && char.IsAsciiLetterOrDigit(value[^1]) &&
        value.Split('.').All(static part => part.Length is >= 1 and <= 63) &&
        !value.StartsWith("goog", StringComparison.Ordinal);

    private static string ValidateBucket(string bucket)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(bucket);
        var value = bucket.Trim();
        if (!IsValidBucketName(value))
        {
            throw new ArgumentException(
                "The Cloud Storage bucket name must be 3 to 63 lower-case letters, digits, hyphens and underscores (222 with dots).",
                nameof(bucket));
        }

        return value;
    }
}

/// <summary>
/// An OpenStack Swift container: its name, where the connection signs in, where its objects are
/// kept, and a prefix below the container that the connection treats as its root.
/// </summary>
/// <remarks>
/// Keystone and TempAuth sign in at the authentication URL and are told the storage URL in return,
/// from Keystone's catalog (in the region, when one is named) or TempAuth's reply; a storage URL
/// given here overrides it. A pre-issued token has nowhere to sign in, so it needs the storage URL.
/// Plain HTTP on either URL is refused unless acknowledged, since a password or a token goes with it.
/// </remarks>
public sealed record SwiftEndpoint : ConnectionEndpoint
{
    public SwiftEndpoint(
        string container,
        Uri? authenticationUrl,
        Uri? storageUrl = null,
        string? region = null,
        bool allowInsecureHttp = false,
        string? rootPrefix = null)
        : base(ConnectionProviderKind.OpenStackSwift)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(container);
        var name = container.Trim();
        if (name.Length > 256 || name.Contains('/', StringComparison.Ordinal) || name.Any(char.IsControl))
        {
            throw new ArgumentException(
                "The Swift container name must be at most 256 characters, with no slash.", nameof(container));
        }

        if (authenticationUrl is null && storageUrl is null)
        {
            throw new ArgumentException(
                "A Swift connection needs an authentication URL, a storage URL, or both.", nameof(authenticationUrl));
        }

        var plainHttp = ValidateUrl(authenticationUrl, nameof(authenticationUrl)) |
            ValidateUrl(storageUrl, nameof(storageUrl));
        if (plainHttp && !allowInsecureHttp)
        {
            throw new ArgumentException(
                "A plain-HTTP Swift endpoint is insecure and requires explicit acknowledgement.",
                nameof(allowInsecureHttp));
        }

        if (region is not null && (string.IsNullOrWhiteSpace(region) || region.Length > 64 || region.Any(char.IsControl)))
        {
            throw new ArgumentException("The Swift region is invalid.", nameof(region));
        }

        Container = name;
        AuthenticationUrl = authenticationUrl;
        StorageUrl = storageUrl;
        Region = region?.Trim();
        AllowInsecureHttp = plainHttp;
        RootPrefix = NormalizeProviderRoot(rootPrefix, nameof(rootPrefix));
    }

    public string Container { get; }

    /// <summary>Keystone's or TempAuth's URL, such as <c>https://keystone.example.com/v3</c>.</summary>
    public Uri? AuthenticationUrl { get; }

    /// <summary>The object-store URL, account and all; null to take the one sign-in returns.</summary>
    public Uri? StorageUrl { get; }

    /// <summary>The Keystone catalog region to take the storage URL from, or null for the first.</summary>
    public string? Region { get; }

    /// <summary>Whether a URL is plain HTTP, which was acknowledged when it was given.</summary>
    public bool AllowInsecureHttp { get; }

    public string RootPrefix { get; }

    private static bool ValidateUrl(Uri? url, string parameterName)
    {
        if (url is null)
        {
            return false;
        }

        if (!url.IsAbsoluteUri || (url.Scheme != Uri.UriSchemeHttp && url.Scheme != Uri.UriSchemeHttps) ||
            string.IsNullOrEmpty(url.Host))
        {
            throw new ArgumentException("A Swift URL must be an absolute HTTP or HTTPS URL.", parameterName);
        }

        RejectCredentialBearingUri(url, parameterName);
        if (url.AbsoluteUri.Length > 2_048)
        {
            throw new ArgumentOutOfRangeException(parameterName, "A Swift URL cannot exceed 2,048 characters.");
        }

        return url.Scheme == Uri.UriSchemeHttp;
    }
}

public abstract record ConnectionAuthentication;

public sealed record NoAuthentication : ConnectionAuthentication;

/// <summary>Explicitly opts an S3 profile into the host process's AWS credential chain.</summary>
public sealed record S3DefaultCredentialChainAuthentication : ConnectionAuthentication;

public sealed record CredentialReferenceAuthentication : ConnectionAuthentication
{
    public CredentialReferenceAuthentication(CredentialReferenceId credentialId)
    {
        if (credentialId.IsEmpty)
        {
            throw new ArgumentException("The credential reference cannot be empty.", nameof(credentialId));
        }

        CredentialId = credentialId;
    }

    public CredentialReferenceId CredentialId { get; }
}

public sealed record UsernamePasswordAuthentication : ConnectionAuthentication
{
    public UsernamePasswordAuthentication(string username, SecretReference passwordReference)
    {
        ValidateUsername(username);
        if (!SecretReference.TryParse(passwordReference.Value, out _))
        {
            throw new ArgumentException("The password secret reference is invalid.", nameof(passwordReference));
        }

        Username = username.Trim();
        PasswordReference = passwordReference;
    }

    public string Username { get; }
    public SecretReference PasswordReference { get; }

    private static void ValidateUsername(string username)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        if (username.Length > 256 || username.Any(char.IsControl))
        {
            throw new ArgumentException("The username is invalid.", nameof(username));
        }
    }
}

/// <summary>
/// An HTTP bearer token, sent as <c>Authorization: Bearer</c> on every request. Only WebDAV takes
/// one; the token itself lives in the vault like a password.
/// </summary>
public sealed record BearerTokenAuthentication : ConnectionAuthentication
{
    public BearerTokenAuthentication(SecretReference tokenReference)
    {
        if (!SecretReference.TryParse(tokenReference.Value, out _))
        {
            throw new ArgumentException("The bearer-token secret reference is invalid.", nameof(tokenReference));
        }

        TokenReference = tokenReference;
    }

    public SecretReference TokenReference { get; }
}

/// <summary>
/// The agent's own identity on a cloud platform, with nothing stored in the profile: for Azure,
/// the Azure identity chain (a service principal in the environment, a managed or workload
/// identity, or the Azure CLI's sign-in); for Google Cloud, Application Default Credentials.
/// </summary>
public sealed record AmbientCredentialAuthentication : ConnectionAuthentication;

/// <summary>
/// An OpenStack Keystone v3 password sign-in: the user, the project the token is scoped to, and the
/// domains each belongs to, with the password kept in the vault.
/// </summary>
public sealed record KeystonePasswordAuthentication : ConnectionAuthentication
{
    public KeystonePasswordAuthentication(
        string username,
        SecretReference passwordReference,
        string projectName,
        string userDomainName = "Default",
        string projectDomainName = "Default")
    {
        Username = Name(username, nameof(username));
        if (!SecretReference.TryParse(passwordReference.Value, out _))
        {
            throw new ArgumentException("The password secret reference is invalid.", nameof(passwordReference));
        }

        PasswordReference = passwordReference;
        ProjectName = Name(projectName, nameof(projectName));
        UserDomainName = Name(userDomainName, nameof(userDomainName));
        ProjectDomainName = Name(projectDomainName, nameof(projectDomainName));
    }

    public string Username { get; }
    public SecretReference PasswordReference { get; }
    public string ProjectName { get; }
    public string UserDomainName { get; }
    public string ProjectDomainName { get; }

    private static string Name(string value, string parameterName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(value, parameterName);
        if (value.Length > 255 || value.Any(char.IsControl))
        {
            throw new ArgumentException("The Keystone name is invalid.", parameterName);
        }

        return value.Trim();
    }
}

/// <summary>
/// A Google Cloud service-account key, the JSON file Google hands out, kept whole in the vault:
/// it carries the account's private key.
/// </summary>
public sealed record GoogleServiceAccountAuthentication : ConnectionAuthentication
{
    public GoogleServiceAccountAuthentication(SecretReference serviceAccountJsonReference)
    {
        if (!SecretReference.TryParse(serviceAccountJsonReference.Value, out _))
        {
            throw new ArgumentException(
                "The service-account secret reference is invalid.",
                nameof(serviceAccountJsonReference));
        }

        ServiceAccountJsonReference = serviceAccountJsonReference;
    }

    public SecretReference ServiceAccountJsonReference { get; }
}

/// <summary>An Azure storage account's name and one of its shared keys, the key kept in the vault.</summary>
public sealed record AzureSharedKeyAuthentication : ConnectionAuthentication
{
    public AzureSharedKeyAuthentication(string accountName, SecretReference accountKeyReference)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(accountName);
        var name = accountName.Trim();
        if (name.Length is < 3 or > 24 ||
            !name.All(static character => char.IsAsciiLetterLower(character) || char.IsAsciiDigit(character)))
        {
            throw new ArgumentException(
                "The Azure storage account name must be 3 to 24 lower-case letters and digits.",
                nameof(accountName));
        }

        if (!SecretReference.TryParse(accountKeyReference.Value, out _))
        {
            throw new ArgumentException("The account-key secret reference is invalid.", nameof(accountKeyReference));
        }

        AccountName = name;
        AccountKeyReference = accountKeyReference;
    }

    public string AccountName { get; }
    public SecretReference AccountKeyReference { get; }
}

/// <summary>
/// An Azure shared access signature, the query string that grants access to the container, kept
/// in the vault: anyone holding it has whatever it grants until it expires.
/// </summary>
public sealed record AzureSasTokenAuthentication : ConnectionAuthentication
{
    public AzureSasTokenAuthentication(SecretReference sasTokenReference)
    {
        if (!SecretReference.TryParse(sasTokenReference.Value, out _))
        {
            throw new ArgumentException("The SAS-token secret reference is invalid.", nameof(sasTokenReference));
        }

        SasTokenReference = sasTokenReference;
    }

    public SecretReference SasTokenReference { get; }
}

/// <summary>
/// An Azure Storage connection string, kept whole in the vault because it carries the account key.
/// It names its own endpoint, so an endpoint signed in to with one has no service URL.
/// </summary>
public sealed record AzureConnectionStringAuthentication : ConnectionAuthentication
{
    public AzureConnectionStringAuthentication(SecretReference connectionStringReference)
    {
        if (!SecretReference.TryParse(connectionStringReference.Value, out _))
        {
            throw new ArgumentException(
                "The connection-string secret reference is invalid.",
                nameof(connectionStringReference));
        }

        ConnectionStringReference = connectionStringReference;
    }

    public SecretReference ConnectionStringReference { get; }
}

public sealed record S3AccessKeyAuthentication : ConnectionAuthentication
{
    public S3AccessKeyAuthentication(
        SecretReference accessKeyReference,
        SecretReference secretKeyReference,
        SecretReference? sessionTokenReference = null)
    {
        ValidateReference(accessKeyReference, nameof(accessKeyReference));
        ValidateReference(secretKeyReference, nameof(secretKeyReference));
        if (sessionTokenReference is { } token)
        {
            ValidateReference(token, nameof(sessionTokenReference));
        }

        AccessKeyReference = accessKeyReference;
        SecretKeyReference = secretKeyReference;
        SessionTokenReference = sessionTokenReference;
    }

    public SecretReference AccessKeyReference { get; }
    public SecretReference SecretKeyReference { get; }
    public SecretReference? SessionTokenReference { get; }

    private static void ValidateReference(SecretReference reference, string parameterName)
    {
        if (!SecretReference.TryParse(reference.Value, out _))
        {
            throw new ArgumentException("The S3 credential secret reference is invalid.", parameterName);
        }
    }
}

/// <summary>
/// SSH private-key authentication. The passphrase reference is absent for a key that has no
/// passphrase: StorageHub accepts one, as it accepts a certificate without a password, because
/// the key itself still lives encrypted in the vault.
/// </summary>
public sealed record SftpPrivateKeyAuthentication : ConnectionAuthentication
{
    public SftpPrivateKeyAuthentication(
        string username,
        SecretReference privateKeyReference,
        SecretReference? passphraseReference,
        SftpPrivateKeyFormat keyFormat)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        if (username.Length > 256 || username.Any(char.IsControl))
        {
            throw new ArgumentException("The username is invalid.", nameof(username));
        }
        if (!SecretReference.TryParse(privateKeyReference.Value, out _))
        {
            throw new ArgumentException("The private-key secret reference is invalid.", nameof(privateKeyReference));
        }

        if (passphraseReference is { } passphrase && !SecretReference.TryParse(passphrase.Value, out _))
        {
            throw new ArgumentException("The passphrase secret reference is invalid.", nameof(passphraseReference));
        }

        if (!Enum.IsDefined(keyFormat))
        {
            throw new ArgumentOutOfRangeException(
                nameof(keyFormat),
                "SFTP accepts OpenSSH, PEM, or PKCS#8 keys; PFX is an FTPS certificate format.");
        }

        Username = username.Trim();
        PrivateKeyReference = privateKeyReference;
        PassphraseReference = passphraseReference;
        KeyFormat = keyFormat;
    }

    public string Username { get; }
    public SecretReference PrivateKeyReference { get; }
    public SecretReference? PassphraseReference { get; }
    public SftpPrivateKeyFormat KeyFormat { get; }
}

/// <summary>
/// SSH multi-factor authentication where the server requires both a private key
/// and the account password. The private-key passphrase protects the key itself
/// and is intentionally stored as a separate vault reference, absent for a key without one.
/// </summary>
public sealed record SshPrivateKeyPasswordAuthentication : ConnectionAuthentication
{
    public SshPrivateKeyPasswordAuthentication(
        string username,
        SecretReference passwordReference,
        SecretReference privateKeyReference,
        SecretReference? passphraseReference,
        SftpPrivateKeyFormat keyFormat)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(username);
        if (username.Length > 256 || username.Any(char.IsControl))
        {
            throw new ArgumentException("The username is invalid.", nameof(username));
        }
        ValidateReference(passwordReference, nameof(passwordReference));
        ValidateReference(privateKeyReference, nameof(privateKeyReference));
        if (passphraseReference is { } passphrase)
        {
            ValidateReference(passphrase, nameof(passphraseReference));
        }
        if (!Enum.IsDefined(keyFormat))
        {
            throw new ArgumentOutOfRangeException(nameof(keyFormat));
        }

        Username = username.Trim();
        PasswordReference = passwordReference;
        PrivateKeyReference = privateKeyReference;
        PassphraseReference = passphraseReference;
        KeyFormat = keyFormat;
    }

    public string Username { get; }
    public SecretReference PasswordReference { get; }
    public SecretReference PrivateKeyReference { get; }
    public SecretReference? PassphraseReference { get; }
    public SftpPrivateKeyFormat KeyFormat { get; }

    private static void ValidateReference(SecretReference reference, string parameterName)
    {
        if (!SecretReference.TryParse(reference.Value, out _))
        {
            throw new ArgumentException("The SSH secret reference is invalid.", parameterName);
        }
    }
}

public sealed record ConnectionProfile
{
    private ConnectionProfile(
        ConnectionProfileId id,
        ConnectionProviderKind provider,
        ConnectionProfileMetadata metadata,
        ConnectionEndpoint endpoint,
        ConnectionAuthentication authentication,
        ConnectionOperationalOptions operationalOptions,
        bool isEnabled,
        long version,
        DateTimeOffset createdUtc,
        DateTimeOffset updatedUtc,
        DateTimeOffset? deletedUtc)
    {
        Id = id;
        Provider = provider;
        Metadata = metadata;
        Endpoint = endpoint;
        Authentication = authentication;
        OperationalOptions = operationalOptions;
        IsEnabled = isEnabled;
        Version = version;
        CreatedUtc = createdUtc;
        UpdatedUtc = updatedUtc;
        DeletedUtc = deletedUtc;
        Validate();
    }

    public ConnectionProfileId Id { get; init; }
    public ConnectionProviderKind Provider { get; init; }
    public ConnectionProfileType Type => Provider == ConnectionProviderKind.Ssh
        ? ConnectionProfileType.Client
        : ConnectionProfileType.Storage;
    public ConnectionProfileMetadata Metadata { get; init; }
    public ConnectionEndpoint Endpoint { get; init; }
    public ConnectionAuthentication Authentication { get; init; }
    public ConnectionOperationalOptions OperationalOptions { get; init; }
    public bool IsEnabled { get; init; }
    public long Version { get; init; }
    public DateTimeOffset CreatedUtc { get; init; }
    public DateTimeOffset UpdatedUtc { get; init; }
    public DateTimeOffset? DeletedUtc { get; init; }

    public static ConnectionProfile Create(
        ConnectionProfileId id,
        ConnectionProfileMetadata metadata,
        ConnectionEndpoint endpoint,
        ConnectionAuthentication authentication,
        ConnectionOperationalOptions operationalOptions,
        DateTimeOffset createdUtc,
        ConnectionProviderKind? provider = null) =>
        new(
            id,
            provider ?? endpoint.Provider,
            metadata,
            endpoint,
            authentication,
            operationalOptions,
            isEnabled: true,
            version: 1,
            createdUtc,
            createdUtc,
            deletedUtc: null);

    public static ConnectionProfile Rehydrate(
        ConnectionProfileId id,
        ConnectionProviderKind provider,
        ConnectionProfileMetadata metadata,
        ConnectionEndpoint endpoint,
        ConnectionAuthentication authentication,
        ConnectionOperationalOptions operationalOptions,
        bool isEnabled,
        long version,
        DateTimeOffset createdUtc,
        DateTimeOffset updatedUtc,
        DateTimeOffset? deletedUtc) =>
        new(id, provider, metadata, endpoint, authentication, operationalOptions, isEnabled, version,
            createdUtc, updatedUtc, deletedUtc);

    public void Validate()
    {
        if (Id.IsEmpty)
        {
            throw new ArgumentException("The profile identifier cannot be empty.", nameof(Id));
        }

        ArgumentNullException.ThrowIfNull(Metadata);
        ArgumentNullException.ThrowIfNull(Endpoint);
        ArgumentNullException.ThrowIfNull(Authentication);
        ArgumentNullException.ThrowIfNull(OperationalOptions);
        if (!Enum.IsDefined(Provider) || Provider != Endpoint.Provider)
        {
            throw new ArgumentException("The profile provider and endpoint type must match.", nameof(Provider));
        }

        if (Version <= 0 || createdOrUpdatedInvalid())
        {
            throw new ArgumentException("The profile version and UTC timestamps must be valid.");
        }

        if (DeletedUtc is not null && IsEnabled)
        {
            throw new ArgumentException("A deleted connection profile cannot remain enabled.", nameof(IsEnabled));
        }

        if (Endpoint is SftpEndpoint { ServerOptions.JumpConnectionId: { } jump } && jump == Id)
        {
            throw new ArgumentException("A connection cannot be its own jump host.", nameof(Endpoint));
        }

        ValidateAuthentication();
        return;

        bool createdOrUpdatedInvalid() =>
            CreatedUtc.Offset != TimeSpan.Zero || UpdatedUtc.Offset != TimeSpan.Zero ||
            UpdatedUtc < CreatedUtc ||
            (DeletedUtc is { } deleted &&
                (deleted.Offset != TimeSpan.Zero || deleted < CreatedUtc));
    }

    private void ValidateAuthentication()
    {
        var valid = Provider switch
        {
            ConnectionProviderKind.Local => Authentication is NoAuthentication,
            ConnectionProviderKind.S3 => Authentication is
                S3DefaultCredentialChainAuthentication or
                CredentialReferenceAuthentication or
                S3AccessKeyAuthentication,
            ConnectionProviderKind.Ftp or ConnectionProviderKind.Ftps =>
                Authentication is NoAuthentication or UsernamePasswordAuthentication,
            // A server that wants a key and then the account password takes both, as an SSH
            // terminal's does: the storage library offers them in the order OpenSSH does.
            ConnectionProviderKind.Sftp =>
                Authentication is UsernamePasswordAuthentication or SftpPrivateKeyAuthentication or
                    SshPrivateKeyPasswordAuthentication,
            ConnectionProviderKind.Ssh =>
                Authentication is UsernamePasswordAuthentication or SftpPrivateKeyAuthentication or
                    SshPrivateKeyPasswordAuthentication,
            // Digest, NTLM and Negotiate answer a challenge with a user name and password, so a
            // scheme other than Basic means nothing without them.
            ConnectionProviderKind.WebDav =>
                Authentication is UsernamePasswordAuthentication ||
                (Authentication is NoAuthentication or BearerTokenAuthentication &&
                    Endpoint is WebDavEndpoint { CredentialScheme: HttpCredentialScheme.Basic }),
            // A connection string names its own endpoint, so it comes without a service URL, and
            // every other sign-in needs one; plain HTTP can only come from a connection string.
            ConnectionProviderKind.AzureBlob => Endpoint is AzureBlobEndpoint azure &&
                (Authentication is AzureConnectionStringAuthentication
                    ? azure.ServiceUri is null
                    : Authentication is AzureSharedKeyAuthentication or AzureSasTokenAuthentication or
                        AmbientCredentialAuthentication && azure.ServiceUri is not null),
            // No sign-in at all reads a public bucket, or an emulator that checks nothing.
            ConnectionProviderKind.GoogleCloudStorage => Authentication is
                GoogleServiceAccountAuthentication or AmbientCredentialAuthentication or NoAuthentication,
            // Keystone and TempAuth (a user name and password) sign in at the authentication URL; a
            // pre-issued token goes straight to the storage URL. Only Keystone has a catalog with regions.
            ConnectionProviderKind.OpenStackSwift => Endpoint is SwiftEndpoint swift && Authentication switch
            {
                KeystonePasswordAuthentication => swift.AuthenticationUrl is not null,
                UsernamePasswordAuthentication => swift.AuthenticationUrl is not null && swift.Region is null,
                BearerTokenAuthentication => swift.StorageUrl is not null && swift.AuthenticationUrl is null &&
                    swift.Region is null,
                _ => false
            },
            _ => false
        };
        if (!valid)
        {
            throw new ArgumentException(
                $"Authentication type {Authentication.GetType().Name} is not valid for {Provider}.",
                nameof(Authentication));
        }
    }
}
