using Npgsql;
using RoadWorks.Api.Contracts;

namespace RoadWorks.Api.Services;

public interface IUserManagementService
{
    Task<IReadOnlyList<UserResponse>> List(CancellationToken ct);
    Task<UserResponse> Create(CreateUserRequest request, CancellationToken ct);
    Task<UserResponse?> ChangeRole(long id, ChangeUserRoleRequest request, CancellationToken ct);
    Task<UserResponse?> ChangeStatus(long id, ChangeUserStatusRequest request, CancellationToken ct);
    Task<bool> ResetPassword(long id, ResetUserPasswordRequest request, CancellationToken ct);
}

public sealed class UserManagementService(NpgsqlDataSource source, ISecurityAuditService audit, IHttpContextAccessor httpContext) : IUserManagementService
{
    public async Task<IReadOnlyList<UserResponse>> List(CancellationToken ct)
    {
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var command = new NpgsqlCommand("""
            SELECT user_id,username,email,role,active,created_at
            FROM users
            WHERE password_hash <> '!LOGIN_DISABLED'
            ORDER BY username
            """, connection);
        await using var reader = await command.ExecuteReaderAsync(ct);
        var result = new List<UserResponse>();
        while (await reader.ReadAsync(ct)) result.Add(AuthService.ReadUser(reader));
        return result;
    }

    public async Task<UserResponse> Create(CreateUserRequest request, CancellationToken ct)
    {
        var username = AuthService.NormalizeUsername(request.Username);
        var email = AuthService.NormalizeEmail(request.Email);
        var password = AuthService.ValidatePassword(request.Password);
        var role = NormalizeAssignableRole(request.Role);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = new NpgsqlCommand("""
            INSERT INTO users(username,email,password_hash,role,active)
            VALUES($1,$2,$3,$4,TRUE)
            RETURNING user_id,username,email,role,active,created_at
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = username });
        command.Parameters.Add(new NpgsqlParameter { Value = email ?? (object)DBNull.Value });
        command.Parameters.Add(new NpgsqlParameter { Value = PasswordSecurity.Hash(password) });
        command.Parameters.Add(new NpgsqlParameter { Value = role });
        await using var reader = await command.ExecuteReaderAsync(ct);
        AuthService.Require(await reader.ReadAsync(ct), "The user could not be created.");
        var result = AuthService.ReadUser(reader);
        await reader.DisposeAsync();
        await transaction.CommitAsync(ct);
        var actor = RequestIdentity.Get(httpContext.HttpContext)?.Id;
        await audit.Write(actor, "USER_CREATED", result.Id, ct);
        if (result.Role == AppRoles.Admin) await audit.Write(actor, "ADDITIONAL_ADMIN_CREATED", result.Id, ct);
        return result;
    }

    public async Task<UserResponse?> ChangeRole(long id, ChangeUserRoleRequest request, CancellationToken ct)
    {
        AuthService.Require(id > 0, "User id must be positive.");
        var role = NormalizeAssignableRole(request.Role);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var current = new NpgsqlCommand("""
            SELECT user_id,username,email,role,active,created_at,password_hash
            FROM users WHERE user_id=$1 AND password_hash <> '!LOGIN_DISABLED' FOR UPDATE
            """, connection, transaction);
        current.Parameters.Add(new NpgsqlParameter { Value = id });
        await using var reader = await current.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var oldRole = AppRoles.Normalize(reader.GetString(3));
        var active = reader.GetBoolean(4);
        var old = new UserResponse(reader.GetInt64(0), reader.GetString(1), reader.IsDBNull(2) ? null : reader.GetString(2), oldRole, active, reader.GetFieldValue<DateTimeOffset>(5));
        await reader.DisposeAsync();
        if (active && oldRole == AppRoles.Admin && role != AppRoles.Admin)
            await EnsureAnotherActiveAdmin(connection, transaction, id, ct);
        await using var command = new NpgsqlCommand("UPDATE users SET role=$2 WHERE user_id=$1 RETURNING user_id,username,email,role,active,created_at", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = role });
        await using var updatedReader = await command.ExecuteReaderAsync(ct);
        AuthService.Require(await updatedReader.ReadAsync(ct), "The user could not be updated.");
        var result = AuthService.ReadUser(updatedReader);
        await updatedReader.DisposeAsync();
        await transaction.CommitAsync(ct);
        var actor = RequestIdentity.Get(httpContext.HttpContext)?.Id;
        await audit.Write(actor, "ROLE_CHANGED", id, ct);
        return result;
    }

    public async Task<UserResponse?> ChangeStatus(long id, ChangeUserStatusRequest request, CancellationToken ct)
    {
        AuthService.Require(id > 0, "User id must be positive.");
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var current = new NpgsqlCommand("""
            SELECT user_id,username,email,role,active,created_at
            FROM users WHERE user_id=$1 AND password_hash <> '!LOGIN_DISABLED' FOR UPDATE
            """, connection, transaction);
        current.Parameters.Add(new NpgsqlParameter { Value = id });
        await using var reader = await current.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct)) return null;
        var currentUser = AuthService.ReadUser(reader);
        await reader.DisposeAsync();
        if (!request.Active && currentUser.Active && currentUser.Role == AppRoles.Admin)
            await EnsureAnotherActiveAdmin(connection, transaction, id, ct);
        await using var command = new NpgsqlCommand("UPDATE users SET active=$2 WHERE user_id=$1 RETURNING user_id,username,email,role,active,created_at", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = request.Active });
        await using var updatedReader = await command.ExecuteReaderAsync(ct);
        AuthService.Require(await updatedReader.ReadAsync(ct), "The user status could not be updated.");
        var result = AuthService.ReadUser(updatedReader);
        await updatedReader.DisposeAsync();
        if (!request.Active)
        {
            await using var revoke = new NpgsqlCommand("UPDATE user_sessions SET revoked_at=COALESCE(revoked_at,NOW()) WHERE user_id=$1 AND revoked_at IS NULL", connection, transaction);
            revoke.Parameters.Add(new NpgsqlParameter { Value = id });
            await revoke.ExecuteNonQueryAsync(ct);
        }
        await transaction.CommitAsync(ct);
        var actor = RequestIdentity.Get(httpContext.HttpContext)?.Id;
        await audit.Write(actor, request.Active ? "USER_ACTIVATED" : "USER_DEACTIVATED", id, ct);
        return result;
    }

    public async Task<bool> ResetPassword(long id, ResetUserPasswordRequest request, CancellationToken ct)
    {
        AuthService.Require(id > 0, "User id must be positive.");
        var password = AuthService.ValidatePassword(request.Password);
        await using var connection = await source.OpenConnectionAsync(ct);
        await using var transaction = await connection.BeginTransactionAsync(ct);
        await using var command = new NpgsqlCommand("UPDATE users SET password_hash=$2 WHERE user_id=$1 AND password_hash <> '!LOGIN_DISABLED' RETURNING user_id", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        command.Parameters.Add(new NpgsqlParameter { Value = PasswordSecurity.Hash(password) });
        var changed = await command.ExecuteScalarAsync(ct);
        if (changed is null)
        {
            await transaction.RollbackAsync(ct);
            return false;
        }
        await using var revoke = new NpgsqlCommand("UPDATE user_sessions SET revoked_at=COALESCE(revoked_at,NOW()) WHERE user_id=$1 AND revoked_at IS NULL", connection, transaction);
        revoke.Parameters.Add(new NpgsqlParameter { Value = id });
        await revoke.ExecuteNonQueryAsync(ct);
        await transaction.CommitAsync(ct);
        var actor = RequestIdentity.Get(httpContext.HttpContext)?.Id;
        await audit.Write(actor, "PASSWORD_RESET", id, ct);
        return true;
    }

    private static string NormalizeAssignableRole(string? role)
    {
        var normalized = AuthService.RequiredText(role, "Role", 30).ToUpperInvariant();
        AuthService.Require(AppRoles.Assignable.Contains(normalized), "Role must be ADMIN, MANAGER, RECORDER or VIEWER.");
        return normalized;
    }

    private static async Task EnsureAnotherActiveAdmin(NpgsqlConnection connection, NpgsqlTransaction transaction, long id, CancellationToken ct)
    {
        await using var command = new NpgsqlCommand("SELECT count(*) FROM users WHERE active AND role='ADMIN' AND user_id<>$1 AND password_hash <> '!LOGIN_DISABLED'", connection, transaction);
        command.Parameters.Add(new NpgsqlParameter { Value = id });
        AuthService.Require(Convert.ToInt64(await command.ExecuteScalarAsync(ct)) > 0, "The last active Admin cannot be deactivated or lose the Admin role.");
    }
}
