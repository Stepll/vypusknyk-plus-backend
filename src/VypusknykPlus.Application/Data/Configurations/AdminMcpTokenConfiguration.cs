using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data.Configurations;

public class AdminMcpTokenConfiguration : IEntityTypeConfiguration<AdminMcpToken>
{
    public void Configure(EntityTypeBuilder<AdminMcpToken> builder)
    {
        builder.Property(t => t.Name).HasMaxLength(60);
        builder.Property(t => t.TokenHash).HasMaxLength(64);
        builder.Property(t => t.Stamp).HasMaxLength(64);
        builder.HasIndex(t => t.TokenHash).IsUnique();
        builder.HasIndex(t => t.AdminId);
    }
}
