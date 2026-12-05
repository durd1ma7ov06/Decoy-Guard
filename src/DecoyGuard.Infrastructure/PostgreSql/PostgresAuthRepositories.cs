using DecoyGuard.Application.Authentication;
using DecoyGuard.Domain.Honeytokens;
using Npgsql;

namespace DecoyGuard.Infrastructure.PostgreSql;

public sealed class PostgresUserRepository : IUserRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresUserRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task<AppUser?> GetByUsernameAsync(string username, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, username, password_hash, role, is_active
            FROM app_users
            WHERE username = @username;
            """,
            conn);
        cmd.Parameters.AddWithValue("username", username);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new AppUser(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            Enum.Parse<UserRole>(reader.GetString(3), ignoreCase: true),
            reader.GetBoolean(4));
    }

    public async Task<AppUser?> GetByIdAsync(Guid userId, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT id, username, password_hash, role, is_active
            FROM app_users
            WHERE id = @id;
            """,
            conn);
        cmd.Parameters.AddWithValue("id", userId);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new AppUser(
            reader.GetGuid(0),
            reader.GetString(1),
            reader.GetString(2),
            Enum.Parse<UserRole>(reader.GetString(3), ignoreCase: true),
            reader.GetBoolean(4));
    }
}

public sealed class PostgresSessionRepository : ISessionRepository
{
    private readonly NpgsqlDataSource _dataSource;

    public PostgresSessionRepository(NpgsqlDataSource dataSource)
    {
        _dataSource = dataSource;
    }

    public async Task CreateSessionAsync(
        Guid sessionId,
        Guid userId,
        string tokenHash,
        DateTimeOffset expiresAt,
        CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            INSERT INTO user_sessions (id, user_id, token_hash, expires_at)
            VALUES (@id, @user_id, @token_hash, @expires_at);
            """,
            conn);

        cmd.Parameters.AddWithValue("id", sessionId);
        cmd.Parameters.AddWithValue("user_id", userId);
        cmd.Parameters.AddWithValue("token_hash", tokenHash);
        cmd.Parameters.AddWithValue("expires_at", expiresAt.UtcDateTime);

        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<UserSession?> GetActiveByTokenHashAsync(string tokenHash, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            SELECT s.id, s.user_id, u.username, u.role, s.expires_at, s.revoked_at
            FROM user_sessions s
            JOIN app_users u ON u.id = s.user_id
            WHERE s.token_hash = @token_hash
              AND s.revoked_at IS NULL
              AND s.expires_at > NOW()
              AND u.is_active = TRUE;
            """,
            conn);
        cmd.Parameters.AddWithValue("token_hash", tokenHash);

        await using var reader = await cmd.ExecuteReaderAsync(ct);
        if (!await reader.ReadAsync(ct))
        {
            return null;
        }

        return new UserSession(
            reader.GetGuid(0),
            reader.GetGuid(1),
            reader.GetString(2),
            Enum.Parse<UserRole>(reader.GetString(3), ignoreCase: true),
            reader.GetFieldValue<DateTimeOffset>(4),
            reader.IsDBNull(5) ? null : reader.GetFieldValue<DateTimeOffset>(5));
    }

    public async Task RevokeAsync(Guid sessionId, DateTimeOffset revokedAt, CancellationToken ct)
    {
        await using var conn = await _dataSource.OpenConnectionAsync(ct);
        await using var cmd = new NpgsqlCommand(
            """
            UPDATE user_sessions
            SET revoked_at = COALESCE(revoked_at, @revoked_at)
            WHERE id = @id;
            """,
            conn);

        cmd.Parameters.AddWithValue("id", sessionId);
        cmd.Parameters.AddWithValue("revoked_at", revokedAt.UtcDateTime);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}

