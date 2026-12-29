using VypusknykPlus.Application.DTOs.Admin;

namespace VypusknykPlus.Application.Services;

/// <summary>Products as a table: a file to fill in and the rows that come back</summary>
public interface IProductSheetService
{
    /// <summary>An .xlsx file with a sheet for each category. Without products it is a form for new ones</summary>
    Task<byte[]> ExportAsync(bool withProducts);

    /// <summary>
    /// Compares the rows with the saved products and, if asked, saves those without errors.
    /// Photos are only listed: they are added one by one afterwards, because downloading takes long.
    /// </summary>
    Task<ProductImportResponse> ImportAsync(ProductImportRequest request, bool save);
}
