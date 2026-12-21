using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QFlow.Core.Constants;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Core.Rules;
using QFlow.Infrastructure.Data;

namespace QFlow.Infrastructure.SeedData;

/// <summary>
/// Creates roles (always) and fictional demonstration data (Development only).
/// All people, organisations and branches are fictional. Dates are relative to "now" so the demo stays useful.
/// </summary>
public static class DbSeeder
{
    public const string DemoPassword = "Demo@12345";
    public const string AdminEmail = "admin@qflow.example";

    public static async Task SeedAsync(IServiceProvider services, bool includeDemoData)
    {
        using var scope = services.CreateScope();
        var sp = scope.ServiceProvider;
        var db = sp.GetRequiredService<ApplicationDbContext>();
        var logger = sp.GetRequiredService<ILogger<ApplicationDbContext>>();

        if (db.Database.GetMigrations().Any())
        {
            await db.Database.MigrateAsync();
        }
        else
        {
            // Fallback so the app still runs before the first migration has been generated.
            await db.Database.EnsureCreatedAsync();
        }

        var roleManager = sp.GetRequiredService<RoleManager<IdentityRole>>();
        foreach (var role in Roles.All)
        {
            if (!await roleManager.RoleExistsAsync(role)) await roleManager.CreateAsync(new IdentityRole(role));
        }

        if (!includeDemoData || await db.Organisations.AnyAsync()) return;

        logger.LogInformation("Seeding demonstration data...");
        var clock = sp.GetRequiredService<IClock>();
        var userManager = sp.GetRequiredService<UserManager<ApplicationUser>>();
        await new DemoData(db, userManager, clock).CreateAsync();

        // The demo password is public, so the live admin account gets its own.
        var adminPassword = sp.GetRequiredService<IConfiguration>()["Seed:AdminPassword"];
        if (!string.IsNullOrEmpty(adminPassword))
        {
            var admin = await userManager.FindByEmailAsync("admin@qflow.example");
            var changed = await userManager.ChangePasswordAsync(admin!, DemoPassword, adminPassword);
            if (!changed.Succeeded) throw new InvalidOperationException("Seed:AdminPassword does not meet the password rules.");
        }
        logger.LogInformation("Demonstration data created.");
    }

    private class DemoData
    {
        private readonly ApplicationDbContext _db;
        private readonly UserManager<ApplicationUser> _users;
        private readonly IClock _clock;
        private readonly Random _rng = new(42);
        private readonly HashSet<string> _references = new();
        private readonly Dictionary<(int Branch, DateOnly Date, string Prefix), int> _sequences = new();
        private readonly List<ApplicationUser> _customers = new();
        private int _customerCursor;

        public DemoData(ApplicationDbContext db, UserManager<ApplicationUser> users, IClock clock)
        {
            _db = db;
            _users = users;
            _clock = clock;
        }

        private record BranchPlan(Branch Branch, List<Service> Services, List<ServiceCounter> Counters);

        public async Task CreateAsync()
        {
            // ---- Services ----
            var smartId = new Service { ServiceName = "Smart ID Application", TicketPrefix = "A", DefaultDurationMinutes = 15, Description = "Apply for a new or replacement smart ID card." };
            var passport = new Service { ServiceName = "Passport Application", TicketPrefix = "B", DefaultDurationMinutes = 20, Description = "Apply for a new passport." };
            var collection = new Service { ServiceName = "Document Collection", TicketPrefix = "C", DefaultDurationMinutes = 5, Description = "Collect a completed document." };
            var account = new Service { ServiceName = "Account Opening", TicketPrefix = "D", DefaultDurationMinutes = 25, Description = "Open a new personal account." };
            var support = new Service { ServiceName = "Customer Support", TicketPrefix = "E", DefaultDurationMinutes = 10, Description = "General queries and assistance." };
            var licence = new Service { ServiceName = "Licence Renewal", TicketPrefix = "F", DefaultDurationMinutes = 15, Description = "Renew a licence disc or card." };
            _db.Services.AddRange(smartId, passport, collection, account, support, licence);

            // ---- Organisations and branches ----
            var civic = new Organisation { OrganisationName = "Metro Civic Services", Description = "Fictional municipal and civic services provider." };
            var bank = new Organisation { OrganisationName = "Harbour Bank", Description = "Fictional retail bank." };
            _db.Organisations.AddRange(civic, bank);

            Branch NewBranch(Organisation org, string name, string address, string city, string province) => new()
            {
                Organisation = org,
                BranchName = name,
                Address = address,
                City = city,
                Province = province,
                Settings = new BranchSettings(),
                OperatingHours = Enum.GetValues<DayOfWeek>().Select(day => new BranchOperatingHours
                {
                    DayOfWeek = day,
                    IsClosed = day == DayOfWeek.Sunday,
                    OpeningTime = day == DayOfWeek.Saturday ? new TimeOnly(8, 0) : new TimeOnly(7, 30),
                    ClosingTime = day == DayOfWeek.Saturday ? new TimeOnly(13, 0) : new TimeOnly(17, 0)
                }).ToList()
            };

            var jhb = NewBranch(civic, "Johannesburg CBD Service Centre", "12 Demo Street, Marshalltown", "Johannesburg", "Gauteng");
            var pta = NewBranch(civic, "Pretoria Central Service Centre", "45 Sample Avenue, Pretoria Central", "Pretoria", "Gauteng");
            var dbn = NewBranch(bank, "Durban Point Branch", "8 Example Road, Point", "Durban", "KwaZulu-Natal");
            var sdt = NewBranch(bank, "Sandton City Branch", "3 Fictional Drive, Sandton", "Johannesburg", "Gauteng");
            _db.Branches.AddRange(jhb, pta, dbn, sdt);
            await _db.SaveChangesAsync();

            // ---- Branch services ----
            var plans = new List<BranchPlan>();
            BranchPlan Plan(Branch b, params Service[] offered)
            {
                foreach (var s in offered)
                {
                    _db.BranchServices.Add(new BranchService
                    {
                        Branch = b,
                        Service = s,
                        DurationMinutes = s.DefaultDurationMinutes,
                        DailyCapacity = s == passport ? 40 : 80
                    });
                }

                var plan = new BranchPlan(b, offered.ToList(), new List<ServiceCounter>());
                plans.Add(plan);
                return plan;
            }

            var jhbPlan = Plan(jhb, smartId, passport, collection, licence, support);
            var ptaPlan = Plan(pta, smartId, passport, collection, licence, support);
            var dbnPlan = Plan(dbn, account, support);
            var sdtPlan = Plan(sdt, account, support);

            // ---- Staff ----
            var admin = await CreateUserAsync(AdminEmail, "Thandi", "Mokoena", Roles.Admin, null);

            var managers = new Dictionary<int, ApplicationUser>
            {
                [jhb.BranchId] = await CreateUserAsync("manager.jhb@qflow.example", "Sipho", "Dlamini", Roles.Manager, jhb.BranchId),
                [pta.BranchId] = await CreateUserAsync("manager.pta@qflow.example", "Annelie", "Botha", Roles.Manager, pta.BranchId),
                [dbn.BranchId] = await CreateUserAsync("manager.dbn@qflow.example", "Priya", "Naidoo", Roles.Manager, dbn.BranchId),
                [sdt.BranchId] = await CreateUserAsync("manager.sdt@qflow.example", "Kabelo", "Sithole", Roles.Manager, sdt.BranchId)
            };

            var agentNames = new[]
            {
                ("Lerato", "Khumalo"), ("Pieter", "van Wyk"), ("Zanele", "Ndlovu"),
                ("Johan", "Pretorius"), ("Nomsa", "Zulu"),
                ("Ashwin", "Pillay"), ("Megan", "Govender"),
                ("Tebogo", "Maseko"), ("Ruan", "Joubert")
            };
            var nameIndex = 0;
            async Task AddAgentsAsync(BranchPlan plan, string code, int count, int[][] counterServices)
            {
                for (var i = 0; i < count; i++)
                {
                    var (first, last) = agentNames[nameIndex++ % agentNames.Length];
                    var agent = await CreateUserAsync($"agent.{code}{i + 1}@qflow.example", first, last, Roles.Agent, plan.Branch.BranchId);
                    var counter = new ServiceCounter
                    {
                        Branch = plan.Branch,
                        CounterNumber = i + 1,
                        AssignedAgentId = agent.Id,
                        Status = CounterStatus.Available
                    };
                    foreach (var serviceIndex in counterServices[i])
                    {
                        counter.Services.Add(new CounterService { Service = plan.Services[serviceIndex] });
                    }

                    plan.Counters.Add(counter);
                    _db.ServiceCounters.Add(counter);
                }
            }

            // service indexes refer to the order each branch offers its services
            await AddAgentsAsync(jhbPlan, "jhb", 3, new[] { new[] { 0, 1, 4 }, new[] { 0, 2, 3 }, new[] { 0, 1, 2, 3, 4 } });
            await AddAgentsAsync(ptaPlan, "pta", 2, new[] { new[] { 0, 1, 2, 4 }, new[] { 0, 1, 2, 3, 4 } });
            await AddAgentsAsync(dbnPlan, "dbn", 3, new[] { new[] { 0, 1 }, new[] { 0 }, new[] { 0, 1 } });
            await AddAgentsAsync(sdtPlan, "sdt", 2, new[] { new[] { 0, 1 }, new[] { 0 } });
            await _db.SaveChangesAsync();

            // ---- Customers ----
            var firstNames = new[] { "Naledi", "Thabo", "Ayanda", "Liam", "Fatima", "Sizwe", "Chloe", "Mandla", "Karabo", "Ethan", "Palesa", "Yusuf", "Lindiwe", "Dewald", "Ntombi", "Caleb", "Refilwe", "Imran", "Busisiwe", "Jaco", "Thandeka", "Aaliyah" };
            var lastNames = new[] { "Mahlangu", "Nkosi", "Jacobs", "Smith", "Patel", "Radebe", "Williams", "Mthembu", "Molefe", "Naicker", "Dube", "Cassim", "Mabaso", "du Plessis", "Cele", "Adams", "Modise", "Khan", "Ngcobo", "Venter", "Zondi", "Moosa" };
            for (var i = 0; i < firstNames.Length; i++)
            {
                _customers.Add(await CreateUserAsync($"customer{i + 1:00}@qflow.example", firstNames[i], lastNames[i], Roles.Customer, null));
            }

            // ---- Appointments ----
            var today = _clock.Today;
            foreach (var plan in plans)
            {
                SeedHistory(plan, today);
                SeedToday(plan, today);
                SeedFuture(plan, today);
            }

            foreach (var kv in _sequences)
            {
                _db.TicketSequences.Add(new TicketSequence
                {
                    BranchId = kv.Key.Branch,
                    QueueDate = kv.Key.Date,
                    Prefix = kv.Key.Prefix,
                    LastNumber = kv.Value
                });
            }

            await _db.SaveChangesAsync();

            // Welcome notifications for today's customers
            var todaysAppointments = await _db.Appointments.Include(a => a.Ticket).Include(a => a.Branch)
                .Where(a => a.AppointmentDate == today && a.Status != AppointmentStatus.Cancelled).ToListAsync();
            foreach (var a in todaysAppointments.Take(40))
            {
                _db.Notifications.Add(new Notification
                {
                    UserId = a.CustomerId,
                    NotificationType = NotificationType.Booked,
                    Message = $"Your appointment at {a.Branch.BranchName} is booked for {a.AppointmentTime:HH:mm}. Ticket {a.Ticket!.TicketNumber}.",
                    CreatedAt = _clock.UtcNow.AddHours(-3),
                    DedupKey = $"booked:{a.AppointmentId}",
                    RelatedAppointmentId = a.AppointmentId
                });
            }

            _db.ActivityLogs.Add(new ActivityLog { UserId = admin.Id, Action = "Seeded demonstration data", EntityType = "System", CreatedAt = _clock.UtcNow });
            await _db.SaveChangesAsync();
        }

        private async Task<ApplicationUser> CreateUserAsync(string email, string firstName, string lastName, string role, int? branchId)
        {
            var user = new ApplicationUser
            {
                UserName = email,
                Email = email,
                EmailConfirmed = true,
                FirstName = firstName,
                LastName = lastName,
                BranchId = branchId,
                IsActive = true,
                CreatedAt = _clock.UtcNow.AddDays(-45)
            };
            var result = await _users.CreateAsync(user, DemoPassword);
            if (!result.Succeeded) throw new InvalidOperationException($"Could not seed {email}: {string.Join("; ", result.Errors.Select(e => e.Description))}");
            await _users.AddToRoleAsync(user, role);
            return user;
        }

        // ----- appointment builders -----

        private ApplicationUser NextCustomer() => _customers[_customerCursor++ % _customers.Count];

        private string NewReference()
        {
            const string alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
            string reference;
            do
            {
                reference = "QF-" + new string(Enumerable.Range(0, 8).Select(_ => alphabet[_rng.Next(alphabet.Length)]).ToArray());
            } while (!_references.Add(reference));

            return reference;
        }

        private string NextTicket(int branchId, DateOnly date, string prefix)
        {
            var key = (branchId, date, prefix);
            _sequences[key] = _sequences.GetValueOrDefault(key) + 1;
            return $"{prefix}{_sequences[key]:D3}";
        }

        private DateTime Utc(DateTime local) => _clock.ToUtc(local);

        private QueueTicket AddAppointment(BranchPlan plan, Service service, DateTime scheduledLocal, QueueStatus status,
            ServiceCounter? counter = null, double? waitMinutes = null, double? serviceMinutes = null)
        {
            var branch = plan.Branch;
            var date = DateOnly.FromDateTime(scheduledLocal);
            var time = TimeOnly.FromDateTime(scheduledLocal);
            var customer = NextCustomer();
            var duration = service.DefaultDurationMinutes;

            var appointment = new Appointment
            {
                CustomerId = customer.Id,
                Branch = branch,
                Service = service,
                BookingReference = NewReference(),
                AppointmentDate = date,
                AppointmentTime = time,
                DurationMinutes = duration,
                Status = AppointmentStatusRules.FromQueue(status),
                CreatedAt = Utc(scheduledLocal).AddDays(-2),
                UpdatedAt = Utc(scheduledLocal)
            };

            var ticket = new QueueTicket
            {
                Appointment = appointment,
                Branch = branch,
                Service = service,
                TicketNumber = NextTicket(branch.BranchId, date, service.TicketPrefix),
                QueueDate = date,
                QueueStatus = status
            };

            var scheduledUtc = Utc(scheduledLocal);
            var wait = waitMinutes ?? 8;
            var svc = serviceMinutes ?? duration;

            if (status is QueueStatus.Waiting or QueueStatus.Called or QueueStatus.InService or QueueStatus.Completed)
            {
                ticket.CheckInTime = scheduledUtc.AddMinutes(-_rng.Next(2, 12));
            }

            if (status is QueueStatus.Called or QueueStatus.InService or QueueStatus.Completed)
            {
                var checkIn = ticket.CheckInTime!.Value;
                var effective = checkIn > scheduledUtc ? checkIn : scheduledUtc;
                ticket.CalledTime = effective.AddMinutes(wait);
                ticket.CounterId = counter?.CounterId;
                ticket.Counter = counter;
            }

            if (status is QueueStatus.InService or QueueStatus.Completed)
            {
                ticket.ServiceStartTime = ticket.CalledTime!.Value.AddMinutes(1);
            }

            if (status == QueueStatus.Completed)
            {
                ticket.ServiceEndTime = ticket.ServiceStartTime!.Value.AddMinutes(svc);
            }

            if (status == QueueStatus.NoShow)
            {
                ticket.NoShowTime = scheduledUtc.AddMinutes(20);
            }

            _db.Appointments.Add(appointment);
            _db.QueueTickets.Add(ticket);
            return ticket;
        }

        private static DateTime Quarter(DateTime t) =>
            new(t.Year, t.Month, t.Day, t.Hour, t.Minute / 15 * 15, 0);

        private ServiceCounter? CounterFor(BranchPlan plan, Service service) =>
            plan.Counters.Where(c => c.Services.Any(s => s.Service == service)).OrderBy(_ => _rng.Next()).FirstOrDefault();

        private void SeedHistory(BranchPlan plan, DateOnly today)
        {
            for (var offset = 30; offset >= 1; offset--)
            {
                var date = today.AddDays(-offset);
                if (date.DayOfWeek == DayOfWeek.Sunday) continue;

                var open = date.DayOfWeek == DayOfWeek.Saturday ? 8 : 8;
                var close = date.DayOfWeek == DayOfWeek.Saturday ? 12 : 16;
                var count = 7 + _rng.Next(0, 7);

                for (var i = 0; i < count; i++)
                {
                    var service = plan.Services[_rng.Next(plan.Services.Count)];
                    var minutes = _rng.Next(open * 60, close * 60 - 30) / 15 * 15;
                    var scheduled = date.ToDateTime(new TimeOnly(minutes / 60, minutes % 60));

                    var roll = _rng.NextDouble();
                    if (roll < 0.82)
                    {
                        AddAppointment(plan, service, scheduled, QueueStatus.Completed, CounterFor(plan, service),
                            waitMinutes: 3 + _rng.NextDouble() * 22,
                            serviceMinutes: Math.Max(2, service.DefaultDurationMinutes + _rng.Next(-4, 6)));
                    }
                    else if (roll < 0.92)
                    {
                        AddAppointment(plan, service, scheduled, QueueStatus.Cancelled);
                    }
                    else
                    {
                        AddAppointment(plan, service, scheduled, QueueStatus.NoShow);
                    }
                }
            }
        }

        private void SeedToday(BranchPlan plan, DateOnly today)
        {
            var now = Quarter(_clock.LocalNow);
            Service Pick(int i) => plan.Services[i % plan.Services.Count];

            // Two completed earlier today
            for (var i = 0; i < 2; i++)
            {
                var service = Pick(i);
                AddAppointment(plan, service, now.AddMinutes(-150 + i * 30), QueueStatus.Completed, CounterFor(plan, service), 6, service.DefaultDurationMinutes);
            }

            // One in service and one being called, on different counters where possible
            var first = plan.Counters[0];
            var inService = first.Services.First().Service;
            var t1 = AddAppointment(plan, inService, now.AddMinutes(-30), QueueStatus.InService, first, 5);
            t1.ServiceStartTime = _clock.UtcNow.AddMinutes(-4);
            t1.CalledTime = _clock.UtcNow.AddMinutes(-5);
            first.Status = CounterStatus.Busy;

            if (plan.Counters.Count > 1)
            {
                var second = plan.Counters[1];
                var calledService = second.Services.First().Service;
                var t2 = AddAppointment(plan, calledService, now.AddMinutes(-20), QueueStatus.Called, second, 5);
                t2.CalledTime = _clock.UtcNow.AddMinutes(-1);
                second.Status = CounterStatus.Busy;
            }

            // Waiting customers (checked in and ordered by the queue algorithm)
            for (var i = 0; i < 4; i++)
            {
                var service = Pick(i + 1);
                var t = AddAppointment(plan, service, now.AddMinutes(-15 + i * 5), QueueStatus.Waiting);
                t.CheckInTime = _clock.UtcNow.AddMinutes(-14 + i * 3);
            }

            // Upcoming today, not yet arrived
            for (var i = 0; i < 4; i++)
            {
                AddAppointment(plan, Pick(i + 2), now.AddMinutes(30 + i * 30), QueueStatus.Confirmed);
            }

            AddAppointment(plan, Pick(0), now.AddMinutes(-110), QueueStatus.Cancelled);
            AddAppointment(plan, Pick(1), now.AddMinutes(-100), QueueStatus.NoShow);
        }

        private void SeedFuture(BranchPlan plan, DateOnly today)
        {
            var added = 0;
            for (var offset = 1; offset <= 7 && added < 4; offset++)
            {
                var date = today.AddDays(offset);
                if (date.DayOfWeek is DayOfWeek.Sunday or DayOfWeek.Saturday) continue;

                for (var i = 0; i < 3; i++)
                {
                    var service = plan.Services[_rng.Next(plan.Services.Count)];
                    var minutes = _rng.Next(9 * 60, 15 * 60) / 15 * 15;
                    AddAppointment(plan, service, date.ToDateTime(new TimeOnly(minutes / 60, minutes % 60)), QueueStatus.Confirmed);
                }

                added++;
            }
        }
    }
}