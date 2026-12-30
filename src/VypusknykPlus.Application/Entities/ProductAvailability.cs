namespace VypusknykPlus.Application.Entities;

/// <summary>Whether a product can be bought. One that is out of stock keeps its page</summary>
public static class ProductAvailability
{
    public const string InStock = "in_stock", MadeToOrder = "made_to_order", OutOfStock = "out_of_stock";

    public static readonly Dictionary<string, string> Labels = new()
    {
        [InStock] = "В наявності", [MadeToOrder] = "Під замовлення", [OutOfStock] = "Немає в наявності",
    };
}
