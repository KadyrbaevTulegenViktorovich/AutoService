using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.EntityFrameworkCore.Infrastructure;
public class WorkshopDb(DbContextOptions<WorkshopDb> options) : DbContext(options)
{
    public DbSet<ServiceEvent> Events => Set<ServiceEvent>();
}
[DbContext(typeof(WorkshopDb)), Migration("202612010001_Initial")]
public class Initial : Migration
{
    protected override void Up(MigrationBuilder migration) => migration.Sql("""
        CREATE TABLE Events (Id INTEGER PRIMARY KEY AUTOINCREMENT, Time TEXT NOT NULL,
        Plate TEXT NOT NULL, Stage TEXT NOT NULL, Service TEXT NOT NULL, Operator TEXT NOT NULL, Amount INTEGER NOT NULL);
        CREATE INDEX IX_Events_Plate ON Events(Plate);
        """);
    protected override void Down(MigrationBuilder migration) => migration.DropTable("Events");
}
public class EventRepository(WorkshopDb db)
{
    public Task<int> Delete(int id) => db.Events.Where(e => e.Id == id).ExecuteDeleteAsync();
    public IQueryable<ServiceEvent> Read(string? plate = null, string? stage = null)
    {
        var query = db.Events.AsNoTracking();
        if (!string.IsNullOrWhiteSpace(plate)) query = query.Where(e => e.Plate == plate.Trim().ToUpperInvariant());
        if (!string.IsNullOrWhiteSpace(stage)) query = query.Where(e => e.Stage == stage);
        return query.OrderByDescending(e => e.Id);
    }
    public async Task Save(IEnumerable<ServiceEvent> events)
    {
        db.Events.AddRange(events);
        await db.SaveChangesAsync();
    }
}
