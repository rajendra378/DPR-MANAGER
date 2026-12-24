namespace RoadWorks.Api.Contracts;

/// <summary>Application roles that can be assigned to authenticated users.</summary>
public static class AppRoles
{
    public const string Admin = "ADMIN";
    public const string Manager = "MANAGER";
    public const string Recorder = "RECORDER";
    public const string Viewer = "VIEWER";

    public static readonly IReadOnlySet<string> Assignable =
        new HashSet<string>(StringComparer.Ordinal) { Admin, Manager, Recorder, Viewer };

    public static string Normalize(string role) => role.ToUpperInvariant() switch
    {
        Admin => Admin,
        Manager or "ENGINEER" or "SUPERVISOR" => Manager,
        Recorder or "OPERATOR" => Recorder,
        Viewer => Viewer,
        _ => Viewer
    };
}

/// <summary>Safe identity details returned to the authenticated frontend.</summary>
public sealed record AuthUser(long Id, string Username, string? Email, string Role);

/// <summary>Current authentication/bootstrap status. It never contains a secret or password.</summary>
public sealed record AuthStatusResponse(bool SetupRequired, bool BootstrapConfigured, bool Authenticated, AuthUser? User, DateTimeOffset? ExpiresAt);

/// <summary>Login credentials. The password is consumed server-side and is never returned.</summary>
public sealed record LoginRequest(string? Identifier, string? Password);

/// <summary>One-time first-admin bootstrap request.</summary>
public sealed record BootstrapAdminRequest(string? BootstrapSecret, string? Username, string? Email, string? Password);

/// <summary>Authenticated session information returned after a successful login.</summary>
public sealed record AuthSessionResponse(AuthUser User, DateTimeOffset ExpiresAt);

/// <summary>Admin-created user request.</summary>
public sealed record CreateUserRequest(string? Username, string? Email, string? Password, string? Role);

/// <summary>Changes an existing user's application role.</summary>
public sealed record ChangeUserRoleRequest(string? Role);

/// <summary>Activates or deactivates a user without deleting their history.</summary>
public sealed record ChangeUserStatusRequest(bool Active);

/// <summary>Securely replaces a user's password.</summary>
public sealed record ResetUserPasswordRequest(string? Password);

/// <summary>User-management list item. Passwords and password hashes are deliberately absent.</summary>
public sealed record UserResponse(long Id, string Username, string? Email, string Role, bool Active, DateTimeOffset CreatedAt);
