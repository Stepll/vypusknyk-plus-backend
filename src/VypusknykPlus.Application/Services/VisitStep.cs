namespace VypusknykPlus.Application.Services;

/// <summary>How far a visit of the shop has gone. The shop sends each step once in a visit (src/utils/channel.ts, the same list).</summary>
public static class VisitStep
{
    /// <summary>In the order of the way: a product or a constructor is opened, something is in the cart, the order form is opened, the order is made.</summary>
    public static readonly string[] All = ["product", "cart", "checkout", "order"];

    public static IEnumerable<string> Known(IEnumerable<string>? steps) => All.Intersect(steps ?? []);
}
