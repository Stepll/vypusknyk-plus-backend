using ClosedXML.Excel;
using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services;

public partial class ProductSheetService
{
    private const int LastRow = 1000; // rows that get lists of values to choose from

    private static readonly string[] Instructions =
    [
        "Як заповнювати",
        "Кожна категорія має свій аркуш. Один рядок — один товар.",
        "Щоб додати товар, заповніть вільний рядок внизу. ID лишіть порожнім. Обов'язкові лише назва й ціна.",
        "Щоб змінити товар, виправте його рядок. ID не чіпайте: за ним сайт знаходить товар.",
        "Порожня клітинка нічого не змінює. Щоб стерти значення на сайті, напишіть «-».",
        "Зайві колонки й рядки можна видалити, з товарами на сайті нічого не станеться.",
        "Статус «Прихований» — товару не видно на сайті. Так можна підготувати товар заздалегідь.",
        "Статус «Видалений» — товару немає ні на сайті, ні в списку товарів. Повернути його можна в адмінці.",
        "Група варіантів: дайте кільком товарам однаковий текст, наприклад «3Д атлас», і на сторінці товару покупець вибере напис і колір.",
        "Вага й розміри: одна штука з пакуванням. Вони підставляються в накладну Нової Пошти.",
        "Фото: посилання на картинку або назва файлу з комп'ютера, наприклад medal-1.jpg. Кілька фото розділяйте комою. Перше стане головним.",
        "Фото тут лише додаються. Прибрати зайве можна у формі товару.",
        "Зелені колонки — характеристики. Заповнюйте лише те, що знаєте напевно: їх бачать покупець, Google та AI-помічники.",
        "Готове завантажте кнопкою «Імпорт» у розділі «Продукти». Перед збереженням сайт покаже, що зміниться.",
    ];

    public async Task<byte[]> ExportAsync(bool withProducts)
    {
        var categories = new Categories(await db.ProductCategories.Include(c => c.Subcategories).AsNoTracking().OrderBy(c => c.Order).ThenBy(c => c.Id).ToListAsync());
        var products = withProducts
            ? await db.Products.IgnoreQueryFilters().Where(p => !p.IsRemoved).Include(p => p.Images.OrderBy(i => i.CreatedAt)).AsNoTracking().OrderBy(p => p.Id).ToListAsync()
            : [];

        using var book = new XLWorkbook();
        var help = book.AddWorksheet("Як заповнювати");
        help.Column(1).Width = 110;
        help.Column(1).Style.Alignment.WrapText = true;
        for (var i = 0; i < Instructions.Length; i++) help.Cell(i + 1, 1).Value = Instructions[i];
        help.Cell(1, 1).Style.Font.SetBold().Font.SetFontSize(14);

        var lists = book.AddWorksheet("Списки");
        foreach (var category in categories.All)
            AddCategory(book, lists, category, [.. products.Where(p => p.CategoryId == category.Id)], categories);
        lists.Hide();
        if (withProducts && book.Worksheets.Count > 2) book.Worksheet(3).SetTabActive();

        using var file = new MemoryStream();
        book.SaveAs(file);
        return file.ToArray();
    }

    private void AddCategory(XLWorkbook book, IXLWorksheet lists, ProductCategory category, List<Product> products, Categories categories)
    {
        var name = SheetName(category.Name);
        if (book.Worksheets.Contains(name)) return; // two categories with one name: nobody can tell their sheets apart
        var sheet = book.AddWorksheet(name);

        var templates = ProductAttributeSets.For(category.Name);
        // What was added by hand in the form goes after the set
        var attributes = templates.Select(t => t.Name)
            .Concat(products.SelectMany(p => p.Attributes).Select(a => a.Name)).DistinctBy(Key).ToList();
        // Only ribbons are filtered by colour
        var fields = Fields.Where(f => f.Property != nameof(SaveProductRequest.Color)
            || category.Name.Contains("стріч", StringComparison.OrdinalIgnoreCase) || products.Any(p => p.Color is not null)).ToList();
        string[] headers = [Id, .. fields.Select(f => f.Name), Photos, .. attributes];
        var firstAttribute = headers.Length - attributes.Count + 1;

        for (var column = 1; column <= headers.Length; column++)
        {
            var header = headers[column - 1];
            sheet.Cell(1, column).Value = header;
            sheet.Cell(1, column).Style.Fill.BackgroundColor = XLColor.FromHtml(column >= firstAttribute ? "#D1FAE5" : "#E0E7FF");
            sheet.Column(column).Width = header switch { Id => 7, "Назва" => 36, "Опис" => 50, Photos => 40, "Ціна" or "Популярний" or "Новинка" => 12, _ => 20 };
            // Excel would turn «10.12» into a date and «007» into 7
            if (!(header is Id or "Ціна" or "Мін. кількість" || IsPackage(header))) sheet.Column(column).Style.NumberFormat.Format = "@";

            string[] values = column >= firstAttribute ? templates.FirstOrDefault(t => t.Name == header)?.Options ?? [] : header switch
            {
                "Категорія" => [.. categories.All.Select(c => c.Name)],
                "Підкатегорія" => [.. category.Subcategories.OrderBy(s => s.Order).Select(s => s.Name)],
                "Колір для фільтра" => [.. ProductColors.Names],
                "Популярний" or "Новинка" => [Yes, No],
                "Статус" => [Active, Hidden, Removed],
                "Наявність" => [.. ProductAvailability.Labels.Values],
                _ => [],
            };
            var hint = column >= firstAttribute ? templates.FirstOrDefault(t => t.Name == header)?.Hint : header switch
            {
                Id => "Для нового товару лишіть порожнім",
                "Категорія" => $"Якщо порожньо, буде «{category.Name}»",
                "Теги" => "Через кому",
                "Артикул" => "Ваш код товару. У двох товарів не може бути однаковий",
                "Група варіантів" => "Однаковий текст у кількох товарів — на сайті між ними буде вибір напису й кольору",
                "Вага, г" => "Одна штука з пакуванням",
                Photos => "Посилання або назви файлів через кому. Перше фото головне",
                _ => null,
            };
            AddList(sheet.Range(2, column, LastRow, column), lists, values, hint);
        }

        for (var i = 0; i < products.Count; i++)
        {
            var product = ToRequest(products[i]);
            for (var column = 1; column <= headers.Length; column++)
            {
                var cell = sheet.Cell(i + 2, column);
                var header = headers[column - 1];
                if (column >= firstAttribute) SetText(cell, ValueOf(product, header));
                else if (header == Id) cell.Value = products[i].Id;
                else if (header == "Ціна") cell.Value = product.Price;
                else if (header == "Мін. кількість") cell.Value = product.MinOrder;
                else if (IsPackage(header)) { if (PackageNumber(product.Package!, header) is { } number) cell.Value = number; }
                else if (header == Photos) SetText(cell, string.Join(",\n", products[i].Images.Select(image => images.GetPublicUrl(image.ImageKey))));
                else SetText(cell, fields.First(f => f.Name == header).Show(product, categories));
            }
        }

        sheet.Row(1).Style.Font.SetBold();
        sheet.SheetView.Freeze(1, 2);
        sheet.Rows(2, products.Count + 1).Height = 15; // long descriptions and lists of photos would stretch the rows
    }

    private static bool IsPackage(string header) => Fields.Any(f => f.Name == header && f.Property.StartsWith("Package."));

    private static decimal? PackageNumber(ProductPackage package, string header) => header switch
    {
        "Вага, г" => package.WeightGrams,
        "Довжина пакування, см" => package.LengthCm,
        "Ширина пакування, см" => package.WidthCm,
        _ => package.HeightCm,
    };

    private static void SetText(IXLCell cell, string text)
    {
        if (text != "") cell.Value = text; // always text: ClosedXML makes a formula only when asked
    }

    private static void AddList(IXLRange range, IXLWorksheet lists, string[] values, string? hint)
    {
        if (values.Length == 0 && hint is null) return;
        var validation = range.CreateDataValidation();
        // Only a help: what the site does not accept, it explains on import
        validation.ShowErrorMessage = false;
        validation.IgnoreBlanks = true;
        if (hint is not null)
        {
            validation.ShowInputMessage = true;
            validation.InputMessage = hint;
        }
        if (values.Length == 0) return;

        var column = (lists.LastColumnUsed()?.ColumnNumber() ?? 0) + 1;
        for (var i = 0; i < values.Length; i++) lists.Cell(i + 1, column).Value = values[i];
        validation.List(lists.Range(1, column, values.Length, column), true);
    }

    private static long CategoryOfSheet(string sheet, Categories categories) =>
        categories.All.FirstOrDefault(c => Key(SheetName(c.Name)) == Key(sheet))?.Id ?? 0;

    /// <summary>Excel allows 31 characters and not every one of them</summary>
    private static string SheetName(string category)
    {
        var name = string.Concat(category.Select(c => @"\/?*[]:'".Contains(c) ? ' ' : c)).Trim();
        return name.Length > 31 ? name[..31].Trim() : name;
    }
}
