using System.Text.Json.Serialization;

namespace StorageHub.Contracts.Ipc;

/// <summary>The independently versioned saved-connection management contract.</summary>
public static class ConnectionProfileIpcContract
{
    public const int CurrentVersion = 2;

    public static bool IsSupported(int version) => version == CurrentVersion;
}

public static class ConnectionProfileIpcMessageTypes
{
    public const string GetRequest = "connection.profile.get.request";
    public const string GetResponse = "connection.profile.get.response";
    public const string CreateRequest = "connection.profile.create.request";
    public const string CreateResponse = "connection.profile.create.response";
    public const string UpdateRequest = "connection.profile.update.request";
    public const string UpdateResponse = "connection.profile.update.response";
    public const string DeleteRequest = "connection.profile.delete.request";
    public const string DeleteResponse = "connection.profile.delete.response";
}

public static class ConnectionProfileIpcLimits
{
    public const int MaximumDisplayNameLength = 128;
    public const int MaximumFolderPathLength = 512;
    public const int MaximumTagCount = 64;
    public const int MaximumTagLength = 64;
    public const int MaximumPathLength = 8_192;
    public const int MaximumEndpointLength = 2_048;
    public const int MaximumUsernameLength = 256;
    public const int MaximumIconKeyLength = 64;
    public const int MaximumEncodingNameLength = 64;
}

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionProfileType>))]
public enum ConnectionProfileType
{
    Storage = 0,
    Client = 1
}

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionTlsCertificatePolicy>))]
public enum ConnectionTlsCertificatePolicy
{
    SystemTrust = 1,
    Pinned = 2,
    TrustOnFirstUse = 3
}

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionSshHostKeyPolicy>))]
public enum ConnectionSshHostKeyPolicy
{
    Pinned = 1,
    TrustOnFirstUse = 2
}

/// <summary>How a WebDAV server takes a user name and password; only WebDAV sets anything but Basic.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ConnectionHttpCredentialScheme>))]
public enum ConnectionHttpCredentialScheme
{
    Basic = 1,
    Digest = 2,
    Ntlm = 3,
    Negotiate = 4
}

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionFtpsTlsMode>))]
public enum ConnectionFtpsTlsMode
{
    Explicit = 1,
    Implicit = 2
}

public enum ConnectionFtpListingFormat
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

public enum ConnectionFtpDataConnectionMode
{
    Passive = 0,
    Active = 1
}

/// <summary>An FTP or FTPS server's options beyond where it is; null on the endpoint means the defaults.</summary>
public sealed record ConnectionFtpOptionsDocument(
    string? ServerTimeZone = null,
    ConnectionFtpListingFormat ListingFormat = ConnectionFtpListingFormat.Auto,
    ConnectionFtpDataConnectionMode DataConnectionMode = ConnectionFtpDataConnectionMode.Passive,
    int? ActivePortMinimum = null,
    int? ActivePortMaximum = null,
    string? ActiveExternalAddress = null)
{
    public bool HasValidBounds =>
        ConnectionProfileMetadataDocument.IsSafeText(ServerTimeZone, 64) &&
        Enum.IsDefined(ListingFormat) &&
        Enum.IsDefined(DataConnectionMode) &&
        ActivePortMinimum is null or >= 1024 and <= 65_535 &&
        ActivePortMaximum is null or >= 1024 and <= 65_535 &&
        ConnectionProfileMetadataDocument.IsSafeText(ActiveExternalAddress, 45);
}

/// <summary>
/// An SFTP server's options beyond where it is; null on the endpoint means the defaults. The
/// algorithm lists are comma-separated in preference order, and the jump connection is a saved
/// SFTP or SSH connection's id.
/// </summary>
public sealed record ConnectionSftpOptionsDocument(
    Guid? JumpConnectionId = null,
    string? KeyExchangeAlgorithms = null,
    string? Ciphers = null,
    string? MacAlgorithms = null,
    string? HostKeyAlgorithms = null,
    int? MaximumSessions = null,
    int? KeepAliveSeconds = null)
{
    public bool HasValidBounds =>
        JumpConnectionId != Guid.Empty &&
        ConnectionProfileMetadataDocument.IsSafeText(KeyExchangeAlgorithms, 2_048) &&
        ConnectionProfileMetadataDocument.IsSafeText(Ciphers, 2_048) &&
        ConnectionProfileMetadataDocument.IsSafeText(MacAlgorithms, 2_048) &&
        ConnectionProfileMetadataDocument.IsSafeText(HostKeyAlgorithms, 2_048) &&
        MaximumSessions is null or >= 1 and <= 64 &&
        KeepAliveSeconds is null or >= 1 and <= 3_600;
}

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionAuthenticationKind>))]
public enum ConnectionAuthenticationKind
{
    None = 1,
    S3DefaultCredentialChain = 2,
    CredentialReference = 3,
    UsernamePassword = 4,
    S3AccessKey = 5,
    SftpPrivateKey = 6,
    SshPrivateKeyPassword = 7,

    /// <summary>
    /// An HTTP bearer token, for WebDAV. The token's vault reference travels in
    /// <see cref="ConnectionAuthenticationDocument.SessionTokenReference"/>, the document's slot for a
    /// token, so no new field can be filled for any other kind.
    /// </summary>
    BearerToken = 8,

    /// <summary>
    /// The agent's own platform identity (Azure's identity chain, Google's Application Default
    /// Credentials); nothing travels with it.
    /// </summary>
    AmbientCredential = 9,

    /// <summary>
    /// An Azure account's name and shared key: the name in <see cref="ConnectionAuthenticationDocument.Username"/>,
    /// the key's vault reference in <see cref="ConnectionAuthenticationDocument.SecretKeyReference"/>.
    /// </summary>
    AzureSharedKey = 10,

    /// <summary>An Azure SAS token, its vault reference in the document's token slot.</summary>
    AzureSasToken = 11,

    /// <summary>An Azure connection string, its vault reference in the document's secret-key slot.</summary>
    AzureConnectionString = 12,

    /// <summary>A Google Cloud service-account key file, its vault reference in the document's secret-key slot.</summary>
    GoogleServiceAccount = 13,

    /// <summary>
    /// An OpenStack Keystone v3 password: the user in <see cref="ConnectionAuthenticationDocument.Username"/>,
    /// the password's vault reference in <see cref="ConnectionAuthenticationDocument.PasswordReference"/>,
    /// and the project and domains in <see cref="ConnectionAuthenticationDocument.Keystone"/>.
    /// </summary>
    KeystonePassword = 14
}

/// <summary>The Keystone project a token is scoped to, and the domains of the user and the project.</summary>
public sealed record ConnectionKeystoneDocument(
    string ProjectName,
    string UserDomainName = "Default",
    string ProjectDomainName = "Default")
{
    public bool HasValidBounds =>
        ConnectionProfileMetadataDocument.IsSafeText(ProjectName, 255, required: true) &&
        ConnectionProfileMetadataDocument.IsSafeText(UserDomainName, 255, required: true) &&
        ConnectionProfileMetadataDocument.IsSafeText(ProjectDomainName, 255, required: true);
}

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionSftpPrivateKeyFormat>))]
public enum ConnectionSftpPrivateKeyFormat
{
    OpenSsh = 1,
    Pem = 2,
    Pkcs8 = 3,
    Putty = 4,
    SshCom = 5
}

[JsonConverter(typeof(JsonStringEnumConverter<ConnectionProfileWriteStatus>))]
public enum ConnectionProfileWriteStatus
{
    Succeeded = 1,
    NotFound = 2,
    VersionConflict = 3,
    NameConflict = 4,
    Deleted = 5,
    ValidationFailed = 6,
    Unavailable = 7
}

public sealed record ConnectionProfileMetadataDocument(
    string DisplayName,
    string? FolderPath = null,
    string[]? Tags = null,
    bool IsFavorite = false,
    string? HomePath = null,
    string? UploadPath = null,
    string? DownloadPath = null,
    string? IconKey = null,
    string? AccentColor = null,
    Guid? GroupId = null)
{
    public bool HasValidBounds =>
        GroupId != Guid.Empty &&
        IsSafeText(DisplayName, ConnectionProfileIpcLimits.MaximumDisplayNameLength, required: true) &&
        IsSafeText(FolderPath, ConnectionProfileIpcLimits.MaximumFolderPathLength) &&
        Tags is not null && Tags.Length <= ConnectionProfileIpcLimits.MaximumTagCount &&
        Tags.All(static tag => IsSafeText(tag, ConnectionProfileIpcLimits.MaximumTagLength, required: true)) &&
        IsSafePath(HomePath, 2_048) &&
        IsSafePath(UploadPath, 2_048) &&
        IsSafePath(DownloadPath, 2_048) &&
        IsSafeText(IconKey, ConnectionProfileIpcLimits.MaximumIconKeyLength) &&
        IsValidAccentColor(AccentColor);

    internal static bool IsSafeText(string? value, int maximumLength, bool required = false) =>
        value is null
            ? !required
            : (!required || !string.IsNullOrWhiteSpace(value)) &&
              value.Length <= maximumLength &&
              !value.Any(char.IsControl);

    internal static bool IsSafePath(string? value, int maximumLength) =>
        IsSafeText(value, maximumLength) &&
        (value is null || !value.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Any(static segment => segment == ".."));

    internal static bool IsValidAccentColor(string? value) => value is null ||
        value.Length == 7 && value[0] == '#' && value.AsSpan(1).ToArray().All(Uri.IsHexDigit);

}

/// <summary>
/// A provider-discriminated endpoint document. The agent rejects values in fields that do not
/// belong to the selected provider, so unused strings cannot be used to smuggle secret material.
/// </summary>
/// <remarks>
/// WebDAV's URL travels in <see cref="ServiceEndpoint"/>, path and all, and plain HTTP in
/// <see cref="AllowInsecureTransport"/>, as S3's do; its certificate trust and client certificate
/// use the same fields as FTPS. An Azure container travels in <see cref="Bucket"/>, its prefix in
/// <see cref="RootPath"/> and its Blob service URL, absent for a connection string, in
/// <see cref="ServiceEndpoint"/>. A Cloud Storage bucket travels the same way, its service URL
/// absent for Google's own and plain HTTP, for an emulator, in <see cref="AllowInsecureTransport"/>.
/// A Swift container travels in <see cref="Bucket"/> too, with its authentication URL in
/// <see cref="ServiceEndpoint"/>, its storage URL in <see cref="StorageUrl"/> (Swift's alone) and
/// its Keystone region in <see cref="Region"/>.
/// </remarks>
public sealed record ConnectionEndpointDocument(
    StorageConnectionProvider Provider,
    string? RootPath = null,
    string? Host = null,
    int? Port = null,
    string? Bucket = null,
    string? Region = null,
    string? ServiceEndpoint = null,
    bool ForcePathStyle = false,
    ConnectionTlsCertificatePolicy TlsPolicy = ConnectionTlsCertificatePolicy.SystemTrust,
    bool AllowInsecureTransport = false,
    ConnectionFtpsTlsMode FtpsTlsMode = ConnectionFtpsTlsMode.Explicit,
    string? ClientCertificatePfxReference = null,
    string? ClientCertificatePasswordReference = null,
    ConnectionSshHostKeyPolicy SshHostKeyPolicy = ConnectionSshHostKeyPolicy.Pinned,
    ConnectionFtpOptionsDocument? Ftp = null,
    ConnectionSftpOptionsDocument? Sftp = null,
    ConnectionHttpCredentialScheme HttpCredentialScheme = ConnectionHttpCredentialScheme.Basic,
    string? StorageUrl = null)
{
    public bool HasValidBounds =>
        Enum.IsDefined(HttpCredentialScheme) &&
        (StorageUrl is null || Provider == StorageConnectionProvider.OpenStackSwift) &&
        ConnectionProfileMetadataDocument.IsSafeText(StorageUrl, ConnectionProfileIpcLimits.MaximumEndpointLength) &&
        (HttpCredentialScheme == ConnectionHttpCredentialScheme.Basic || Provider == StorageConnectionProvider.WebDav) &&
        (Ftp is null || Ftp.HasValidBounds &&
            Provider is StorageConnectionProvider.Ftp or StorageConnectionProvider.Ftps) &&
        (Sftp is null || Sftp.HasValidBounds && Provider == StorageConnectionProvider.Sftp) &&
        Enum.IsDefined(Provider) &&
        ConnectionProfileMetadataDocument.IsSafePath(RootPath, ConnectionProfileIpcLimits.MaximumPathLength) &&
        ConnectionProfileMetadataDocument.IsSafeText(Host, 253) &&
        Port is null or >= 1 and <= 65_535 &&
        // Swift allows a container name of 256; S3, Azure and Google names are far shorter.
        ConnectionProfileMetadataDocument.IsSafeText(Bucket, 256) &&
        ConnectionProfileMetadataDocument.IsSafeText(Region, 128) &&
        ConnectionProfileMetadataDocument.IsSafeText(ServiceEndpoint, ConnectionProfileIpcLimits.MaximumEndpointLength) &&
        Enum.IsDefined(TlsPolicy) &&
        Enum.IsDefined(FtpsTlsMode) &&
        Enum.IsDefined(SshHostKeyPolicy) &&
        IsOpaqueSecretReference(ClientCertificatePfxReference) &&
        IsOpaqueSecretReference(ClientCertificatePasswordReference) &&
        HasProviderShape();

    public static bool IsOpaqueSecretReference(string? value) => value is null ||
        value.Length == 47 && value.StartsWith("shs_", StringComparison.Ordinal) &&
        value.AsSpan(4).ToArray().All(static character =>
            char.IsAsciiLetterOrDigit(character) || character is '-' or '_');

    private bool HasProviderShape() => Provider switch
    {
        StorageConnectionProvider.Local =>
            Present(RootPath) && Empty(Host) && Port is null && Empty(Bucket) && Empty(Region) &&
            Empty(ServiceEndpoint) && !ForcePathStyle && !AllowInsecureTransport &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            HasDefaultNonProviderPolicies(),
        StorageConnectionProvider.S3 =>
            Empty(Host) && Port is null && Present(Bucket) && Present(Region) &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            FtpsTlsMode == ConnectionFtpsTlsMode.Explicit &&
            SshHostKeyPolicy == ConnectionSshHostKeyPolicy.Pinned,
        StorageConnectionProvider.Ftp =>
            Present(Host) && Port is not null && AllowInsecureTransport && Empty(Bucket) &&
            Empty(Region) && Empty(ServiceEndpoint) && !ForcePathStyle &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            HasDefaultNonProviderPolicies(),
        StorageConnectionProvider.Ftps =>
            Present(Host) && Port is not null && Empty(Bucket) && Empty(Region) &&
            Empty(ServiceEndpoint) && !ForcePathStyle && !AllowInsecureTransport &&
            // A PFX may carry no password; a password without a PFX describes nothing.
            (!Empty(ClientCertificatePasswordReference) ? !Empty(ClientCertificatePfxReference) : true) &&
            SshHostKeyPolicy == ConnectionSshHostKeyPolicy.Pinned,
        StorageConnectionProvider.Sftp =>
            Present(Host) && Port is not null && Empty(Bucket) && Empty(Region) &&
            Empty(ServiceEndpoint) && !ForcePathStyle && !AllowInsecureTransport &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            TlsPolicy == ConnectionTlsCertificatePolicy.SystemTrust &&
            FtpsTlsMode == ConnectionFtpsTlsMode.Explicit,
        StorageConnectionProvider.Ssh =>
            Present(Host) && Port is not null && Empty(RootPath) && Empty(Bucket) && Empty(Region) &&
            Empty(ServiceEndpoint) && !ForcePathStyle && !AllowInsecureTransport &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            TlsPolicy == ConnectionTlsCertificatePolicy.SystemTrust &&
            FtpsTlsMode == ConnectionFtpsTlsMode.Explicit,
        StorageConnectionProvider.WebDav =>
            Present(ServiceEndpoint) && Empty(Host) && Port is null && Empty(Bucket) && Empty(Region) &&
            !ForcePathStyle &&
            (!Empty(ClientCertificatePasswordReference) ? !Empty(ClientCertificatePfxReference) : true) &&
            FtpsTlsMode == ConnectionFtpsTlsMode.Explicit &&
            SshHostKeyPolicy == ConnectionSshHostKeyPolicy.Pinned,
        // Plain HTTP can only come from a connection string, which is when there is no service URL.
        StorageConnectionProvider.AzureBlob =>
            Present(Bucket) && Empty(Host) && Port is null && Empty(Region) && !ForcePathStyle &&
            (!AllowInsecureTransport || Empty(ServiceEndpoint)) &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            HasDefaultNonProviderPolicies(),
        // Plain HTTP is a property of a service URL, so it means nothing without one.
        StorageConnectionProvider.GoogleCloudStorage =>
            Present(Bucket) && Empty(Host) && Port is null && Empty(Region) && !ForcePathStyle &&
            (!AllowInsecureTransport || Present(ServiceEndpoint)) &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            HasDefaultNonProviderPolicies(),
        // Somewhere to sign in, somewhere to send a token, or both.
        StorageConnectionProvider.OpenStackSwift =>
            Present(Bucket) && Empty(Host) && Port is null && !ForcePathStyle &&
            (Present(ServiceEndpoint) || Present(StorageUrl)) &&
            Empty(ClientCertificatePfxReference) && Empty(ClientCertificatePasswordReference) &&
            HasDefaultNonProviderPolicies(),
        _ => false
    };

    private bool HasDefaultNonProviderPolicies() =>
        TlsPolicy == ConnectionTlsCertificatePolicy.SystemTrust &&
        FtpsTlsMode == ConnectionFtpsTlsMode.Explicit &&
        SshHostKeyPolicy == ConnectionSshHostKeyPolicy.Pinned;

    private static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);

    private static bool Empty(string? value) => string.IsNullOrEmpty(value);
}

public sealed record ConnectionAuthenticationDocument(
    ConnectionAuthenticationKind Kind,
    string? Username = null,
    Guid? CredentialReferenceId = null,
    string? PasswordReference = null,
    string? AccessKeyReference = null,
    string? SecretKeyReference = null,
    string? SessionTokenReference = null,
    string? PrivateKeyReference = null,
    string? PrivateKeyPassphraseReference = null,
    ConnectionSftpPrivateKeyFormat PrivateKeyFormat = ConnectionSftpPrivateKeyFormat.OpenSsh,
    ConnectionKeystoneDocument? Keystone = null)
{
    public bool HasValidBounds =>
        Enum.IsDefined(Kind) &&
        (Keystone is null ? Kind != ConnectionAuthenticationKind.KeystonePassword
            : Kind == ConnectionAuthenticationKind.KeystonePassword && Keystone.HasValidBounds) &&
        ConnectionProfileMetadataDocument.IsSafeText(
            Username,
            ConnectionProfileIpcLimits.MaximumUsernameLength) &&
        (CredentialReferenceId is null || CredentialReferenceId.Value != Guid.Empty) &&
        ConnectionEndpointDocument.IsOpaqueSecretReference(PasswordReference) &&
        ConnectionEndpointDocument.IsOpaqueSecretReference(AccessKeyReference) &&
        ConnectionEndpointDocument.IsOpaqueSecretReference(SecretKeyReference) &&
        ConnectionEndpointDocument.IsOpaqueSecretReference(SessionTokenReference) &&
        ConnectionEndpointDocument.IsOpaqueSecretReference(PrivateKeyReference) &&
        ConnectionEndpointDocument.IsOpaqueSecretReference(PrivateKeyPassphraseReference) &&
        Enum.IsDefined(PrivateKeyFormat) &&
        HasKindShape();

    private bool HasKindShape()
    {
        var hasUsername = Present(Username);
        var hasCredential = CredentialReferenceId is not null;
        var hasPassword = Present(PasswordReference);
        var hasAccess = Present(AccessKeyReference);
        var hasSecret = Present(SecretKeyReference);
        var hasToken = Present(SessionTokenReference);
        var hasKey = Present(PrivateKeyReference);
        var hasPassphrase = Present(PrivateKeyPassphraseReference);
        return Kind switch
        {
            ConnectionAuthenticationKind.None or ConnectionAuthenticationKind.S3DefaultCredentialChain or
                ConnectionAuthenticationKind.AmbientCredential =>
                !hasUsername && !hasCredential && !hasPassword && !hasAccess && !hasSecret &&
                !hasToken && !hasKey && !hasPassphrase,
            ConnectionAuthenticationKind.CredentialReference =>
                !hasUsername && hasCredential && !hasPassword && !hasAccess && !hasSecret &&
                !hasToken && !hasKey && !hasPassphrase,
            ConnectionAuthenticationKind.UsernamePassword or ConnectionAuthenticationKind.KeystonePassword =>
                hasUsername && !hasCredential && hasPassword && !hasAccess && !hasSecret &&
                !hasToken && !hasKey && !hasPassphrase,
            ConnectionAuthenticationKind.S3AccessKey =>
                !hasUsername && !hasCredential && !hasPassword && hasAccess && hasSecret &&
                !hasKey && !hasPassphrase,
            ConnectionAuthenticationKind.SftpPrivateKey =>
                hasUsername && !hasCredential && !hasPassword && !hasAccess && !hasSecret &&
                !hasToken && hasKey,
            ConnectionAuthenticationKind.SshPrivateKeyPassword =>
                hasUsername && !hasCredential && hasPassword && !hasAccess && !hasSecret &&
                !hasToken && hasKey,
            ConnectionAuthenticationKind.BearerToken or ConnectionAuthenticationKind.AzureSasToken =>
                !hasUsername && !hasCredential && !hasPassword && !hasAccess && !hasSecret &&
                hasToken && !hasKey && !hasPassphrase,
            ConnectionAuthenticationKind.AzureSharedKey =>
                hasUsername && !hasCredential && !hasPassword && !hasAccess && hasSecret &&
                !hasToken && !hasKey && !hasPassphrase,
            ConnectionAuthenticationKind.AzureConnectionString or ConnectionAuthenticationKind.GoogleServiceAccount =>
                !hasUsername && !hasCredential && !hasPassword && !hasAccess && hasSecret &&
                !hasToken && !hasKey && !hasPassphrase,
            _ => false
        };
    }

    private static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);
}

public sealed record ConnectionOperationalOptionsDocument(
    int ConnectTimeoutSeconds = 30,
    int OperationTimeoutSeconds = 60,
    int MaximumRetryAttempts = 3,
    int InitialRetryDelayMilliseconds = 250,
    int MaximumRetryDelayMilliseconds = 5_000,
    string? ProxyEndpoint = null,
    string? ProxyUsername = null,
    string? ProxyPasswordReference = null,
    long? UploadBytesPerSecond = null,
    long? DownloadBytesPerSecond = null,
    string EncodingName = "utf-8")
{
    public bool HasValidBounds =>
        ConnectTimeoutSeconds is >= 1 and <= 600 &&
        OperationTimeoutSeconds is >= 1 and <= 86_400 &&
        MaximumRetryAttempts is >= 0 and <= 20 &&
        InitialRetryDelayMilliseconds is >= 0 and <= 300_000 &&
        MaximumRetryDelayMilliseconds >= InitialRetryDelayMilliseconds &&
        MaximumRetryDelayMilliseconds <= 3_600_000 &&
        ConnectionProfileMetadataDocument.IsSafeText(
            ProxyEndpoint,
            ConnectionProfileIpcLimits.MaximumEndpointLength) &&
        ConnectionProfileMetadataDocument.IsSafeText(ProxyUsername, 256) &&
        ConnectionProfileMetadataDocument.IsSafeText(ProxyPasswordReference, 256) &&
        UploadBytesPerSecond is null or > 0 &&
        DownloadBytesPerSecond is null or > 0 &&
        ConnectionProfileMetadataDocument.IsSafeText(
            EncodingName,
            ConnectionProfileIpcLimits.MaximumEncodingNameLength,
            required: true) &&
        (ProxyEndpoint is not null || ProxyUsername is null && ProxyPasswordReference is null);
}

/// <summary>A complete profile draft containing references, but never secret values.</summary>
public sealed record ConnectionProfileDraft(
    ConnectionProfileMetadataDocument Metadata,
    ConnectionEndpointDocument Endpoint,
    ConnectionAuthenticationDocument Authentication,
    ConnectionOperationalOptionsDocument OperationalOptions,
    bool IsEnabled = true,
    ConnectionProfileType Type = ConnectionProfileType.Storage)
{
    public bool HasValidBounds =>
        Enum.IsDefined(Type) &&
        Metadata is { HasValidBounds: true } &&
        Endpoint is { HasValidBounds: true } &&
        Authentication is { HasValidBounds: true } &&
        OperationalOptions is { HasValidBounds: true } &&
        HasCompatibleAuthentication() &&
        (Type == ConnectionProfileType.Client
            ? Endpoint.Provider == StorageConnectionProvider.Ssh
            : Endpoint.Provider != StorageConnectionProvider.Ssh);

    private bool HasCompatibleAuthentication() => Endpoint.Provider switch
    {
        StorageConnectionProvider.Local => Authentication.Kind == ConnectionAuthenticationKind.None,
        StorageConnectionProvider.S3 => Authentication.Kind is
            ConnectionAuthenticationKind.S3DefaultCredentialChain or
            ConnectionAuthenticationKind.CredentialReference or
            ConnectionAuthenticationKind.S3AccessKey,
        StorageConnectionProvider.Ftp or StorageConnectionProvider.Ftps => Authentication.Kind is
            ConnectionAuthenticationKind.None or ConnectionAuthenticationKind.UsernamePassword,
        StorageConnectionProvider.Sftp or StorageConnectionProvider.Ssh => Authentication.Kind is
            ConnectionAuthenticationKind.UsernamePassword or ConnectionAuthenticationKind.SftpPrivateKey or
            ConnectionAuthenticationKind.SshPrivateKeyPassword,
        // Digest, NTLM and Negotiate answer a challenge with a user name and password.
        StorageConnectionProvider.WebDav => Authentication.Kind == ConnectionAuthenticationKind.UsernamePassword ||
            (Authentication.Kind is ConnectionAuthenticationKind.None or ConnectionAuthenticationKind.BearerToken &&
                Endpoint.HttpCredentialScheme == ConnectionHttpCredentialScheme.Basic),
        // A connection string names its own endpoint; every other Azure sign-in needs the service URL.
        StorageConnectionProvider.AzureBlob => Authentication.Kind == ConnectionAuthenticationKind.AzureConnectionString
            ? string.IsNullOrEmpty(Endpoint.ServiceEndpoint)
            : Authentication.Kind is ConnectionAuthenticationKind.AzureSharedKey or
                ConnectionAuthenticationKind.AzureSasToken or ConnectionAuthenticationKind.AmbientCredential &&
                !string.IsNullOrWhiteSpace(Endpoint.ServiceEndpoint),
        // No sign-in reads a public bucket, or an emulator that checks nothing.
        StorageConnectionProvider.GoogleCloudStorage => Authentication.Kind is
            ConnectionAuthenticationKind.GoogleServiceAccount or ConnectionAuthenticationKind.AmbientCredential or
            ConnectionAuthenticationKind.None,
        // Keystone and TempAuth sign in at the authentication URL; a pre-issued token goes straight
        // to the storage URL. Only Keystone's catalog has regions.
        StorageConnectionProvider.OpenStackSwift => Authentication.Kind switch
        {
            ConnectionAuthenticationKind.KeystonePassword => Present(Endpoint.ServiceEndpoint),
            ConnectionAuthenticationKind.UsernamePassword =>
                Present(Endpoint.ServiceEndpoint) && string.IsNullOrEmpty(Endpoint.Region),
            ConnectionAuthenticationKind.BearerToken =>
                Present(Endpoint.StorageUrl) && string.IsNullOrEmpty(Endpoint.ServiceEndpoint) &&
                string.IsNullOrEmpty(Endpoint.Region),
            _ => false
        },
        _ => false
    };

    private static bool Present(string? value) => !string.IsNullOrWhiteSpace(value);
}

public sealed record ConnectionProfileDocument(
    Guid ConnectionId,
    long Version,
    ConnectionProfileDraft Draft,
    DateTimeOffset CreatedUtc,
    DateTimeOffset UpdatedUtc)
{
    public bool HasValidBounds =>
        ConnectionId != Guid.Empty &&
        Version > 0 &&
        Draft is { HasValidBounds: true } &&
        CreatedUtc.Offset == TimeSpan.Zero &&
        UpdatedUtc.Offset == TimeSpan.Zero &&
        UpdatedUtc >= CreatedUtc;
}

public sealed record ConnectionProfileGetRequest(
    int ContractVersion,
    Guid ConnectionId)
{
    public bool HasValidBounds => ContractVersion > 0 && ConnectionId != Guid.Empty;
}

public sealed record ConnectionProfileGetResponse(
    int ContractVersion,
    ConnectionProfileDocument? Profile,
    StorageIpcFailure? Failure = null);

public sealed record ConnectionProfileCreateRequest(
    int ContractVersion,
    ConnectionProfileDraft Draft)
{
    public bool HasValidBounds => ContractVersion > 0 && Draft is { HasValidBounds: true };
}

public sealed record ConnectionProfileUpdateRequest(
    int ContractVersion,
    Guid ConnectionId,
    long ExpectedVersion,
    ConnectionProfileDraft Draft)
{
    public bool HasValidBounds =>
        ContractVersion > 0 &&
        ConnectionId != Guid.Empty &&
        ExpectedVersion > 0 &&
        Draft is { HasValidBounds: true };
}

public sealed record ConnectionProfileDeleteRequest(
    int ContractVersion,
    Guid ConnectionId,
    long ExpectedVersion)
{
    public bool HasValidBounds =>
        ContractVersion > 0 && ConnectionId != Guid.Empty && ExpectedVersion > 0;
}

public sealed record ConnectionProfileWriteResponse(
    int ContractVersion,
    ConnectionProfileWriteStatus Status,
    ConnectionProfileDocument? Profile = null,
    long? ActualVersion = null,
    StorageIpcFailure? Failure = null);
