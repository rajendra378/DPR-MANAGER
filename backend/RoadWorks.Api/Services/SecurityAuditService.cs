using Npgsql;

namespace RoadWorks.Api.Services;

/// <summary>Writes security events without recording passwords, hashes or document contents.</summary>
public interface ISecurityAuditService
{
    Task Write(long? actorUserId, string action, long? targetUserId, CancellationToken ct);
}

public sealed class SecurityAuditService(NpgsqlDataSource source) : ISecurityAuditService
{
    public async Task Write(long? actorUserId, string action, long? targetUserId, CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            INSERT INTO security_audit_log(actor_user_id,target_user_id,action)
            VALUES($1,$2,$3)
            """, connection);
        command.Parameters.Add(new NpgsqlParameter { Value = actorUserId ?? (object)DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { Value = targetUserId ?? (object)DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { Value = action });
        await command.ExecuteNonQueryAsync(ct);
    }
}
