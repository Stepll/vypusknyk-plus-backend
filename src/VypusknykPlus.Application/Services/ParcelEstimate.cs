using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

/// <summary>Weight and size of a parcel by its products, to fill in a waybill. A person checks them before sending</summary>
public static class ParcelEstimate
{
    private const int MaxSide = 120; // Nova Poshta does not take longer ones

    /// <param name="items">A product is null for what a buyer made in the constructor</param>
    public static ParcelResponse Of(IReadOnlyCollection<(string Name, Product? Product, int Quantity)> items)
    {
        var noWeight = items.Where(i => i.Product?.WeightGrams is null).Select(i => i.Name).Distinct().ToList();
        var noSize = items.Where(i => i.Product is not { PackageLengthCm: not null, PackageWidthCm: not null, PackageHeightCm: not null })
            .Select(i => i.Name).Distinct().ToList();

        // A part of the weight would look like the whole one
        decimal? weight = items.Count == 0 || noWeight.Count > 0 ? null
            : Math.Max(0.1m, Math.Ceiling(items.Sum(i => (decimal)i.Product!.WeightGrams!.Value * i.Quantity) / 100) / 10);
        int[]? box = items.Count == 0 || noSize.Count > 0 ? null : Box(items);
        return new ParcelResponse(weight, box?[0], box?[1], box?[2], noWeight, noSize);
    }

    /// <summary>The largest piece must fit in, then the shortest side grows until there is room for everything</summary>
    private static int[] Box(IReadOnlyCollection<(string Name, Product? Product, int Quantity)> items)
    {
        int[] box = [1, 1, 1];
        var volume = 0m;
        foreach (var (_, p, quantity) in items)
        {
            decimal[] sides = [p!.PackageLengthCm!.Value, p.PackageWidthCm!.Value, p.PackageHeightCm!.Value];
            volume += sides[0] * sides[1] * sides[2] * quantity;
            Array.Sort(sides, (a, b) => b.CompareTo(a));
            for (var i = 0; i < 3; i++) box[i] = Math.Max(box[i], (int)Math.Ceiling(sides[i]));
        }
        while ((decimal)box[0] * box[1] * box[2] < volume && box.Min() < MaxSide) box[Array.LastIndexOf(box, box.Min())]++;
        Array.Sort(box, (a, b) => b.CompareTo(a));
        return box;
    }
}
