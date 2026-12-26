using Microsoft.EntityFrameworkCore;

public sealed class Catalog(DbContextOptions<Catalog> options) : DbContext(options)
{
    public DbSet<Draft> Drafts => Set<Draft>();
    public DbSet<Movement> Movements => Set<Movement>();
    public DbSet<ResearchRun> ResearchRuns => Set<ResearchRun>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Draft>().HasIndex(d => d.RequestId).IsUnique();
        model.Entity<Draft>().Property(d => d.Photos).HasMaxLength(500).IsConcurrencyToken();
        model.Entity<Draft>().Property(d => d.InInventory).HasDefaultValue(false);
        model.Entity<Draft>().Property(d=>d.Revision).IsRowVersion();
        model.Entity<Draft>().Property(d=>d.Slot).HasMaxLength(64);
        model.Entity<Draft>().HasOne<Draft>().WithMany().HasForeignKey(d=>d.ParentId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Draft>().HasIndex(d=>new {d.ParentId,d.Slot}).HasDatabaseName("UX_Installation")
            .HasFilter("[ParentId] IS NOT NULL AND [Slot] IS NOT NULL").IsUnique();
        model.Entity<Movement>().HasOne<Draft>().WithMany().HasForeignKey(x=>x.ItemId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Movement>().Property(m=>m.Description).HasMaxLength(1600);
        model.Entity<ResearchRun>().HasOne<Draft>().WithMany().HasForeignKey(x=>x.ItemId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ResearchRun>().Property(r=>r.Mode).HasMaxLength(24);
        model.Entity<ResearchRun>().Property(r=>r.Outcome).HasMaxLength(24);
    }

    public Task Initialize() => Upgrade.Apply(this);
}

public sealed class Draft
{
    public int Id { get; set; }
    public Guid RequestId { get; set; }
    public DateTime CreatedUtc { get; set; } = DateTime.UtcNow;
    public required string Collection { get; set; }
    public required string ItemType { get; set; }
    public required string Location { get; set; }
    public required string Notes { get; set; }
    public required string Photos { get; set; }
    public bool InInventory { get; set; }
    public byte[] Revision { get; set; } = null!;
    public string Details {get;set;} = "{}";
    public int? ParentId {get;set;}
    public string? Slot {get;set;}
    public static string Code(int id) => $"RC-{id:D4}";

    public string[] PhotoFiles() => Photos.Split(',',StringSplitOptions.RemoveEmptyEntries);
    public string PhotoVersion() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(Photos)));

    public object Summary() => new {
        id = $"RC-{Id:D4}", CreatedUtc, Collection, ItemType, Location, Notes,
        InInventory, photoVersion = PhotoVersion(), version = Convert.ToHexString(Revision),
        details = global::Details.Parse(Details), parentId = ParentId is int p ? Code(p) : null, Slot,
        photos = PhotoFiles().Select(file => $"/api/photos/{RequestId:N}/{file}")
    };
}
