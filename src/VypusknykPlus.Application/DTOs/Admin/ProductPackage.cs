namespace VypusknykPlus.Application.DTOs.Admin;

/// <summary>One piece of a product, packed</summary>
public class ProductPackage
{
    public int? WeightGrams { get; set; }
    public decimal? LengthCm { get; set; }
    public decimal? WidthCm { get; set; }
    public decimal? HeightCm { get; set; }
}
