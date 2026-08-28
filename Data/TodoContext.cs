using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using TodoApi.Models;

namespace TodoApi.Data;

public class TodoContext : IdentityDbContext<IdentityUser>
{
    public TodoContext(DbContextOptions<TodoContext> options) : base(options)
    {
    }

    public DbSet<TodoItem> TodoItems { get; set; }
    public DbSet<GameRoom> GameRooms { get; set; }
    public DbSet<PlayerSeat> PlayerSeats { get; set; }
    public DbSet<GameMove> GameMoves { get; set; }
    public DbSet<RefreshToken> RefreshTokens { get; set; }
    public DbSet<SoloSnapshot> SoloSnapshots { get; set; }
    public DbSet<PublicProfile> PublicProfiles { get; set; }
    public DbSet<Guild> Guilds { get; set; }
    public DbSet<GuildMembership> GuildMemberships { get; set; }
    public DbSet<GuildPost> GuildPosts { get; set; }

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        modelBuilder.Entity<TodoItem>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Title).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Description).HasMaxLength(1000);
            entity.Property(e => e.IsCompleted).HasDefaultValue(false);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");
        });

        modelBuilder.Entity<GameRoom>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.HasIndex(e => e.RoomId).IsUnique();
            entity.Property(e => e.RoomId).IsRequired().HasMaxLength(32);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(200);
            entity.Property(e => e.Status).IsRequired().HasMaxLength(50);
            entity.Property(e => e.RulesKey).HasMaxLength(100);
            entity.Property(e => e.OptionsJson).IsRequired().HasColumnType("jsonb");
            entity.Property(e => e.StateJson).HasColumnType("jsonb");
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");

            entity.HasMany(e => e.Seats)
                  .WithOne(e => e.GameRoom)
                  .HasForeignKey(e => e.GameRoomId)
                  .OnDelete(DeleteBehavior.Cascade);

            entity.HasMany(e => e.Moves)
                  .WithOne(e => e.GameRoom)
                  .HasForeignKey(e => e.GameRoomId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<PlayerSeat>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(100);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.TagsJson).IsRequired().HasColumnType("jsonb");
            entity.Property(e => e.JoinedAt).HasDefaultValueSql("NOW()");
            entity.HasIndex(e => new { e.GameRoomId, e.UserId }).IsUnique();
        });

        modelBuilder.Entity<GameMove>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(100);
            entity.Property(e => e.MoveJson).IsRequired().HasColumnType("jsonb");
            entity.Property(e => e.IdempotencyKey).HasMaxLength(100);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");
            entity.HasIndex(e => new { e.GameRoomId, e.MoveNumber });
            entity.HasIndex(e => new { e.GameRoomId, e.IdempotencyKey })
                  .IsUnique()
                  .HasFilter("\"IdempotencyKey\" IS NOT NULL");
        });

        modelBuilder.Entity<RefreshToken>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.TokenHash).IsRequired().HasMaxLength(128);
            entity.HasIndex(e => e.TokenHash).IsUnique();
            entity.HasIndex(e => e.UserId);
        });

        modelBuilder.Entity<SoloSnapshot>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.Payload).HasColumnType("jsonb").IsRequired();
        });

        modelBuilder.Entity<PublicProfile>(entity =>
        {
            entity.HasKey(e => e.UserId);
            entity.Property(e => e.UserId).HasMaxLength(450);
            entity.Property(e => e.Handle).IsRequired().HasMaxLength(64);
            entity.Property(e => e.DisplayName).HasMaxLength(100);
            entity.HasIndex(e => e.Handle).IsUnique();
        });

        modelBuilder.Entity<Guild>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.Name).IsRequired().HasMaxLength(80);
            entity.Property(e => e.Code).IsRequired().HasMaxLength(6);
            entity.Property(e => e.OwnerUserId).IsRequired().HasMaxLength(450);
            entity.HasIndex(e => e.Code).IsUnique();
        });

        modelBuilder.Entity<GuildMembership>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.DisplayName).HasMaxLength(100);
            entity.HasIndex(e => new { e.GuildId, e.UserId }).IsUnique();
            entity.HasIndex(e => e.UserId);
        });

        modelBuilder.Entity<GuildPost>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(450);
            entity.Property(e => e.DisplayName).HasMaxLength(100);
            entity.Property(e => e.Text).IsRequired().HasMaxLength(2000);
            entity.HasIndex(e => new { e.GuildId, e.CreatedAt });
        });
    }
}
