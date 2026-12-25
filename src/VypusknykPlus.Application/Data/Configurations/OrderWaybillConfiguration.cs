using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data.Configurations;

public class OrderWaybillConfiguration : IEntityTypeConfiguration<OrderWaybill>
{
    public void Configure(EntityTypeBuilder<OrderWaybill> builder)
    {
        builder.HasOne(w => w.Order).WithOne(o => o.Waybill)
            .HasForeignKey<OrderWaybill>(w => w.OrderId).OnDelete(DeleteBehavior.Cascade);

        builder.Property(w => w.DocumentRef).HasMaxLength(36);
        builder.Property(w => w.Number).HasMaxLength(36);
        builder.Property(w => w.EstimatedDelivery).HasMaxLength(20);
        builder.Property(w => w.Status).HasMaxLength(300);
        builder.Property(w => w.DeliveryCost).HasPrecision(10, 2);
        builder.Property(w => w.Afterpayment).HasPrecision(10, 2);
        builder.HasIndex(w => w.OrderId).IsUnique();
        builder.HasIndex(w => w.Number);
    }
}
