using Microsoft.EntityFrameworkCore;
using QFlow.Core.DTOs;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>Public read-only directory of active organisations, branches and offered services.</summary>
public class CatalogueService : ICatalogueService
{
    private readonly ApplicationDbContext _db;

    public CatalogueService(ApplicationDbContext db) => _db = db;

    public async Task<List<CatalogueBranchDto>> GetBranchesAsync()
    {
        var branches = await Query().OrderBy(b => b.Organisation.OrganisationName).ThenBy(b => b.BranchName).ToListAsync();
        return branches.Select(Map).ToList();
    }

    public async Task<CatalogueBranchDto?> GetBranchAsync(int branchId)
    {
        var branch = await Query().FirstOrDefaultAsync(b => b.BranchId == branchId);
        return branch == null ? null : Map(branch);
    }

    private IQueryable<QFlow.Core.Entities.Branch> Query() =>
        _db.Branches.AsNoTracking()
            .Include(b => b.Organisation)
            .Include(b => b.OperatingHours)
            .Include(b => b.BranchServices).ThenInclude(x => x.Service)
            .Where(b => b.IsActive && b.Organisation.IsActive);

    private static CatalogueBranchDto Map(QFlow.Core.Entities.Branch b)
    {
        var order = new[] { DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday };
        var hours = order
            .Select(d => b.OperatingHours.FirstOrDefault(h => h.DayOfWeek == d))
            .Where(h => h != null)
            .Select(h => $"{h!.DayOfWeek.ToString()[..3]}: " + (h.IsClosed ? "Closed" : $"{h.OpeningTime:HH:mm}-{h.ClosingTime:HH:mm}"))
            .ToList();

        return new CatalogueBranchDto
        {
            BranchId = b.BranchId,
            OrganisationId = b.OrganisationId,
            OrganisationName = b.Organisation.OrganisationName,
            BranchName = b.BranchName,
            Address = b.Address,
            City = b.City,
            Province = b.Province,
            Hours = hours,
            Services = b.BranchServices.Where(x => x.IsActive && x.Service.IsActive).OrderBy(x => x.Service.ServiceName).Select(x => new CatalogueServiceDto
            {
                ServiceId = x.ServiceId,
                ServiceName = x.Service.ServiceName,
                Description = x.Service.Description,
                DurationMinutes = x.DurationMinutes
            }).ToList()
        };
    }
}
