using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using QFlow.Core.DTOs;
using QFlow.Core.Entities;
using QFlow.Core.Enums;
using QFlow.Core.Interfaces;
using QFlow.Infrastructure.Data;
using QFlow.Infrastructure.Services;

namespace QFlow.Tests.Services;

/// <summary>Clock whose "now" is fixed, so tests never depend on real time. Local time = UTC + 2.</summary>
public class FakeClock : IClock
{
    public DateTime UtcNow { get; set; } = new(2026, 12, 21, 6, 0, 0, DateTimeKind.Utc); // 08:00 local, a Monday
    public DateTime LocalNow => UtcNow.AddHours(2);
    public DateOnly Today => DateOnly.FromDateTime(LocalNow);
    public DateTime ToLocal(DateTime utc) => utc.AddHours(2);
    public DateTime ToUtc(DateTime local) => local.AddHours(-2);
    public void Advance(TimeSpan by) => UtcNow = UtcNow.Add(by);
}

public class NullPublisher : IRealtimePublisher
{
    public Task PublishNotificationAsync(string userId, NotificationDto notification, int unreadCount) => Task.CompletedTask;
    public Task PublishQueueChangedAsync(int branchId, DateOnly date) => Task.CompletedTask;
}

/// <summary>
/// A real SQLite database file per test class instance. Using a file (not :memory:) lets several
/// DbContexts run at the same time, which the concurrency tests need.
/// </summary>
public sealed class TestDb : IDisposable
{
    private readonly string _path = Path.Combine(Path.GetTempPath(), $"qflow-test-{Guid.NewGuid():N}.db");
    public FakeClock Clock { get; } = new();

    public int BranchId { get; private set; }
    public int ServiceId { get; private set; }
    public int CounterId { get; private set; }
    public string AgentId { get; private set; } = "";
    public string CustomerAId { get; private set; } = "";
    public string CustomerBId { get; private set; } = "";
    public string CustomerCId { get; private set; } = "";

    public TestDb(int counterCount = 1, int dailyCapacity = 0)
    {
        using var db = NewContext();
        db.Database.EnsureCreated();
        Seed(db, counterCount, dailyCapacity);
    }

    public ApplicationDbContext NewContext()
    {
        var options = new DbContextOptionsBuilder<ApplicationDbContext>()
            .UseSqlite($"Data Source={_path};Pooling=False")
            .Options;
        return new ApplicationDbContext(options);
    }

    private void Seed(ApplicationDbContext db, int counterCount, int dailyCapacity)
    {
        var org = new Organisation { OrganisationName = "Test Org" };
        var branch = new Branch
        {
            Organisation = org, BranchName = "Test Branch", Address = "1 Test St", City = "Johannesburg", Province = "Gauteng",
            Settings = new BranchSettings(),
            OperatingHours = Enum.GetValues<DayOfWeek>().Select(d => new BranchOperatingHours
            {
                DayOfWeek = d, OpeningTime = new TimeOnly(8, 0), ClosingTime = new TimeOnly(16, 0), IsClosed = d == DayOfWeek.Sunday
            }).ToList()
        };
        var service = new Service { ServiceName = "Test Service", TicketPrefix = "A", DefaultDurationMinutes = 30 };
        db.AddRange(org, branch, service);
        db.SaveChanges();

        db.BranchServices.Add(new BranchService { BranchId = branch.BranchId, ServiceId = service.ServiceId, DurationMinutes = 30, DailyCapacity = dailyCapacity });

        ApplicationUser User(string name, int? branchId = null) => new()
        {
            Id = Guid.NewGuid().ToString(), UserName = name, NormalizedUserName = name.ToUpperInvariant(),
            Email = name, FirstName = name, LastName = "Tester", BranchId = branchId
        };

        var agent = User("agent@test", branch.BranchId);
        var a = User("a@test");
        var b = User("b@test");
        var c = User("c@test");
        db.Users.AddRange(agent, a, b, c);
        db.SaveChanges();

        for (var i = 1; i <= counterCount; i++)
        {
            var counter = new ServiceCounter
            {
                BranchId = branch.BranchId, CounterNumber = i, Status = CounterStatus.Available,
                AssignedAgentId = i == 1 ? agent.Id : null
            };
            counter.Services.Add(new CounterService { ServiceId = service.ServiceId });
            db.ServiceCounters.Add(counter);
        }

        db.SaveChanges();

        BranchId = branch.BranchId;
        ServiceId = service.ServiceId;
        AgentId = agent.Id;
        CustomerAId = a.Id;
        CustomerBId = b.Id;
        CustomerCId = c.Id;
        CounterId = db.ServiceCounters.First(x => x.BranchId == branch.BranchId && x.CounterNumber == 1).CounterId;
    }

    /// <summary>Wires up the real services on a fresh DbContext.</summary>
    public Services Create()
    {
        var db = NewContext();
        var publisher = new NullPublisher();
        var queries = new QueueQueryService(db, Clock);
        var waiting = new WaitingTimeService(db, Clock, queries);
        var notifications = new NotificationService(db, Clock, publisher, waiting, NullLogger<NotificationService>.Instance);
        var events = new QueueEvents(notifications, publisher, NullLogger<QueueEvents>.Instance);
        var log = new ActivityLogService(db, Clock);
        var tickets = new TicketNumberService(db);
        return new Services
        {
            Db = db,
            Appointments = new AppointmentService(db, Clock, tickets, notifications, events, log, NullLogger<AppointmentService>.Instance),
            CheckIn = new CheckInService(db, Clock, notifications, events, log),
            Queue = new QueueService(db, Clock, queries, notifications, events, log),
            Waiting = waiting,
            Notifications = notifications,
            Queries = queries
        };
    }

    public BookingRequest Request(string time, string? date = null) => new()
    {
        BranchId = BranchId, ServiceId = ServiceId, Date = date ?? Clock.Today.ToString("yyyy-MM-dd"), Time = time
    };

    public ActingUser Agent => new(AgentId, BranchId, false, false);

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        foreach (var f in new[] { _path, _path + "-journal", _path + "-wal", _path + "-shm" })
        {
            try { if (File.Exists(f)) File.Delete(f); } catch { /* best effort */ }
        }
    }

    public class Services
    {
        public ApplicationDbContext Db { get; init; } = null!;
        public AppointmentService Appointments { get; init; } = null!;
        public CheckInService CheckIn { get; init; } = null!;
        public QueueService Queue { get; init; } = null!;
        public WaitingTimeService Waiting { get; init; } = null!;
        public NotificationService Notifications { get; init; } = null!;
        public QueueQueryService Queries { get; init; } = null!;
    }
}
