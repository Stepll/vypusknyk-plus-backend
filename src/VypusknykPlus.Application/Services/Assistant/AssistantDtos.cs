using System.ComponentModel;
using System.Text.Json.Serialization;

namespace VypusknykPlus.Application.Services.Assistant;

// Unknown fields are refused: a mistyped one would silently lose names or a colour of a real order

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class AssistantItem
{
    [Description("Номер готового товару з catalog. Або product_id, або ribbon")]
    [JsonPropertyName("product_id")]
    public long? ProductId { get; set; }

    [Description("Стрічка з власним написом. Значення беріть з ribbon_options")]
    public AssistantRibbon? Ribbon { get; set; }

    [Description("Кількість штук. Можна не вказувати, якщо є імена: буде по одній на кожне ім'я")]
    public int? Quantity { get; set; }

    [Description("Назва школи чи ліцею, яку друкувати на стрічці")]
    public string? School { get; set; }

    [Description("Імена для друку за класами, вже перевірені через validate_names. Лише для стрічок")]
    public List<AssistantClass>? Classes { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class AssistantClass
{
    [Description("Клас, наприклад 11-А")]
    [JsonPropertyName("class_name")]
    public string? ClassName { get; set; }

    [Description("Прізвища й імена, кожна людина окремо")]
    public List<string>? Names { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class AssistantRibbon
{
    [Description("Основний напис, наприклад «Випускник 2027»")]
    [JsonPropertyName("main_text")]
    public string? MainText { get; set; }

    [Description("Колір стрічки")]
    public string? Color { get; set; }

    [Description("Матеріал. Від нього залежить ціна")]
    public string? Material { get; set; }

    [Description("Тип друку")]
    [JsonPropertyName("print_type")]
    public string? PrintType { get; set; }

    [Description("Колір основного напису")]
    [JsonPropertyName("text_color")]
    public string? TextColor { get; set; }

    [Description("Колір додаткового тексту: школа, клас, ім'я")]
    [JsonPropertyName("extra_text_color")]
    public string? ExtraTextColor { get; set; }

    [Description("Шрифт")]
    public string? Font { get; set; }

    [Description("Емблема")]
    public string? Emblem { get; set; }

    [Description("Побажання до макета")]
    public string? Comment { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class AssistantDelivery
{
    [Description("nova-poshta, ukrposhta або pickup: покупець забирає сам у Вінниці, решта полів не потрібна")]
    public string? Method { get; set; }

    [Description("Місто")]
    public string? City { get; set; }

    [Description("Нова Пошта: назва відділення чи поштомата з find_delivery_point")]
    public string? Branch { get; set; }

    [Description("Нова Пошта: branch_ref з find_delivery_point")]
    [JsonPropertyName("branch_ref")]
    public Guid? BranchRef { get; set; }

    [Description("Нова Пошта: city_ref саме цього відділення з find_delivery_point")]
    [JsonPropertyName("city_ref")]
    public Guid? CityRef { get; set; }

    [Description("Укрпошта: поштовий індекс, 5 цифр")]
    [JsonPropertyName("postal_code")]
    public string? PostalCode { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class AssistantProduct
{
    [Description("Номер товару з products, щоб змінити його. Без номера товар шукається за назвою, а якщо такої назви немає, буде новий")]
    public long? Id { get; set; }

    [Description("Назва, до 200 символів. Для нового товару обов'язкова")]
    public string? Name { get; set; }

    [Description("Ціна за штуку в гривнях. Для нового товару обов'язкова")]
    [JsonPropertyName("price_uah")]
    public decimal? PriceUah { get; set; }

    [Description("Мінімальна кількість у замовленні. Для нового товару без цього поля буде 1")]
    [JsonPropertyName("min_quantity")]
    public int? MinQuantity { get; set; }

    [Description("Назва категорії з product_fields. Для нового товару обов'язкова")]
    public string? Category { get; set; }

    [Description("Назва підкатегорії з product_fields")]
    public string? Subcategory { get; set; }

    [Description("Опис для покупця, до 2000 символів, лише з відомих фактів")]
    public string? Description { get; set; }

    [Description("Колір, за яким товар шукають у фільтрі сайту. Лише з переліку в product_fields")]
    [JsonPropertyName("filter_color")]
    public string? FilterColor { get; set; }

    [Description("Слова для пошуку. Замінюють усі попередні")]
    public List<string>? Tags { get; set; }

    [Description("Позначка «Популярний»")]
    public bool? Popular { get; set; }

    [Description("Позначка «Новинка»")]
    [JsonPropertyName("is_new")]
    public bool? IsNew { get; set; }

    [Description("Артикул: код товару в магазині, у кожного товару свій")]
    public string? Sku { get; set; }

    [Description("Наявність: «В наявності», «Під замовлення» або «Немає в наявності». Для нового товару без цього поля буде «Під замовлення»")]
    public string? Availability { get; set; }

    [Description("Група варіантів: у товарів з однаковим текстом тут покупець на сторінці вибирає напис, колір, матеріал. Вони мають відрізнятися цими характеристиками")]
    [JsonPropertyName("variant_group")]
    public string? VariantGroup { get; set; }

    [Description("Вага однієї штуки з пакуванням у грамах")]
    [JsonPropertyName("weight_g")]
    public int? WeightGrams { get; set; }

    [Description("Довжина пакування однієї штуки в сантиметрах")]
    [JsonPropertyName("package_length_cm")]
    public decimal? PackageLengthCm { get; set; }

    [Description("Ширина пакування однієї штуки в сантиметрах")]
    [JsonPropertyName("package_width_cm")]
    public decimal? PackageWidthCm { get; set; }

    [Description("Висота пакування однієї штуки в сантиметрах")]
    [JsonPropertyName("package_height_cm")]
    public decimal? PackageHeightCm { get; set; }

    [Description("Характеристики. Назви беріть з product_fields. Решта збережених характеристик товару не змінюється")]
    public List<AssistantCharacteristic>? Characteristics { get; set; }

    [Description("Прямі посилання на фото JPG, PNG або WebP. Вони додаються до наявних, повторно те саме не додається")]
    [JsonPropertyName("photo_links")]
    public List<string>? PhotoLinks { get; set; }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public class AssistantCharacteristic
{
    [Description("Назва, наприклад «Матеріал»")]
    public string? Name { get; set; }

    [Description("Значення, наприклад «Атлас»")]
    public string? Value { get; set; }
}
