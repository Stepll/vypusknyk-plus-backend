using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data.Configurations;

public class TelegramAccountConfiguration : IEntityTypeConfiguration<TelegramAccount>
{
    public void Configure(EntityTypeBuilder<TelegramAccount> builder)
    {
        builder.HasKey(a => a.TelegramId);
        builder.Property(a => a.TelegramId).ValueGeneratedNever();
        builder.Property(a => a.Name).HasMaxLength(200);
        builder.Property(a => a.Username).HasMaxLength(64);
        builder.Property(a => a.GuestToken).HasMaxLength(36);
        builder.Property(a => a.AdminStamp).HasMaxLength(64);
        builder.HasOne(a => a.User).WithMany().HasForeignKey(a => a.UserId).OnDelete(DeleteBehavior.SetNull);
        builder.HasIndex(a => a.UserId).IsUnique();
        builder.HasIndex(a => a.AdminId).IsUnique();
        builder.HasIndex(a => a.GuestToken).IsUnique();
    }
}

public class TelegramMessageConfiguration : IEntityTypeConfiguration<TelegramMessage>
{
    public void Configure(EntityTypeBuilder<TelegramMessage> builder)
    {
        builder.Property(m => m.FileId).HasMaxLength(300);
        builder.Property(m => m.FileKind).HasMaxLength(20);
        builder.Property(m => m.Key).HasMaxLength(200);
        builder.HasIndex(m => new { m.TelegramId, m.Key }).IsUnique().HasFilter("\"Key\" IS NOT NULL");
        builder.HasIndex(m => m.NextTryAt).HasFilter("\"SentAt\" IS NULL");
    }
}
