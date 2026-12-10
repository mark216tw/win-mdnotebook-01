using Microsoft.EntityFrameworkCore;

namespace Com.MdNotebook.Core.Data;

public sealed class VaultIndexDbContext : DbContext
{
    private readonly string _dbPath;

    public DbSet<IndexedNoteEntity> Notes => Set<IndexedNoteEntity>();
    public DbSet<IndexedLinkEntity> Links => Set<IndexedLinkEntity>();
    public DbSet<IndexedTagEntity> Tags => Set<IndexedTagEntity>();

    public VaultIndexDbContext(string dbPath)
    {
        _dbPath = dbPath;
    }

    protected override void OnConfiguring(DbContextOptionsBuilder optionsBuilder)
    {
        optionsBuilder.UseSqlite($"Data Source={_dbPath}");
    }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<IndexedNoteEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.RelativePath).UseCollation("NOCASE");
            entity.Property(e => e.NoteName).UseCollation("NOCASE");
            entity.HasIndex(e => e.RelativePath).IsUnique();
            entity.HasIndex(e => e.NoteName);
        });

        modelBuilder.Entity<IndexedLinkEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.SourceRelativePath).UseCollation("NOCASE");
            entity.Property(e => e.SourceNoteName).UseCollation("NOCASE");
            entity.Property(e => e.TargetName).UseCollation("NOCASE");
            entity.HasIndex(e => e.SourceRelativePath);
            entity.HasIndex(e => e.TargetName);
        });

        modelBuilder.Entity<IndexedTagEntity>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.NoteRelativePath).UseCollation("NOCASE");
            entity.Property(e => e.Tag).UseCollation("NOCASE");
            entity.HasIndex(e => e.NoteRelativePath);
            entity.HasIndex(e => e.Tag);
        });
    }
}
