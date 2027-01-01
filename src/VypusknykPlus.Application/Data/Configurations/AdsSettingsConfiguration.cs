using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data.Configurations;

public class AdsSettingsConfiguration : IEntityTypeConfiguration<AdsSettings>
{
    public void Configure(EntityTypeBuilder<AdsSettings> builder)
    {
        builder.Property(s => s.Id).ValueGeneratedNever();
        builder.Property(s => s.MonthlyLimit).HasPrecision(10, 2);
        // With 20% VAT on top it is the 6000 hryvnias a month the owner is ready to pay
        builder.HasData(new AdsSettings { MonthlyLimit = 5000 });
    }
}
