namespace VypusknykPlus.Application.Entities;

public class OrderStatus : BaseEntity
{
    public string Name { get; set; } = string.Empty;
    public string Color { get; set; } = string.Empty;
    public int SortOrder { get; set; }
    public bool IsFinal { get; set; }
    public bool IsActive { get; set; } = true;
    /// <summary>The one built-in status of orders waiting for a person's confirmation. See OrderDrafts.</summary>
    public bool IsDraft { get; set; }

    public ICollection<Order> Orders { get; set; } = [];
}
