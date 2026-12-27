using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data.Configurations;

public class AdminSecurityConfiguration : IEntityTypeConfiguration<AdminSecurity>
{
    public void Configure(EntityTypeBuilder<AdminSecurity> builder)
    {
        builder.HasKey(s => s.AdminId);
        builder.Property(s => s.AdminId).ValueGeneratedNever();
        builder.Property(s => s.Secret).HasMaxLength(200);
    }
}
