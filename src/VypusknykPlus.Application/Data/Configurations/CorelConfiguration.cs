using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data.Configurations;

public class CorelFileConfiguration : IEntityTypeConfiguration<CorelFile>
{
    public void Configure(EntityTypeBuilder<CorelFile> builder)
    {
        builder.Property(f => f.Name).HasMaxLength(200);
        builder.Property(f => f.StorageKey).HasMaxLength(100);
        builder.HasQueryFilter(f => !f.IsDeleted);
    }
}

public class CorelTemplateConfiguration : IEntityTypeConfiguration<CorelTemplate>
{
    public void Configure(EntityTypeBuilder<CorelTemplate> builder)
    {
        builder.Property(t => t.Name).HasMaxLength(200);
        builder.Property(t => t.StorageKey).HasMaxLength(100);
        builder.HasOne(t => t.File).WithMany().HasForeignKey(t => t.FileId).OnDelete(DeleteBehavior.Restrict);
        builder.HasQueryFilter(t => !t.IsDeleted);
    }
}
