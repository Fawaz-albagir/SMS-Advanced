using SMS.Domain.Common;

namespace SMS.Domain.Auditing;

/// <summary>Append-only record of an important operation. Never contains passwords, hashes, or other secrets.</summary>
public class AuditLog : IAppendOnly
{
    public long Id { get; set; }
    public DateTime TimestampUtc { get; set; }
    public long? UserId { get; set; }
    public string Username { get; set; } = "";
    /// <summary>For example "Login", "LoginFailed", "Create", "Update", "Reverse".</summary>
    public string Operation { get; set; } = "";
    public string EntityName { get; set; } = "";
    public string RecordId { get; set; } = "";
    public string? OldValues { get; set; }
    public string? NewValues { get; set; }
    public string? Details { get; set; }
}
