using SMS.Application.Abstractions;

namespace SMS.Infrastructure.Environment;

public sealed class SystemClock : IClock
{
    public DateTime UtcNow => DateTime.UtcNow;
}
