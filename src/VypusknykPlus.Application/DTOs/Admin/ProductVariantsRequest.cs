using System.ComponentModel.DataAnnotations;

namespace VypusknykPlus.Application.DTOs.Admin;

public class ProductVariantsRequest
{
    /// <summary>The other products of the group. An empty list takes only this product out of it</summary>
    [Required(ErrorMessage = "Вкажіть товари"), MaxLength(200, ErrorMessage = "В одній групі може бути до 200 товарів")]
    public List<long> ProductIds { get; set; } = null!;
}
