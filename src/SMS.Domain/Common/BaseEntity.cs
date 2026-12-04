namespace SMS.Domain.Common;

/// <summary>Common columns. Timestamps are always UTC. <see cref="Version"/> is an optimistic-concurrency token maintained by the DbContext.</summary>
public abstract class BaseEntity
{
    public long Id { get; set; }
    public DateTime CreatedAtUtc { get; set; }
    public long? CreatedBy { get; set; }
    public DateTime? UpdatedAtUtc { get; set; }
    public long? UpdatedBy { get; set; }
    public long Version { get; set; }
}

/// <summary>Entities that are archived instead of physically deleted. The DbContext converts Remove() into a soft delete.</summary>
public interface ISoftDeletable
{
    bool IsDeleted { get; set; }
    DateTime? DeletedAtUtc { get; set; }
}

/// <summary>Entities that may never be updated or deleted once saved (audit trail, posted financial records).</summary>
public interface IAppendOnly
{
}
