using Microsoft.EntityFrameworkCore;
using TodoApi.Models;

namespace TodoApi.Data;

public class TodoContext : DbContext
{
    public TodoContext(DbContextOptions<TodoContext> options) : base(options)
    {
    }

    public DbSet<TodoItem> TodoItems { get; set; }
    public DbSet<GameRoom> GameRooms { get; set; }
    public DbSet<PlayerSeat> PlayerSeats { get; set; }
    public DbSet<GameMove> GameMoves { get; set; }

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

        // GameRoom configuration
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

            // One-to-many: GameRoom -> PlayerSeats
            entity.HasMany(e => e.Seats)
                  .WithOne(e => e.GameRoom)
                  .HasForeignKey(e => e.GameRoomId)
                  .OnDelete(DeleteBehavior.Cascade);

            // One-to-many: GameRoom -> GameMoves
            entity.HasMany(e => e.Moves)
                  .WithOne(e => e.GameRoom)
                  .HasForeignKey(e => e.GameRoomId)
                  .OnDelete(DeleteBehavior.Cascade);
        });

        // PlayerSeat configuration
        modelBuilder.Entity<PlayerSeat>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(100);
            entity.Property(e => e.DisplayName).IsRequired().HasMaxLength(100);
            entity.Property(e => e.TagsJson).IsRequired().HasColumnType("jsonb");
            entity.Property(e => e.JoinedAt).HasDefaultValueSql("NOW()");

            // Composite index for room + user uniqueness
            entity.HasIndex(e => new { e.GameRoomId, e.UserId }).IsUnique();
        });

        // GameMove configuration
        modelBuilder.Entity<GameMove>(entity =>
        {
            entity.HasKey(e => e.Id);
            entity.Property(e => e.UserId).IsRequired().HasMaxLength(100);
            entity.Property(e => e.MoveJson).IsRequired().HasColumnType("jsonb");
            entity.Property(e => e.IdempotencyKey).HasMaxLength(100);
            entity.Property(e => e.CreatedAt).HasDefaultValueSql("NOW()");

            // Index for querying moves by room
            entity.HasIndex(e => new { e.GameRoomId, e.MoveNumber });

            // Optional: unique constraint on idempotency key per room
            entity.HasIndex(e => new { e.GameRoomId, e.IdempotencyKey })
                  .IsUnique()
                  .HasFilter("\"IdempotencyKey\" IS NOT NULL");
        });
    }
}
