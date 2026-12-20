using Microsoft.Data.Sqlite;

namespace StorageHub.Persistence;

/// <summary>
/// Lets a transfer say which dropped or pasted folder it came with, so the queue can show a folder
/// of fifty thousand files as one row that opens. The group sits beside the immutable intent, in
/// columns of its own, because nothing about how the transfer runs depends on it; a transfer queued
/// before this, or on its own, has none.
/// </summary>
public sealed class TransferGroupsSchemaMigration : IDatabaseMigration
{
    public const int SchemaVersion = 21;
    public int Version => SchemaVersion;
    public string Name => "transfer-groups";

    public async ValueTask ApplyAsync(
        SqliteConnection connection,
        SqliteTransaction transaction,
        CancellationToken cancellationToken = default)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = SchemaSql;
        await command.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
    }

    private const string SchemaSql = """
        ALTER TABLE transfer_jobs ADD COLUMN group_id TEXT NULL;
        ALTER TABLE transfer_jobs ADD COLUMN group_name TEXT NULL;
        ALTER TABLE transfer_jobs ADD COLUMN group_source_path TEXT NULL;
        ALTER TABLE transfer_jobs ADD COLUMN group_destination_path TEXT NULL;

        CREATE INDEX ix_transfer_jobs_group
            ON transfer_jobs(group_id, state)
            WHERE group_id IS NOT NULL;
        """;
}
