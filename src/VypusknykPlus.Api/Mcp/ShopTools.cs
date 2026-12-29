using System.ComponentModel;
using ModelContextProtocol.Server;
using VypusknykPlus.Api.Infrastructure;
using VypusknykPlus.Application.Services.Assistant;

namespace VypusknykPlus.Api.Mcp;

/// <summary>Tools for AI assistants of buyers. The descriptions are read by the assistant, so they say when and how to use each.</summary>
[McpServerToolType]
public class ShopTools(ShopAssistant shop, IHttpContextAccessor http)
{
    public const string Instructions =
        """
        Магазин «Випускник+»: стрічки на випускний з іменами, медалі, грамоти. Доставка по Україні, ціни в гривнях.
        Порядок для замовлення: catalog або ribbon_options, далі validate_names, quote, find_delivery_point, create_order_draft.
        Ціни, терміни й знижки беріть лише з відповідей інструментів. Перед create_order_draft покажіть покупцю склад, суму, отримувача й адресу та дочекайтесь згоди.
        Напис один на всю позицію: якщо потрібні «Випускник» і «Випускниця», це дві позиції. Уточніть це до створення чернетки.
        Матеріал, друк, шрифт, емблема й колір тексту необов'язкові: не розпитуйте про них, quote підставить типові. Назвіть їх покупцю разом із сумою.
        Замовлення підтверджує й оплачує сам покупець за посиланням з create_order_draft. Не кажіть, що замовлення прийняте, доки він цього не зробив.
        """;

    [McpServerTool(Name = "catalog", Title = "Каталог товарів", ReadOnly = true, OpenWorld = false)]
    [Description("Готові товари: ціни, характеристики (матеріал, розмір, колір, для кого), мінімальна кількість, категорії, посилання. Без параметрів повертає все.")]
    public Task<object> Catalog(
        [Description("Слова для пошуку в назві, описі й характеристиках, українською")] string? search = null,
        [Description("Назва категорії, наприклад «Медалі»")] string? category = null) => shop.CatalogAsync(search, category);

    [McpServerTool(Name = "ribbon_options", Title = "Варіанти стрічки", ReadOnly = true, OpenWorld = false)]
    [Description("З чого складається стрічка з власним написом: матеріали, кольори, друк, шрифти, емблеми, що з чим не поєднується, обмеження довжини, ціни. Викличте перед quote, якщо стрічка не з каталогу.")]
    public Task<object> RibbonOptions() => shop.RibbonOptionsAsync();

    [McpServerTool(Name = "validate_names", Title = "Перевірка списку імен", ReadOnly = true, OpenWorld = false)]
    [Description("Розбирає список, скопійований з Excel чи повідомлення, на класи й імена та шукає помилки: повтори, латинські літери серед українських, зайві символи, задовгі рядки. Передавайте список дослівно, нічого не виправляючи. Нічого не зберігає.")]
    public Task<object> ValidateNames(
        [Description("Текст списку: одна людина в рядку, клас окремим рядком («11-А») або колонкою. Колонки через табуляцію, «;» або кому")] string list) => shop.CheckNamesAsync(list);

    [McpServerTool(Name = "quote", Title = "Розрахунок вартості", ReadOnly = true, OpenWorld = false)]
    [Description("Рахує точну суму зі знижками, доставку, термін виготовлення і способи оплати. Нічого не замовляє.")]
    public Task<object> Quote([Description("Позиції замовлення")] List<AssistantItem> items) => shop.QuoteAsync(items);

    [McpServerTool(Name = "find_delivery_point", Title = "Відділення Нової Пошти", ReadOnly = true, OpenWorld = true)]
    [Description("Шукає відділення й поштомати Нової Пошти. Значення name, branch_ref і city_ref передайте в create_order_draft.")]
    public Task<object> FindDeliveryPoint(
        [Description("Місто українською, без області")] string city,
        [Description("Номер відділення або вулиця")] string? branch = null,
        [Description("settlement_ref з other_cities, якщо потрібне інше місто з такою ж назвою")] Guid? settlement_ref = null,
        CancellationToken ct = default) => shop.FindDeliveryPointAsync(city, settlement_ref, branch, ct);

    [McpServerTool(Name = "create_order_draft", Title = "Створити чернетку замовлення", ReadOnly = false, Destructive = false, Idempotent = false, OpenWorld = false)]
    [Description("Створює чернетку й повертає посилання, за яким покупець перевіряє, виправляє й підтверджує замовлення. Викликайте один раз і лише після згоди покупця зі складом, сумою та адресою. Імена, телефон і адресу беріть тільки від покупця, нічого не вигадуйте. Щоб виправити вже створену чернетку, покупець змінює її на сторінці за посиланням.")]
    public Task<object> CreateOrderDraft(
        [Description("Позиції, такі самі, як у quote")] List<AssistantItem> items,
        [Description("Доставка")] AssistantDelivery delivery,
        [Description("Прізвище та ім'я отримувача")] string recipient_name,
        [Description("Телефон отримувача, +380XXXXXXXXX")] string recipient_phone,
        [Description("Значення payment з payment_options у quote")] string payment,
        [Description("Пошта, на яку надсилати листи про замовлення")] string? email = null,
        [Description("Коментар до замовлення")] string? comment = null) =>
        shop.CreateDraftAsync(items, delivery, recipient_name, recipient_phone, payment, email, comment, RateLimits.ClientKey(http.HttpContext?.Connection.RemoteIpAddress));

    [McpServerTool(Name = "order_status", Title = "Стан замовлення", ReadOnly = true, OpenWorld = false)]
    [Description("Стан замовлення, оплата й номер посилки. Потрібні і номер замовлення, і телефон отримувача.")]
    public Task<object> OrderStatus(
        [Description("Номер замовлення, наприклад VIP-1A2B3C")] string order_number,
        [Description("Телефон, вказаний у замовленні")] string phone) => shop.OrderStatusAsync(order_number, phone);
}
