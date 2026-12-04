public record EventInput(string Plate, string Stage, string Service, int Amount);
public class ServiceEvent
{
    public int Id { get; set; }
    public DateTime Time { get; set; }
    public required string Plate { get; set; }
    public required string Stage { get; set; }
    public required string Service { get; set; }
    public required string Operator { get; set; }
    public int Amount { get; set; }
}
