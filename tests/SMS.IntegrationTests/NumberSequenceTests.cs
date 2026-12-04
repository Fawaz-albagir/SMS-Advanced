using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SMS.Application.Abstractions;
using SMS.Domain.Settings;
using SMS.Persistence;

namespace SMS.IntegrationTests;

public class NumberSequenceTests
{
    [Fact]
    public async Task Numbers_AreSequential_AndPersistAcrossScopes()
    {
        await using var t = await TestDb.CreateAsync();

        await using (var scope = t.Scope())
        {
            var seq = scope.ServiceProvider.GetRequiredService<INumberSequenceService>();
            Assert.Equal("R-000001", await seq.NextAsync(SequenceNames.ReceiptNumber));
            Assert.Equal("R-000002", await seq.NextAsync(SequenceNames.ReceiptNumber));
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        }

        await using (var scope = t.Scope())
        {
            var seq = scope.ServiceProvider.GetRequiredService<INumberSequenceService>();
            Assert.Equal("R-000003", await seq.NextAsync(SequenceNames.ReceiptNumber));
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        }
    }

    [Fact]
    public async Task Sequences_AreIndependent()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        var seq = scope.ServiceProvider.GetRequiredService<INumberSequenceService>();
        Assert.Equal("R-000001", await seq.NextAsync(SequenceNames.ReceiptNumber));
        Assert.Equal("S-000001", await seq.NextAsync(SequenceNames.StudentNumber));
    }

    [Fact]
    public async Task RolledBackTransaction_DoesNotBurnANumber()
    {
        await using var t = await TestDb.CreateAsync();

        await using (var scope = t.Scope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await using var tx = await db.Database.BeginTransactionAsync();
            Assert.Equal("R-000001", await scope.ServiceProvider.GetRequiredService<INumberSequenceService>().NextAsync(SequenceNames.ReceiptNumber));
            await db.SaveChangesAsync();
            await tx.RollbackAsync();
        }

        await using (var scope = t.Scope())
        {
            // The failed operation left no gap: the next receipt is still number 1.
            Assert.Equal("R-000001", await scope.ServiceProvider.GetRequiredService<INumberSequenceService>().NextAsync(SequenceNames.ReceiptNumber));
        }
    }

    [Fact]
    public async Task UnknownSequence_Throws()
    {
        await using var t = await TestDb.CreateAsync();
        await using var scope = t.Scope();
        await Assert.ThrowsAsync<InvalidOperationException>(
            () => scope.ServiceProvider.GetRequiredService<INumberSequenceService>().NextAsync("Nope"));
    }

    [Fact]
    public async Task ConcurrentWriters_CannotBothTakeTheSameNumber()
    {
        await using var t = await TestDb.CreateAsync();
        await using var a = t.Scope();
        await using var b = t.Scope();
        await a.ServiceProvider.GetRequiredService<INumberSequenceService>().NextAsync(SequenceNames.ReceiptNumber);
        await b.ServiceProvider.GetRequiredService<INumberSequenceService>().NextAsync(SequenceNames.ReceiptNumber);

        await a.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync();
        // The second writer read the same counter value; the concurrency token rejects its stale update.
        await Assert.ThrowsAsync<DbUpdateConcurrencyException>(
            () => b.ServiceProvider.GetRequiredService<AppDbContext>().SaveChangesAsync());
    }
}
