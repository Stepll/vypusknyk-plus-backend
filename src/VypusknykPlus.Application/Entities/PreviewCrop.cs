namespace VypusknykPlus.Application.Entities;

/// <summary>The part of the main photo that the catalog shows. All numbers are shares of the photo, from 0 to 1</summary>
public record PreviewCrop(double X, double Y, double Width, double Height)
{
    private const double MinSize = 0.01;
    private const double Rounding = 0.001;

    public bool IsInsidePhoto() =>
        X >= 0 && Y >= 0 && Width >= MinSize && Height >= MinSize && X + Width <= 1 + Rounding && Y + Height <= 1 + Rounding;

    // The history of changes shows it like this
    public override string ToString() => FormattableString.Invariant(
        $"зліва {X * 100:0}%, зверху {Y * 100:0}%, ширина {Width * 100:0}%, висота {Height * 100:0}%");
}
