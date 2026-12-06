using System.Text.Json.Serialization;

namespace QueryDesk.Core.Models;

public enum AuthenticationKind
{
    /// <summary>Windows / integrated authentication.</summary>
    Integrated,

    /// <summary>User name + password (SQL authentication on SQL Server).</summary>
    Password,
}

/// <summary>
/// A saved connection, persisted to connections.json.
/// The password is only ever stored DPAPI-protected (<see cref="ProtectedPassword"/>);
/// plaintext exists in memory just long enough to build a connection.
/// </summary>
public sealed class ConnectionProfile
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public string Name { get; set; } = "";

    public string ProviderId { get; set; } = "sqlserver";

    public string Server { get; set; } = "";

    /// <summary>Default database; null = server default.</summary>
    public string? Database { get; set; }

    public AuthenticationKind Authentication { get; set; } = AuthenticationKind.Integrated;

    public string? UserName { get; set; }

    /// <summary>Base64 DPAPI (CurrentUser) ciphertext. Never plaintext.</summary>
    public string? ProtectedPassword { get; set; }

    public bool Encrypt { get; set; } = true;

    public bool TrustServerCertificate { get; set; }

    public int ConnectTimeoutSeconds { get; set; } = 15;

    [JsonIgnore]
    public string DisplayName => string.IsNullOrWhiteSpace(Name) ? Server : Name;

    public ConnectionProfile Clone() => (ConnectionProfile)MemberwiseClone();

    public override string ToString() => DisplayName;
}

/// <param name="EngineEdition">SERVERPROPERTY('EngineEdition'): 5 = Azure SQL Database, 8 = Azure SQL Managed Instance.</param>
public sealed record ServerInfo(string ProductVersion, string? Edition, string? ServerName, int? EngineEdition = null)
{
    public bool IsAzureSqlDatabase => EngineEdition == 5;

    public string DisplayText =>
        string.IsNullOrEmpty(Edition) ? ProductVersion : $"{ProductVersion} · {Edition}";
}

public sealed record ConnectionTestResult(bool Success, string Message, TimeSpan Elapsed, ServerInfo? Server = null);
