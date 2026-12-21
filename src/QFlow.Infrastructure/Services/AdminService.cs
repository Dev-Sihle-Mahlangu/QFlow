using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using QFlow.Core.Constants;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.Services;

/// <summary>System-wide administration. Every method is only reachable from SystemAdministrator-protected controllers.</summary>
public class AdminService : IAdminService
{
    private readonly ApplicationDbContext _db;
    private readonly UserManager<ApplicationUser> _users;
    private readonly IActivityLogService _log;
    private readonly IClock _clock;

    public AdminService(ApplicationDbContext db, UserManager<ApplicationUser> users, IActivityLogService log, IClock clock)
    {
        _db = db;
        _users = users;
        _log = log;
        _clock = clock;
    }

    // ---------- Organisations ----------

    public Task<List<Organisation>> GetOrganisationsAsync() =>
        _db.Organisations.AsNoTracking().OrderBy(o => o.OrganisationName).ToListAsync();

    public Task<Organisation?> GetOrganisationAsync(int id) =>
        _db.Organisations.AsNoTracking().FirstOrDefaultAsync(o => o.OrganisationId == id);

    public async Task<ServiceResult> SaveOrganisationAsync(string actorId, Organisation org)
    {
        var name = org.OrganisationName?.Trim() ?? string.Empty;
        if (name.Length == 0) return ServiceResult.Fail("Organisation name is required.");
        if (await _db.Organisations.AnyAsync(o => o.OrganisationName == name && o.OrganisationId != org.OrganisationId))
        {
            return ServiceResult.Fail("An organisation with that name already exists.");
        }

        Organisation entity;
        if (org.OrganisationId == 0)
        {
            entity = new Organisation { CreatedAt = _clock.UtcNow };
            _db.Organisations.Add(entity);
        }
        else
        {
            entity = await _db.Organisations.FirstOrDefaultAsync(o => o.OrganisationId == org.OrganisationId)
                     ?? throw new InvalidOperationException("Organisation not found.");
        }

        entity.OrganisationName = name;
        entity.Description = string.IsNullOrWhiteSpace(org.Description) ? null : org.Description.Trim();
        entity.IsActive = org.OrganisationId == 0 || org.IsActive;
        await _db.SaveChangesAsync();
        await _log.LogAsync(actorId, org.OrganisationId == 0 ? "Created organisation" : "Updated organisation", nameof(Organisation), entity.OrganisationId.ToString(), name);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ToggleOrganisationAsync(string actorId, int id)
    {
        var org = await _db.Organisations.FirstOrDefaultAsync(o => o.OrganisationId == id);
        if (org == null) return ServiceResult.Fail("Organisation not found.");
        org.IsActive = !org.IsActive;
        await _db.SaveChangesAsync();
        await _log.LogAsync(actorId, org.IsActive ? "Activated organisation" : "Deactivated organisation", nameof(Organisation), id.ToString());
        return ServiceResult.Ok();
    }

    // ---------- Branches ----------

    public Task<List<Branch>> GetAllBranchesAsync() =>
        _db.Branches.AsNoTracking().Include(b => b.Organisation)
            .OrderBy(b => b.Organisation.OrganisationName).ThenBy(b => b.BranchName).ToListAsync();

    public async Task<ServiceResult> SaveBranchAsync(string actorId, Branch branch)
    {
        if (string.IsNullOrWhiteSpace(branch.BranchName) || string.IsNullOrWhiteSpace(branch.Address) ||
            string.IsNullOrWhiteSpace(branch.City) || string.IsNullOrWhiteSpace(branch.Province))
        {
            return ServiceResult.Fail("Branch name, address, city and province are required.");
        }

        if (!await _db.Organisations.AnyAsync(o => o.OrganisationId == branch.OrganisationId))
        {
            return ServiceResult.Fail("Please select an organisation.");
        }

        var name = branch.BranchName.Trim();
        if (await _db.Branches.AnyAsync(b => b.OrganisationId == branch.OrganisationId && b.BranchName == name && b.BranchId != branch.BranchId))
        {
            return ServiceResult.Fail("That organisation already has a branch with this name.");
        }

        Branch entity;
        if (branch.BranchId == 0)
        {
            entity = new Branch { Settings = new BranchSettings() };
            foreach (var day in Enum.GetValues<DayOfWeek>())
            {
                entity.OperatingHours.Add(new BranchOperatingHours
                {
                    DayOfWeek = day,
                    OpeningTime = new TimeOnly(day == DayOfWeek.Saturday ? 8 : 7, day == DayOfWeek.Saturday ? 0 : 30),
                    ClosingTime = day == DayOfWeek.Saturday ? new TimeOnly(13, 0) : new TimeOnly(17, 0),
                    IsClosed = day == DayOfWeek.Sunday
                });
            }

            _db.Branches.Add(entity);
        }
        else
        {
            entity = await _db.Branches.FirstOrDefaultAsync(b => b.BranchId == branch.BranchId)
                     ?? throw new InvalidOperationException("Branch not found.");
        }

        entity.OrganisationId = branch.OrganisationId;
        entity.BranchName = name;
        entity.Address = branch.Address.Trim();
        entity.City = branch.City.Trim();
        entity.Province = branch.Province.Trim();
        entity.IsActive = branch.BranchId == 0 || branch.IsActive;

        await _db.SaveChangesAsync();
        await _log.LogAsync(actorId, branch.BranchId == 0 ? "Created branch" : "Updated branch", nameof(Branch), entity.BranchId.ToString(), name);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ToggleBranchAsync(string actorId, int id)
    {
        var branch = await _db.Branches.FirstOrDefaultAsync(b => b.BranchId == id);
        if (branch == null) return ServiceResult.Fail("Branch not found.");
        branch.IsActive = !branch.IsActive;
        await _db.SaveChangesAsync();
        await _log.LogAsync(actorId, branch.IsActive ? "Activated branch" : "Deactivated branch", nameof(Branch), id.ToString());
        return ServiceResult.Ok();
    }

    // ---------- Services ----------

    public Task<List<Service>> GetServicesAsync() =>
        _db.Services.AsNoTracking().OrderBy(s => s.ServiceName).ToListAsync();

    public Task<Service?> GetServiceAsync(int id) =>
        _db.Services.AsNoTracking().FirstOrDefaultAsync(s => s.ServiceId == id);

    public async Task<ServiceResult> SaveServiceAsync(string actorId, Service service)
    {
        var name = service.ServiceName?.Trim() ?? string.Empty;
        var prefix = (service.TicketPrefix ?? string.Empty).Trim().ToUpperInvariant();
        if (name.Length == 0) return ServiceResult.Fail("Service name is required.");
        if (prefix.Length != 1 || !char.IsLetter(prefix[0])) return ServiceResult.Fail("Ticket prefix must be a single letter.");
        if (service.DefaultDurationMinutes is < 1 or > 480) return ServiceResult.Fail("Default duration must be between 1 and 480 minutes.");
        if (await _db.Services.AnyAsync(s => s.ServiceName == name && s.ServiceId != service.ServiceId))
        {
            return ServiceResult.Fail("A service with that name already exists.");
        }

        Service entity;
        if (service.ServiceId == 0)
        {
            entity = new Service();
            _db.Services.Add(entity);
        }
        else
        {
            entity = await _db.Services.FirstOrDefaultAsync(s => s.ServiceId == service.ServiceId)
                     ?? throw new InvalidOperationException("Service not found.");
        }

        entity.ServiceName = name;
        entity.Description = string.IsNullOrWhiteSpace(service.Description) ? null : service.Description.Trim();
        entity.TicketPrefix = prefix;
        entity.DefaultDurationMinutes = service.DefaultDurationMinutes;
        entity.IsActive = service.ServiceId == 0 || service.IsActive;

        await _db.SaveChangesAsync();
        await _log.LogAsync(actorId, service.ServiceId == 0 ? "Created service" : "Updated service", nameof(Service), entity.ServiceId.ToString(), name);
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ToggleServiceAsync(string actorId, int id)
    {
        var service = await _db.Services.FirstOrDefaultAsync(s => s.ServiceId == id);
        if (service == null) return ServiceResult.Fail("Service not found.");
        service.IsActive = !service.IsActive;
        await _db.SaveChangesAsync();
        await _log.LogAsync(actorId, service.IsActive ? "Activated service" : "Deactivated service", nameof(Service), id.ToString());
        return ServiceResult.Ok();
    }

    // ---------- Users ----------

    public async Task<List<(ApplicationUser User, string Role)>> GetUsersAsync(string? roleFilter, string? search)
    {
        var query = from u in _db.Users.AsNoTracking()
                    join ur in _db.UserRoles on u.Id equals ur.UserId
                    join r in _db.Roles on ur.RoleId equals r.Id
                    select new { User = u, Role = r.Name! };

        if (!string.IsNullOrWhiteSpace(roleFilter)) query = query.Where(x => x.Role == roleFilter);

        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(x => x.User.Email!.Contains(term) || x.User.FirstName.Contains(term) || x.User.LastName.Contains(term));
        }

        var rows = await query.OrderBy(x => x.User.LastName).ThenBy(x => x.User.FirstName).Take(500).ToListAsync();
        var branches = await _db.Branches.AsNoTracking().ToDictionaryAsync(b => b.BranchId);

        return rows.Select(x =>
        {
            if (x.User.BranchId.HasValue && branches.TryGetValue(x.User.BranchId.Value, out var branch))
            {
                x.User.Branch = branch;
            }

            return (x.User, x.Role);
        }).ToList();
    }

    public async Task<ServiceResult> CreateStaffAsync(string actorId, string email, string firstName, string lastName, string password, string role, int? branchId)
    {
        if (role is not (Roles.Agent or Roles.Manager or Roles.Admin)) return ServiceResult.Fail("Please choose a valid staff role.");
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(firstName) || string.IsNullOrWhiteSpace(lastName))
        {
            return ServiceResult.Fail("First name, last name and email are required.");
        }

        if (role != Roles.Admin)
        {
            if (branchId == null || !await _db.Branches.AnyAsync(b => b.BranchId == branchId)) return ServiceResult.Fail("Please select a branch for this employee.");
        }
        else
        {
            branchId = null;
        }

        var user = new ApplicationUser
        {
            UserName = email.Trim(),
            Email = email.Trim(),
            EmailConfirmed = true,
            FirstName = firstName.Trim(),
            LastName = lastName.Trim(),
            BranchId = branchId,
            IsActive = true,
            CreatedAt = _clock.UtcNow
        };

        var create = await _users.CreateAsync(user, password);
        if (!create.Succeeded) return ServiceResult.Fail(string.Join(" ", create.Errors.Select(e => e.Description)));

        await _users.AddToRoleAsync(user, role);
        await _log.LogAsync(actorId, "Created staff account", nameof(ApplicationUser), user.Id, $"{user.Email} ({role})");
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> UpdateUserAsync(string actorId, string userId, string role, int? branchId)
    {
        if (!Roles.All.Contains(role)) return ServiceResult.Fail("Please choose a valid role.");
        if (actorId == userId) return ServiceResult.Fail("You cannot change your own role.");

        var user = await _users.FindByIdAsync(userId);
        if (user == null) return ServiceResult.Fail("User not found.");

        var staffRole = role is Roles.Agent or Roles.Manager;
        if (staffRole && (branchId == null || !await _db.Branches.AnyAsync(b => b.BranchId == branchId)))
        {
            return ServiceResult.Fail("Please select a branch for this employee.");
        }

        var current = await _users.GetRolesAsync(user);
        await _users.RemoveFromRolesAsync(user, current);
        await _users.AddToRoleAsync(user, role);

        user.BranchId = staffRole ? branchId : null;
        await _users.UpdateAsync(user);
        await _users.UpdateSecurityStampAsync(user);

        await _log.LogAsync(actorId, "Changed user role", nameof(ApplicationUser), userId, $"{role}, branch {branchId}");
        return ServiceResult.Ok();
    }

    public async Task<ServiceResult> ToggleUserAsync(string actorId, string userId)
    {
        if (actorId == userId) return ServiceResult.Fail("You cannot deactivate your own account.");
        var user = await _users.FindByIdAsync(userId);
        if (user == null) return ServiceResult.Fail("User not found.");

        user.IsActive = !user.IsActive;
        await _users.UpdateAsync(user);
        await _users.UpdateSecurityStampAsync(user); // signs the user out of existing sessions soon after
        await _log.LogAsync(actorId, user.IsActive ? "Activated user" : "Deactivated user", nameof(ApplicationUser), userId);
        return ServiceResult.Ok();
    }

    // ---------- Settings and logs ----------

    public Task<List<SystemSetting>> GetSettingsAsync() =>
        _db.SystemSettings.AsNoTracking().OrderBy(s => s.Key).ToListAsync();

    public async Task<ServiceResult> SaveSettingAsync(string actorId, string key, string value)
    {
        key = key?.Trim() ?? string.Empty;
        value = value?.Trim() ?? string.Empty;
        if (key.Length == 0 || key.Length > 100) return ServiceResult.Fail("A setting key (up to 100 characters) is required.");
        if (value.Length == 0 || value.Length > 500) return ServiceResult.Fail("A setting value (up to 500 characters) is required.");

        var row = await _db.SystemSettings.FirstOrDefaultAsync(s => s.Key == key);
        if (row == null)
        {
            row = new SystemSetting { Key = key };
            _db.SystemSettings.Add(row);
        }

        row.Value = value;
        await _db.SaveChangesAsync();
        await _log.LogAsync(actorId, "Updated system setting", nameof(SystemSetting), key, value);
        return ServiceResult.Ok();
    }

    public async Task<List<ActivityLog>> GetLogsAsync(int take, string? search)
    {
        var query = _db.ActivityLogs.AsNoTracking().AsQueryable();
        if (!string.IsNullOrWhiteSpace(search))
        {
            var term = search.Trim();
            query = query.Where(l => l.Action.Contains(term) || l.EntityType.Contains(term) || (l.Details != null && l.Details.Contains(term)));
        }

        return await query.OrderByDescending(l => l.CreatedAt).ThenByDescending(l => l.ActivityLogId).Take(take).ToListAsync();
    }
}
