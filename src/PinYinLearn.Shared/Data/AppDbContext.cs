using Microsoft.EntityFrameworkCore;
using PinYinLearn.Shared.Models;

namespace PinYinLearn.Shared.Data;

public sealed class AppDbContext : DbContext
{
    public AppDbContext(DbContextOptions<AppDbContext> options) : base(options)
    {
    }

    public DbSet<Learner> Learners => Set<Learner>();
    public DbSet<WordProgress> WordProgresses => Set<WordProgress>();
    public DbSet<Attempt> Attempts => Set<Attempt>();
    public DbSet<LevelProgress> LevelProgresses => Set<LevelProgress>();
    public DbSet<WordActivityProgress> WordActivityProgresses => Set<WordActivityProgress>();
    public DbSet<AppSettings> AppSettings => Set<AppSettings>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<WordProgress>()
            .HasIndex(x => new { x.LearnerId, x.PackId, x.LevelId, x.WordId })
            .IsUnique();

        modelBuilder.Entity<LevelProgress>()
            .HasIndex(x => new { x.LearnerId, x.PackId, x.LevelId })
            .IsUnique();

        modelBuilder.Entity<WordActivityProgress>()
            .HasIndex(x => new { x.LearnerId, x.PackId, x.LevelId, x.WordId, x.ActivityType })
            .IsUnique();

        modelBuilder.Entity<AppSettings>()
            .HasIndex(x => x.LearnerId)
            .IsUnique();
    }
}
