using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
public class JournalRevision
{
    private long value;
    public long Current => Interlocked.Read(ref value);
    public void Advance() => Interlocked.Increment(ref value);
}
public class Workshop(EventRepository repository, IMemoryCache cache, JournalRevision revision, ILogger<Workshop> log)
{
    public static readonly string[] Stages = ["Приём", "Диагностика", "Ремонт", "Выдача"];
    public static bool Valid(EventInput input) =>
        !string.IsNullOrWhiteSpace(input.Plate) && input.Plate.Trim().Length <= 12 &&
        !string.IsNullOrWhiteSpace(input.Service) && input.Service.Trim().Length <= 120 &&
        Stages.Contains(input.Stage) && input.Amount is >= 0 and <= 10000000;
    public static ServiceEvent Create(EventInput input, string user) => new() {
        Plate = input.Plate.Trim().ToUpperInvariant(), Stage = input.Stage, Service = input.Service.Trim(),
        Amount = input.Amount, Time = DateTime.UtcNow, Operator = user
    };
    public async Task Save(List<ServiceEvent> rows)
    {
        await repository.Save(rows);
        revision.Advance();
        log.LogInformation("Сохранено событий: {Count}", rows.Count);
    }
    public async Task<object> Summary()
    {
        return (await cache.GetOrCreateAsync($"summary-{revision.Current}", async entry => {
            entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(2);
            return await repository.Read().GroupBy(e => e.Stage)
                .Select(g => new { stage = g.Key, count = g.Count(), amount = g.Sum(e => (long)e.Amount) }).ToListAsync();
        }))!;
    }
    public async Task<bool> Delete(int id)
    {
        if (await repository.Delete(id) == 0) return false;
        revision.Advance();
        log.LogInformation("Удалена запись {Id}", id);
        return true;
    }
}
