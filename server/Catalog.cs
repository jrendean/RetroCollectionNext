using Microsoft.EntityFrameworkCore;

public sealed class Catalog(DbContextOptions<Catalog> options,IHttpContextAccessor? access=null) : DbContext(options)
{
    public DbSet<DropdownValue> DropdownValues => Set<DropdownValue>();
    public DbSet<SharedModel> SharedModels => Set<SharedModel>();
    public DbSet<Draft> Drafts => Set<Draft>();
    public DbSet<Movement> Movements => Set<Movement>();
    public DbSet<ResearchRun> ResearchRuns => Set<ResearchRun>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        // Fresh install, upgrade and standalone restore share one table definition.
        model.Entity<DropdownValue>().ToTable("DropdownValues",t=>t.ExcludeFromMigrations());
        model.Entity<SharedModel>().Property(m=>m.Revision).IsRowVersion();
        model.Entity<SharedModel>().Property(m=>m.ItemType).HasMaxLength(80);
        model.Entity<Draft>().HasOne<SharedModel>().WithMany().HasForeignKey(d=>d.ModelId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<Draft>().Property(d=>d.Ownership).HasMaxLength(12).HasDefaultValue("Owned");
        model.Entity<Draft>().ToTable("Drafts",t=>t.HasCheckConstraint("CK_Ownership","[Ownership] IN ('Owned','Loaned','Sold','Retired')"));
        model.Entity<Draft>().HasQueryFilter(d=>d.TrashedUtc==null && d.Ownership=="Owned");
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
        model.Entity<ResearchRun>().HasOne(r=>r.Item).WithMany().HasForeignKey(x=>x.ItemId).OnDelete(DeleteBehavior.Restrict);
        model.Entity<ResearchRun>().Property(r=>r.ItemId).IsConcurrencyToken();
        model.Entity<ResearchRun>().Property(r=>r.Mode).HasMaxLength(24);
        model.Entity<ResearchRun>().Property(r=>r.Outcome).HasMaxLength(24);
    }

    // All writes from the app share this boundary, including photo changes and assemblies.
    public override async Task<int> SaveChangesAsync(bool acceptAllChangesOnSuccess,CancellationToken cancellationToken=default)
    {
        if(access?.HttpContext is { } ctx){
            var by=Actor(ctx);
            var now=DateTime.UtcNow;
            foreach(var entry in ChangeTracker.Entries<Draft>()){
                if(entry.State==EntityState.Added){
                    entry.Entity.CreatedBy=by;
                    entry.Entity.CreatedUtc=now;
                }else if(entry.State==EntityState.Modified){
                    entry.Entity.ModifiedBy=by;
                    entry.Entity.ModifiedUtc=now;
                }
            }
            foreach(var entry in ChangeTracker.Entries<Movement>().Where(m=>m.State==EntityState.Added))
                entry.Entity.Actor=by;
        }
        var pending=DropdownValue.Pending(this);
        if(pending.Count==0)return await base.SaveChangesAsync(acceptAllChangesOnSuccess,cancellationToken);
        // Concurrent saves may discover the same option. Serialize only the option lookup and write.
        await using var transaction=Database.CurrentTransaction==null?await Database.BeginTransactionAsync(cancellationToken):null;
        var existing=await DropdownValues.FromSqlRaw("SELECT * FROM dbo.DropdownValues WITH (UPDLOCK,HOLDLOCK)")
            .AsNoTracking().ToListAsync(cancellationToken);
        var known=existing.Concat(DropdownValues.Local).Select(v=>v.Key()).ToHashSet();
        DropdownValues.AddRange(pending.Where(v=>known.Add(v.Key())).ToList());
        var saved=await base.SaveChangesAsync(acceptAllChangesOnSuccess,cancellationToken);
        if(transaction!=null)await transaction.CommitAsync(cancellationToken);
        return saved;
    }

    internal static string Actor(HttpContext ctx)
    {
        // The cloud gate has validated the tenant and owner. Never trust an author in a client payload.
        if(ctx.User.Identity?.IsAuthenticated==true){
            var name=ctx.User.FindFirst("name")?.Value?.Trim();
            return name is {Length:>0 and <=128} && !name.Any(char.IsControl)?name:"Catalog owner";
        }
        var profile=ctx.RequestServices.GetRequiredService<IConfiguration>()["LocalSandbox"];
        return string.IsNullOrEmpty(profile)?"Local trial":"Sandbox "+profile;
    }

    public Task Initialize() => Upgrade.Apply(this);
}

public sealed class Draft
{
    [System.ComponentModel.DataAnnotations.MaxLength(128)]
    public string? CreatedBy {get;set;}
    [System.ComponentModel.DataAnnotations.MaxLength(128)]
    public string? ModifiedBy {get;set;}
    public DateTime? ModifiedUtc {get;set;}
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
    public Guid? ModelId {get;set;}
    public string Ownership {get;set;}="Owned";
    public DateOnly? StatusDate {get;set;}
    public DateTime? TrashedUtc {get;set;}
    public int? ParentId {get;set;}
    public string? Slot {get;set;}
    public static string Code(int id) => $"RC-{id:D4}";

    public string[] PhotoFiles() => Photos.Split(',',StringSplitOptions.RemoveEmptyEntries);
    public string PhotoVersion() => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(
        System.Text.Encoding.UTF8.GetBytes(Photos)));

    public (Details Details,string Notes) EditableFields()
    {
        var details=global::Details.Parse(Details);
        var notes=Notes;
        // Older OneNote imports stored the review reason on the first line.
        // Project it for legacy backups. A normal edit persists the separate fields.
        const string prefix="Needs review: ";
        if(details.ReviewReason==null && notes.StartsWith(prefix,StringComparison.Ordinal) &&
            details.Description.StartsWith("Imported from OneNote",StringComparison.Ordinal)){
            var end=notes.IndexOf('\n');
            var reason=notes[prefix.Length..(end<0?notes.Length:end)].Trim();
            if(reason.Length is >0 and <=300 && !reason.Any(char.IsControl)){
                details=details with { ReviewReason=reason };
                notes=end<0?"":notes[end..].TrimStart('\r','\n');
            }
        }
        return (details,notes);
    }

    public object Summary()
    {
        var (details,notes)=EditableFields();
        return new {
            id = $"RC-{Id:D4}", CreatedUtc, Collection, ItemType, Location, notes,
            InInventory, ModelId, Ownership, StatusDate, TrashedUtc, photoVersion = PhotoVersion(), version = Convert.ToHexString(Revision),
            details, parentId = ParentId is int p ? Code(p) : null, Slot,
            photos = PhotoFiles().Select(file => $"/api/photos/{RequestId:N}/{file}")
        };
    }
}
