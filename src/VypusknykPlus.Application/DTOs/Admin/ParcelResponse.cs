namespace VypusknykPlus.Application.DTOs.Admin;

/// <param name="Weight">Kilograms. null while some product of the order has no weight</param>
/// <param name="Length">Centimetres. null while some product of the order has no size</param>
/// <param name="NoWeight">Names of the items without a weight</param>
/// <param name="NoSize">Names of the items without a size</param>
public record ParcelResponse(decimal? Weight, int? Length, int? Width, int? Height, List<string> NoWeight, List<string> NoSize);
