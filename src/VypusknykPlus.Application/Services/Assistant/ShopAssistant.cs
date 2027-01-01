using System.Globalization;
using FluentValidation;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Orders;
using VypusknykPlus.Application.DTOs.Promotions;
using VypusknykPlus.Application.Entities;
using VypusknykPlus.Application.ValueObjects;

namespace VypusknykPlus.Application.Services.Assistant;

/// <summary>
/// What an AI assistant of a buyer may do: look, count and collect a draft order. It never confirms or pays,
/// and sees no personal data except what the buyer has just told it.
/// </summary>
public class ShopAssistant(
    AppDbContext db, IOrderPricingService pricing, IPromotionService promotions, IAppSettingsService appSettings, IOrderService orders,
    INovaPoshtaService novaPoshta, AttemptLimiter attempts, IValidator<CreateOrderRequest> validator, IOptions<EmailSettings> links,
    IMetricsService metrics)
{
    private string Shop => links.Value.FrontendUrl.TrimEnd('/');

    // ─── Reading ──────────────────────────────────────────────────────────────

    private const string CountedTogether = "Кількість для ціни рахуємо разом по всіх стрічках замовлення з однієї тканини, з різними написами теж. Атлас, сатин і шовк рахуємо окремо";

    public async Task<object> CatalogAsync(string? search, string? category)
    {
        var settings = await SettingsAsync("catalog_enabled", "Каталог тимчасово недоступний");
        var all = await db.Products.OrderBy(p => p.Availability == ProductAvailability.OutOfStock).ThenByDescending(p => p.Popular).ThenBy(p => p.Id)
            .Select(p => new { p.Id, p.Name, Category = p.Category.Name, p.Color, p.Price, p.MinOrder, p.Description, p.Attributes, p.Availability }).ToListAsync();
        var matches = await ProductSearch.FindAsync(db.Products, search);
        var found = all.Where(p => string.IsNullOrWhiteSpace(category) || Has(p.Category, category.Trim()))
            .Where(p => matches is null || matches.ContainsKey(p.Id)).OrderBy(p => matches?[p.Id]).ToList();
        var prices = new RibbonPrices(settings);
        // A long list with every description does not fit into a chat
        var brief = found.Count > 20;

        return new
        {
            categories = all.GroupBy(p => p.Category).Select(g => new { name = g.Key, products = g.Count() }),
            found = found.Count,
            more = brief ? $"Показано {Math.Min(found.Count, 50)} без описів. Уточніть search (колір, тканина, клас, напис), і буде видно опис та характеристики" : null,
            products = found.Take(50).Select(p => new
            {
                product_id = p.Id, name = p.Name, category = p.Category, color = p.Color, price_uah = p.Price, min_quantity = Math.Max(1, p.MinOrder),
                availability = ProductAvailability.Labels.GetValueOrDefault(p.Availability),
                // Names are printed only on ribbons
                price_with_name_uah = RibbonPrices.TakesNames(p.Category, p.Name, p.Attributes) ? prices.Ready(p.Name, p.Price).Select(t => new { from_quantity = t.From, price = t.Named }) : null,
                characteristics = !brief && p.Attributes.Count > 0 ? p.Attributes.ToDictionary(a => a.Name, a => a.Value) : null,
                description = brief ? null : p.Description, url = $"{Shop}/catalog/{p.Id}",
            }),
            terms = Terms(settings),
            bulk_price = CountedTogether,
            custom_ribbons = "Стрічку з власним написом складайте через ribbon_options і quote",
            badges_and_certificates = $"Значки з фото й грамоти покупець складає сам: {Shop}/constructor",
        };
    }

    public async Task<object> RibbonOptionsAsync()
    {
        var settings = await SettingsAsync("constructor_enabled", "Конструктор стрічок тимчасово недоступний");
        var options = await LoadOptionsAsync();
        var prices = new RibbonPrices(settings);
        object Tiers(bool satin, bool raised, bool extra) => prices.Designed(satin, raised, extra, 0)
            .Select(t => new { from_quantity = t.From, without_name = t.Plain, with_name = t.Named });

        return new
        {
            materials = options.Of("material"), colors = options.Of("color"), print_types = options.Of("printType"),
            text_colors = options.Of("textColor"), extra_text_colors = options.Of("extraTextColor"), fonts = options.Of("font"), emblems = options.Of("emblem"),
            forbidden = options.Conflicts.Where(r => !r.IsWarning).Select(Describe),
            not_recommended = options.Conflicts.Where(r => r.IsWarning).Select(Describe),
            only_ready_texts = options.Forced.Select(f => new { when = $"{Label(f.TriggerType)} = {f.TriggerSlug}", field = f.TargetField == "school" ? "school" : "main_text", allowed = f.Values.Select(v => v.Value), reason = f.Message }),
            limits = new
            {
                main_text_length = Number(settings, "ribbon_max_text_length", 30), school_length = Number(settings, "ribbon_max_school_length", 50),
                classes = Number(settings, "ribbon_max_classes", 20), names_per_class = Number(settings, "ribbon_max_names_per_class", 40),
            },
            prices_uah = new
            {
                atlas = Tiers(false, false, false), atlas_with_school_or_class = Tiers(false, false, true), atlas_3d = Tiers(false, true, false), satin = Tiers(true, false, false),
                note = CountedTogether + ". Доплати за окремі кольори й матеріали вказано в extra_uah. Точну суму рахує quote",
            },
            terms = Terms(settings),
        };

        static object Describe(ConstructorIncompatibility r) => new
        {
            when = $"{Label(r.TypeA)} = {r.SlugA}", field = Label(r.TypeB), values = r.Targets.Select(t => t.SlugB), reason = r.Message,
        };
    }

    public async Task<object> CheckNamesAsync(string? list)
    {
        var settings = await appSettings.GetPublicAsync();
        var check = NameList.Parse(list, Number(settings, "ribbon_max_names_per_class", 40), Number(settings, "ribbon_max_classes", 20));
        if (check.Total == 0) throw new ArgumentException("У списку не знайдено імен. Передайте його текстом: одна людина в рядку, клас окремим рядком або колонкою");
        metrics.Count(Metric.NameLists);
        if (check.Problems.Count > 0) metrics.Count(Metric.NameListsWithProblems);
        metrics.Count(Metric.NameProblems, check.Problems.Count);
        return new
        {
            total = check.Total,
            classes = check.Classes.Select(c => new { class_name = c.ClassName, count = c.Names.Count, names = c.Names }),
            problems = Problems(check),
            empty_lines_removed = check.EmptyLinesRemoved,
            next = check.Problems.Count > 0
                ? "Покажіть покупцю зауваження й уточніть, що виправити. Самі імена не змінюйте"
                : "Зауважень немає. Попросіть покупця переглянути список: друкуємо саме так, як написано",
        };
    }

    public async Task<object> FindDeliveryPointAsync(string? city, Guid? settlement, string? branch, CancellationToken ct)
    {
        var cities = await novaPoshta.SearchCitiesAsync(city ?? "", ct);
        if (cities.Count == 0 && settlement is null)
            throw new ArgumentException("Такого міста немає в Новій Пошті. Напишіть назву українською, без області");
        var chosen = settlement?.ToString() ?? cities[0].Ref;
        if (!Guid.TryParse(chosen, out var id)) throw new NovaPoshtaException("Нова Пошта не відповіла. Спробуйте пізніше");
        var points = await novaPoshta.SearchWarehousesAsync(id, branch, ct);
        return new
        {
            city = cities.Find(c => c.Ref == chosen)?.Name,
            branches = points.Take(20).Select(p => new { name = p.Name, branch_ref = p.Ref, city_ref = p.CityRef }),
            more = points.Count > 20 ? "Показано перші 20. Уточніть номер або вулицю в branch" : null,
            other_cities = cities.Where(c => c.Ref != chosen).Take(10).Select(c => new { name = c.Name, settlement_ref = c.Ref }),
            note = points.Count == 0 ? "Відділень не знайдено. Змініть branch або залиште його порожнім" : null,
        };
    }

    public async Task<object> OrderStatusAsync(string? number, string? phone)
    {
        number = OrderCode.Normalize(number);
        var normalized = PhoneNumber.Normalize(phone);
        if (number.Length == 0 || normalized is null) throw new ArgumentException("Потрібні номер замовлення (8 цифр, наприклад 4827-1593) і телефон з нього");
        // Neither numbers for a known phone nor phones for a known number may be guessed
        if (!attempts.TryAdd("order-status", normalized, 15, TimeSpan.FromMinutes(15)) || !attempts.TryAdd("order-status", number, 15, TimeSpan.FromMinutes(15)))
            throw new TooManyRequestsException();

        var order = await db.Orders.AsNoTracking().Include(o => o.OrderStatus).Include(o => o.PaymentMethod).Include(o => o.DeliveryMethod)
            .Include(o => o.Payments).Include(o => o.Waybill)
            .FirstOrDefaultAsync(o => o.OrderNumber == number && o.Recipient.Phone == normalized)
            ?? throw new KeyNotFoundException("Замовлення з таким номером і телефоном не знайдено. Перевірте обидва");

        if (order.OrderStatus.IsDraft)
            return new { number, status = "Чекає підтвердження покупця", next = "Відкрийте посилання, яке дав помічник, перевірте замовлення й підтвердьте його. До цього ми його не виконуємо" };

        var paid = order.Payments.Sum(p => p.Amount);
        var needed = order.OrderStatus.IsFinal ? 0 : Math.Max(0, OrderPayment.Required(order.PaymentMethod.Slug, order.Total) - paid);
        return new
        {
            number, status = Pickup.StatusName(order), placed_on = order.CreatedAt.ToString("yyyy-MM-dd"),
            total_uah = order.Total, paid_uah = paid, left_to_pay_uah = Math.Max(0, order.Total - paid), payment = Pickup.PaymentName(order),
            needed_before_production_uah = needed,
            delivery = order.DeliveryMethod.Name, pickup_place = Pickup.Is(order) ? Pickup.Place(await appSettings.GetPublicAsync()) : null, free_delivery = order.FreeDelivery,
            parcel_number = order.Waybill?.Number ?? order.TrackingNumber, parcel_status = order.Waybill?.Status, parcel_expected = order.Waybill?.EstimatedDelivery,
            production_time = order.OrderStatus.IsFinal ? null : ProductionTime(await appSettings.GetPublicAsync()),
            next = needed > 0 ? $"Виготовлення почнеться після оплати {needed:0.##} грн. Реквізити є на сторінці замовлення: за посиланням від помічника або в особистому кабінеті" : null,
        };
    }

    // ─── Counting and the draft ───────────────────────────────────────────────

    public async Task<object> QuoteAsync(List<AssistantItem>? items)
    {
        var settings = await appSettings.GetPublicAsync();
        var (lines, notes) = await BuildAsync(items, settings);
        var priced = await PriceAsync(lines);
        var original = priced.Sum(p => p.LineTotal);
        var discount = await promotions.CalculateDiscountAsync(original, null, null, lines.Select((l, n) => new CartItemForDiscount
        {
            ProductId = l.ProductId, Qty = l.Qty, UnitPrice = priced[n].LineTotal / l.Qty
        }).ToList());
        var total = discount.FinalTotal;
        var named = lines.Any(OrderPricingService.HasNames);
        var methods = await db.PaymentMethods.Where(m => m.IsEnabled).OrderBy(m => m.Id).ToListAsync();
        var emblems = (await db.RibbonEmblems.Where(e => e.IsActive).OrderBy(e => e.Id).Select(e => new { e.SortOrder, e.Slug }).ToListAsync())
            .GroupBy(e => e.SortOrder).ToDictionary(g => g.Key, g => g.First().Slug);
        var (min, free) = (Number(settings, "min_order_amount", 0), Number(settings, "free_delivery_threshold", 0));
        var pickup = await db.DeliveryMethods.AnyAsync(m => m.Slug == Pickup.Slug && m.IsEnabled);

        return new
        {
            items = lines.Select((l, n) => new
            {
                name = l.Name, quantity = l.Qty, names = NamesIn(l), total_uah = priced[n].LineTotal,
                price_by_quantity = priced[n].Tiers is { Count: > 1 } tiers ? tiers.Select(t => new { from_quantity = t.From, without_name = t.Plain, with_name = t.Named }) : null,
                // The quantity for price_by_quantity: the other ribbons count too
                same_fabric_ribbons_in_order = priced[n].Tiers is { Count: > 1 } ? priced[n].Counted : (int?)null,
                design = l.RibbonCustomization is { } r ? new
                {
                    main_text = r.MainText, color = r.Color, material = r.Material, print_type = r.PrintType,
                    text_color = r.TextColor, extra_text_color = r.ExtraTextColor, font = r.Font,
                    emblem = emblems.GetValueOrDefault(r.EmblemKey), school = Text(r.School),
                } : null,
            }),
            sum_uah = original,
            discount_uah = discount.PromotionDiscount, promotion = discount.AppliedPromotion?.Name,
            total_uah = total,
            below_minimum = total < min ? $"Мінімальна сума замовлення {min} грн" : null,
            delivery = (free > 0 && total >= free ? "Доставка безкоштовна"
                : "Доставку оплачує покупець за тарифом перевізника" + (free > 0 ? $". До безкоштовної доставки не вистачає {free - total:0.##} грн" : ""))
                + (pickup ? ". У Вінниці можна забрати самому, безкоштовно" : ""),
            production_time = ProductionTime(settings),
            payment_options = methods.Where(m => !named || m.Slug != PaymentMethod.CashOnDelivery)
                .Select(m => new { payment = m.Slug, name = m.Name, pay_before_production_uah = OrderPayment.Required(m.Slug, total) }),
            notes = notes.Count > 0 ? notes : null,
        };
    }

    /// <param name="caller">Address of the assistant, to limit how many drafts it makes. Null when unknown.</param>
    public async Task<object> CreateDraftAsync(List<AssistantItem>? items, AssistantDelivery? delivery, string? fullName, string? phone, string? payment,
        string? email, string? comment, string? caller)
    {
        var (request, notes) = await BuildOrderAsync(items, delivery, fullName, phone, payment, email, comment);

        // Vendors of assistants call from a few addresses, so the limit per address is wide and the one per buyer is narrow
        if (!attempts.TryAdd("draft-phone", PhoneNumber.Normalize(phone)!, 10, TimeSpan.FromHours(1))
            || caller is not null && !attempts.TryAdd("draft-address", caller, 100, TimeSpan.FromHours(1)))
            throw new TooManyRequestsException("Забагато чернеток поспіль. Покупець може виправити замовлення на сторінці вже створеної");

        var order = await orders.CreateAsync(null, request, OrderSource.Agent);
        return new
        {
            status = "Чернетку створено. Замовлення ще НЕ прийняте: його має підтвердити сам покупець",
            check_and_confirm_url = $"{Shop}/draft/{order.DraftToken}",
            order_number = order.OrderNumber, total_uah = order.Total, free_delivery = order.FreeDelivery,
            pay_before_production_uah = order.RequiredPrepayment, payment = order.PaymentName,
            next = "Дайте покупцю посилання. На сторінці він перевірить замовлення й натисне «Підтвердити», після цього побачить реквізити для оплати. Там можна змінити імена, школу, кількість, доставку, оплату й напис (один на всю позицію), але не можна додати позицію чи змінити колір, матеріал, шрифт або емблему. Посилання відкриває замовлення без пароля, тому пересилати його стороннім не варто",
            notes = notes.Count > 0 ? notes : null,
        };
    }

    /// <summary>The same request as the checkout page of the site makes, with prices counted now.</summary>
    public async Task<(CreateOrderRequest Request, List<string> Notes)> BuildOrderAsync(List<AssistantItem>? items, AssistantDelivery? delivery, string? fullName,
        string? phone, string? payment, string? email, string? comment)
    {
        var settings = await appSettings.GetPublicAsync();
        var (lines, notes) = await BuildAsync(items, settings);
        var priced = await PriceAsync(lines);
        for (var n = 0; n < lines.Count; n++) lines[n].Price = priced[n].LineTotal / lines[n].Qty;

        var request = new CreateOrderRequest
        {
            Items = lines,
            Delivery = new()
            {
                Method = delivery?.Method?.Trim().ToLowerInvariant() ?? "", City = Text(delivery?.City), Warehouse = Text(delivery?.Branch), PostalCode = Text(delivery?.PostalCode),
                // A waybill needs both codes, one alone means nothing
                CityRef = delivery?.BranchRef is null ? null : delivery.CityRef, WarehouseRef = delivery?.CityRef is null ? null : delivery.BranchRef,
            },
            Recipient = new() { FullName = Text(fullName) ?? "", Phone = Text(phone) ?? "" },
            Payment = payment?.Trim().ToLowerInvariant() ?? "", Email = Text(email), Comment = Text(comment),
        };
        var checkedRequest = await validator.ValidateAsync(request);
        if (!checkedRequest.IsValid) throw new ArgumentException(string.Join(". ", checkedRequest.Errors.Select(e => e.ErrorMessage).Distinct()));
        return (request, notes);
    }

    private async Task<List<PricedItem>> PriceAsync(List<CreateOrderItemRequest> lines)
    {
        var priced = await pricing.PriceAsync(lines);
        for (var n = 0; n < lines.Count; n++)
            if (priced[n].Error is { } error) throw new ArgumentException($"«{lines[n].Name}»: {error}");
        return priced;
    }

    private async Task<(List<CreateOrderItemRequest>, List<string>)> BuildAsync(List<AssistantItem>? items, Dictionary<string, string> settings)
    {
        if (items is null || items.Count == 0) throw new ArgumentException("Додайте хоча б один товар");
        if (items.Count > BuyerData.MaxItems) throw new ArgumentException($"В одному замовленні може бути до {BuyerData.MaxItems} позицій");
        if (items.Any(i => i is null || i.ProductId is null == i.Ribbon is null)) throw new ArgumentException("У кожній позиції вкажіть або product_id, або ribbon");

        var notes = new List<string>();
        var ids = items.Where(i => i.ProductId is not null).Select(i => i.ProductId!.Value).Distinct().ToList();
        if (ids.Count > 0) Enabled(settings, "catalog_enabled", "Каталог тимчасово недоступний");
        if (ids.Count < items.Count) Enabled(settings, "constructor_enabled", "Конструктор стрічок тимчасово недоступний");
        var products = await db.Products.Where(p => ids.Contains(p.Id))
            .Select(p => new { p.Id, p.Name, p.MinOrder, Category = p.Category.Name, p.Attributes, p.Availability }).ToDictionaryAsync(p => p.Id);
        var options = ids.Count < items.Count ? await LoadOptionsAsync() : null;

        var lines = new List<CreateOrderItemRequest>();
        foreach (var item in items)
        {
            var line = new CreateOrderItemRequest();
            var minimum = 1;
            if (item.ProductId is { } id)
            {
                if (!products.TryGetValue(id, out var product)) throw new ArgumentException($"Товару {id} немає. Візьміть product_id з catalog");
                if (product.Availability == ProductAvailability.OutOfStock) throw new ArgumentException($"«{product.Name}» зараз немає в наявності. Запропонуйте інший товар із catalog");
                if (!RibbonPrices.TakesNames(product.Category, product.Name, product.Attributes) && (item.Classes?.Any(c => c?.Names?.Count > 0) == true || !string.IsNullOrWhiteSpace(item.School)))
                    throw new ArgumentException($"«{product.Name}»: імена й школу друкуємо лише на стрічках із написом");
                (line.ProductId, line.Name, minimum) = (checked((int)id), product.Name, Math.Max(1, product.MinOrder));
            }
            else
            {
                line.RibbonCustomization = options!.Design(item.Ribbon!, Text(item.School), notes);
                Length(line.RibbonCustomization.MainText, Number(settings, "ribbon_max_text_length", 30), "Основний напис");
                line.Name = $"Стрічка: {line.RibbonCustomization.DesignName}";
            }

            var school = Text(item.School) ?? "";
            Length(school, Number(settings, "ribbon_max_school_length", 50), "Назва школи");
            var check = NameList.Check((item.Classes ?? []).Where(c => c is not null).Select(c => new ClassNames(c.ClassName ?? "", c.Names ?? [])),
                Number(settings, "ribbon_max_names_per_class", 40), Number(settings, "ribbon_max_classes", 20));
            if (check.Problems.Find(p => p.Name is null) is { } over) throw new ArgumentException($"«{line.Name}»: {over.ClassName} {over.Problem}");
            notes.AddRange(check.Problems.Select(p => $"{p.ClassName} {p.Name}: {p.Problem}{(p.Suggestion is null ? "" : $" ({p.Suggestion})")}".Trim()));

            // A class without names is printed too
            var groups = check.Classes.Concat((item.Classes ?? []).Where(c => c is not null && !string.IsNullOrWhiteSpace(c.ClassName) && !(c.Names ?? []).Any(n => !string.IsNullOrWhiteSpace(n)))
                .Select(c => new ClassNames(c.ClassName!.Trim(), []))).ToList();
            if (groups.Count > 0 || school.Length > 0 && line.ProductId is not null)
                line.NamesData = new NamesData { School = school, Groups = groups.Select(g => new ClassGroup { ClassName = g.ClassName, Names = string.Join('\n', g.Names) }).ToList() };

            if (item.Quantity is null && check.Total == 0) throw new ArgumentException($"«{line.Name}»: вкажіть кількість");
            line.Qty = item.Quantity ?? check.Total;
            if (line.Qty is < 1 or > 100_000) throw new ArgumentException($"«{line.Name}»: некоректна кількість");
            if (line.Qty < check.Total) throw new ArgumentException($"«{line.Name}»: імен {check.Total}, а кількість {line.Qty}. Потрібно не менше, ніж імен");
            if (line.Qty > check.Total && check.Total > 0) notes.Add($"«{line.Name}»: {line.Qty - check.Total} шт. будуть без імені");
            if (line.Qty < minimum) throw new ArgumentException($"«{line.Name}»: мінімальне замовлення {minimum} шт.");
            if (BuyerData.TooLong(line) is { } problem) throw new ArgumentException($"«{line.Name}»: {problem}");
            lines.Add(line);
        }
        return (lines, notes);
    }

    private async Task<RibbonChoices> LoadOptionsAsync()
    {
        var result = new RibbonChoices
        {
            Conflicts = await db.ConstructorIncompatibilities.AsNoTracking().Include(r => r.Targets).OrderBy(r => r.Id).ToListAsync(),
            Forced = await db.ConstructorForcedTexts.AsNoTracking().Include(r => r.Values).OrderBy(r => r.Id).ToListAsync(),
        };
        result.Add("material", (await db.RibbonMaterials.Where(o => o.IsActive).OrderBy(o => o.SortOrder).ToListAsync()).Select(o => new RibbonChoice(o.Slug, o.Name, o.PriceModifier)));
        result.Add("color", (await db.RibbonColors.Where(o => o.IsActive).OrderBy(o => o.SortOrder).ToListAsync()).Select(o => new RibbonChoice(o.Slug, o.Name, o.PriceModifier)));
        // Extra charges of these are not in the price, so they are not shown either
        result.Add("printType", (await db.RibbonPrintTypes.Where(o => o.IsActive).OrderBy(o => o.SortOrder).ToListAsync()).Select(o => new RibbonChoice(o.Slug, o.Name)));
        var printColors = await db.RibbonPrintColors.Where(o => o.IsActive).OrderBy(o => o.SortOrder).ToListAsync();
        result.Add("textColor", printColors.Where(o => o.IsForMainText).Select(o => new RibbonChoice(o.Slug, o.Name)));
        result.Add("extraTextColor", printColors.Where(o => o.IsForExtraText).Select(o => new RibbonChoice(o.Slug, o.Name)));
        result.Add("font", (await db.RibbonFonts.Where(o => o.IsActive).OrderBy(o => o.SortOrder).ToListAsync()).Select(o => new RibbonChoice(o.Slug, o.Name)));
        result.Add("emblem", (await db.RibbonEmblems.Where(o => o.IsActive).OrderBy(o => o.Position).ThenBy(o => o.Id).ToListAsync()).Select(o => new RibbonChoice(o.Slug, o.Name, Key: o.SortOrder)));
        return result;
    }

    // ─── Small things ─────────────────────────────────────────────────────────

    private async Task<Dictionary<string, string>> SettingsAsync(string switchKey, string closed)
    {
        var settings = await appSettings.GetPublicAsync();
        Enabled(settings, switchKey, closed);
        return settings;
    }

    private static void Enabled(Dictionary<string, string> settings, string key, string closed)
    {
        if (settings.GetValueOrDefault(key) == "false") throw new ArgumentException(closed);
    }

    private static object Terms(Dictionary<string, string> settings) => new
    {
        min_order_uah = Number(settings, "min_order_amount", 0), free_delivery_from_uah = Number(settings, "free_delivery_threshold", 0),
        production_time = ProductionTime(settings), phone = settings.GetValueOrDefault("contact_phone"), working_hours = settings.GetValueOrDefault("working_hours"),
    };

    /// <summary>A bare number was read as calendar days, which promises the order too early.</summary>
    private static string ProductionTime(Dictionary<string, string> settings) =>
        $"{CustomerNotifier.ProductionDays(settings)} робочих днів після підтвердження й оплати, далі доставка. Іменні стрічки з передоплатою робимо першими";

    private static object Problems(NameCheck check) =>
        check.Problems.Select(p => new { class_name = p.ClassName, name = p.Name, problem = p.Problem, suggestion = p.Suggestion });

    private static int NamesIn(CreateOrderItemRequest line) =>
        line.NamesData?.Groups.Sum(g => g.Names.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length) ?? 0;

    private static void Length(string text, int max, string what)
    {
        if (text.Length > max) throw new ArgumentException($"{what}: {text.Length} символів, можна до {max}");
    }

    internal static string Label(string type) => type switch
    {
        "printType" => "print_type", "textColor" => "text_color", "extraTextColor" => "extra_text_color", _ => type,
    };

    private static bool Has(string? text, string part) => text?.Contains(part, StringComparison.OrdinalIgnoreCase) == true;
    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    private static int Number(Dictionary<string, string> settings, string key, int otherwise) =>
        decimal.TryParse(settings.GetValueOrDefault(key), NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? (int)n : otherwise;
}
