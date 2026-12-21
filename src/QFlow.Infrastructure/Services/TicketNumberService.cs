using Microsoft.EntityFrameworkCore;
using QFlow.Core.Entities;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

public class TicketNumberService : ITicketNumberService
{
    private readonly ApplicationDbContext _db;

    public TicketNumberService(ApplicationDbContext db) => _db = db;

    /// <summary>
    /// Issues the next number for (branch, date, prefix), for example A001.
    /// Runs inside the booking lock and transaction; the unique index on the ticket table is the final safety net.
    /// </summary>
    public async Task<string> NextTicketNumberAsync(int branchId, DateOnly date, string prefix)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                var sequence = await _db.TicketSequences
                    .FirstOrDefaultAsync(s => s.BranchId == branchId && s.QueueDate == date && s.Prefix == prefix);

                if (sequence == null)
                {
                    sequence = new TicketSequence { BranchId = branchId, QueueDate = date, Prefix = prefix, LastNumber = 0 };
                    _db.TicketSequences.Add(sequence);
                }

                sequence.LastNumber++;
                await _db.SaveChangesAsync();
                return $"{prefix}{sequence.LastNumber:D3}";
            }
            catch (DbUpdateException) when (attempt < 2)
            {
                foreach (var entry in _db.ChangeTracker.Entries<TicketSequence>().ToList())
                {
                    entry.State = EntityState.Detached;
                }
            }
        }
    }
}
