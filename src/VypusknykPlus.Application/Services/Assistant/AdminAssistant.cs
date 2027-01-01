using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using VypusknykPlus.Application.Data;
using VypusknykPlus.Application.DTOs.Admin;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Services.Assistant;

/// <summary>What the AI assistant of an admin may do. Rights are checked before a tool is even shown, see AdminTools.</summary>
public class AdminAssistant(AppDbContext db, IAdminService admin, IWarehouseService warehouse, IAppSettingsService appSettings, ICurrentAdminProvider current, IOptions<EmailSettings> links)
{
    private string Link(long orderId) => $"{links.Value.AdminPanelUrl.TrimEnd('/')}/orders/{orderId}";

    public async Task<object> OrdersAsync(DateOnly? from, DateOnly? to, string? status, bool awaitingPayment, string? search, int limit)
    {
        var query = db.Orders.AsNoTracking();
        if (from is { } start) { var since = KyivTime.StartOf(start); query = query.Where(o => o.CreatedAt >= since); }
        if (to is { } end) { var until = KyivTime.StartOf(end.AddDays(1)); query = query.Where(o => o.CreatedAt < until); }
        if (string.IsNullOrWhiteSpace(status)) query = query.Confirmed(db);
        else
        {
            var found = await StatusAsync(status);
            query = query.Where(o => o.StatusId == found.Id);
        }
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = OrderCode.Normalize(search).ToLower();
            var digits = new string(text.Where(char.IsDigit).ToArray());
            var phone = digits.Length >= 7 ? digits[^Math.Min(9, digits.Length)..] : null;
            query = query.Where(o => o.OrderNumber.ToLower().Contains(text) || o.Recipient.FullName.ToLower().Contains(text)
                || o.Delivery.City != null && o.Delivery.City.ToLower().Contains(text) || phone != null && o.Recipient.Phone != null && o.Recipient.Phone.Contains(phone));
        }

        var all = (await query.OrderByDescending(o => o.CreatedAt).ThenByDescending(o => o.Id).Select(o => new
        {
            o.Id, o.OrderNumber, o.CreatedAt, Status = o.OrderStatus.Name, o.OrderStatus.IsFinal, Customer = o.Recipient.FullName, o.Delivery.City, o.Total,
            Paid = o.Payments.Sum(p => p.Amount), Payment = o.PaymentMethod.Slug, o.Source, Items = o.Items.OrderBy(i => i.Id).Select(i => new { i.Name, i.Quantity }).ToList(),
        }).ToListAsync())
            .Select(o => (Order: o, Wait: o.IsFinal ? 0 : Math.Max(0, OrderPayment.Required(o.Payment, o.Total) - o.Paid)))
            .Where(o => !awaitingPayment || o.Wait > 0).ToList();

        return new
        {
            today = KyivTime.Today, found = all.Count, total_uah = all.Sum(o => o.Order.Total), paid_uah = all.Sum(o => o.Order.Paid),
            by_status = all.GroupBy(o => o.Order.Status).Select(g => new { status = g.Key, orders = g.Count(), total_uah = g.Sum(o => o.Order.Total) }),
            orders = all.Take(Math.Clamp(limit, 1, 100)).Select(o => new
            {
                number = o.Order.OrderNumber, created = Time(o.Order.CreatedAt), status = o.Order.Status, customer = o.Order.Customer, city = o.Order.City,
                total_uah = o.Order.Total, paid_uah = o.Order.Paid, waiting_for_prepayment_uah = o.Wait > 0 ? o.Wait : (decimal?)null,
                items = o.Order.Items.Select(i => $"{i.Name}, {i.Quantity} шт."), source = o.Order.Source, url = Link(o.Order.Id),
            }),
            more = all.Count > limit ? "Показано не всі. Звузьте умови або збільште limit (до 100)" : null,
        };
    }

    public async Task<object> OrderAsync(string? number)
    {
        var o = await LoadAsync(number);
        return new
        {
            number = o.OrderNumber, url = Link(o.Id), created = Time(o.CreatedAt), status = o.Status, source = o.Source,
            draft = o.IsDraft ? "Чернетка від AI-помічника, покупець ще не підтвердив" : null,
            customer = new { name = o.Recipient.FullName, phone = o.Recipient.Phone, email = o.Email },
            delivery = new
            {
                method = o.Delivery.MethodName, city = o.Delivery.City, branch = o.Delivery.Warehouse, postal_code = o.Delivery.PostalCode, paid_by_shop = o.FreeDelivery,
                parcel_number = o.Waybill?.Number ?? o.TrackingNumber, parcel_status = o.Waybill?.Status,
            },
            items = o.Items.Select(i => new { name = i.Name, quantity = i.Quantity, price_uah = i.Price, names = Lists(i).Sum(c => c.Names.Count), design = Design(i) }),
            discount_uah = o.PromotionDiscount + o.PromoCodeDiscount, total_uah = o.Total, payment = o.PaymentMethodName,
            needed_before_production_uah = o.RequiredPrepayment, paid_uah = o.PaidAmount,
            payments = o.Payments.Select(p => new { amount_uah = p.Amount, date = p.PaidOn, note = p.Note }),
            buyer_comment = o.Comment,
            letters_sent = o.CustomerEmails.Select(e => new { kind = e.Kind, sent = Time(e.SentAt) }),
        };
    }

    /// <summary>Names exactly as they are in the order: they are only checked, never corrected here.</summary>
    public async Task<object> NamesAsync(List<string>? numbers)
    {
        if (numbers is null || numbers.Count == 0) throw new ArgumentException("Вкажіть номери замовлень");
        if (numbers.Count > 20) throw new ArgumentException("За один раз можна до 20 замовлень");
        var settings = await appSettings.GetPublicAsync();
        int Limit(string key, int otherwise) => int.TryParse(settings.GetValueOrDefault(key), out var n) ? n : otherwise;

        var orders = new List<object>();
        foreach (var number in numbers.Distinct())
        {
            var o = await LoadAsync(number);
            orders.Add(new
            {
                number = o.OrderNumber, status = o.Status, draft = o.IsDraft ? "Ще не підтверджено покупцем, не друкувати" : null, buyer_comment = o.Comment,
                items = o.Items.Select(i =>
                {
                    var lists = Lists(i);
                    var check = NameList.Check(lists, Limit("ribbon_max_names_per_class", 40), Limit("ribbon_max_classes", 20));
                    return new
                    {
                        item = i.Name, quantity = i.Quantity, without_name = Math.Max(0, i.Quantity - check.Total), design = Design(i),
                        classes = lists.Select(c => new { class_name = c.ClassName, count = c.Names.Count, names = c.Names }),
                        check_before_print = check.Problems.Count > 0 ? check.Problems.Select(p => new
                        {
                            class_name = p.ClassName, name = p.Name, suggestion = p.Suggestion,
                            // This list is not changed, unlike the one the buyer's assistant gets
                            problem = p.Suggestion is null ? p.Problem : "Латинські літери серед українських",
                        }) : null,
                    };
                }).ToList(),
            });
        }
        return new { orders };
    }

    public async Task<object> ChangeStatusAsync(string? number, string? status, bool confirmed)
    {
        var o = await LoadAsync(number);
        var target = await StatusAsync(status);
        if (o.IsDraft) throw new ArgumentException("Це чернетка від AI-помічника. Її підтверджує покупець за посиланням або ви в адмінці");
        if (target.IsDraft) throw new ArgumentException("Підтверджене замовлення не можна повернути в чернетки");
        if (o.Status == target.Name) throw new ArgumentException($"Замовлення {o.OrderNumber} вже має статус «{target.Name}»");

        var hasParcel = o.Waybill is not null || o.TrackingNumber is not null;
        var shipping = target.Name == CustomerNotifier.ShippedStatus;
        var debt = target.IsFinal ? 0 : o.RequiredPrepayment - o.PaidAmount;
        var warnings = new List<string>();
        if (debt > 0) warnings.Add($"Передоплату отримано не всю: не вистачає {debt:0.##} грн");
        if (shipping && o.Delivery.Method == Pickup.Slug) warnings.Add("Самовивіз: покупцю напишемо, що замовлення готове і його можна забирати");
        else if (shipping && !hasParcel) warnings.Add("Немає накладної або номера посилки. Зазвичай статус змінюється сам, коли їх додають в адмінці");
        var change = $"{o.OrderNumber}, {o.Recipient.FullName}: «{o.Status}» → «{target.Name}»";
        if (!confirmed)
            return new
            {
                done = false, change, warnings = warnings.Count > 0 ? warnings : null,
                letter = CustomerNotifier.WritesAbout(target.Name) && !string.IsNullOrEmpty(o.Email) ? "Покупець може отримати лист про цю зміну, скасувати його не можна" : null,
                next = "Нічого не змінено. Покажіть це користувачу і після його згоди викличте ще раз з confirmed = true",
            };

        await admin.UpdateOrderStatusAsync(o.Id, target.Name, current.GetCurrent().AdminName);
        return new { done = true, change, url = Link(o.Id) };
    }

    public async Task<object> StockAsync(string? search, bool onlyLow)
    {
        var words = (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = (await warehouse.GetProductsAsync(new WarehouseProductsQuery { Page = 1, PageSize = 1000 })).Items
            .Where(p => words.All(w => $"{p.CategoryName} {p.SubcategoryName} {p.Name}".Contains(w, StringComparison.OrdinalIgnoreCase)))
            .Where(p => !onlyLow || p.Status != "in_stock").ToList();
        var products = new List<object>();
        foreach (var p in found.Take(100))
        {
            // Colours and materials only for a narrow search: each product is a separate query
            var variants = found.Count <= 10 ? (await warehouse.GetProductDetailAsync(p.Id))?.Variants : null;
            products.Add(new
            {
                name = p.Name, category = $"{p.CategoryName} / {p.SubcategoryName}", in_stock = p.TotalStock,
                state = p.Status switch { "out_of_stock" => "немає", "low_stock" => "закінчується", _ => "є" },
                variants = variants?.Select(v => new { color = Text(v.Color), material = Text(v.Material), in_stock = v.CurrentStock }),
            });
        }
        return new { found = found.Count, products, more = found.Count > 10 ? "Кольори й матеріали видно, коли знайдено до 10 товарів: уточніть search" : null };
    }

    private async Task<AdminOrderResponse> LoadAsync(string? number)
    {
        number = OrderCode.Normalize(number);
        var id = await db.Orders.Where(o => o.OrderNumber == number).Select(o => (long?)o.Id).FirstOrDefaultAsync()
            ?? throw new KeyNotFoundException($"Замовлення «{number}» не знайдено. Номер має вигляд 4827-1593, знайти його можна через orders");
        return (await admin.GetOrderAsync(id))!;
    }

    private async Task<OrderStatus> StatusAsync(string? name)
    {
        var all = await db.OrderStatuses.AsNoTracking().OrderBy(s => s.SortOrder).ToListAsync();
        return all.Find(s => s.Name.Equals(name?.Trim(), StringComparison.OrdinalIgnoreCase))
            ?? throw new ArgumentException($"Немає статусу «{name}». Є: {string.Join(", ", all.Select(s => s.Name))}");
    }

    private static List<ClassNames> Lists(AdminOrderItemResponse i)
    {
        if (i.NamesData is { } n)
            return n.Groups.Select(g => new ClassNames(g.ClassName, g.Names.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).ToList())).ToList();
        var names = i.BadgeCustomization?.Names ?? i.CertificateCustomization?.Names ?? [];
        return names.Count > 0 ? [new("", names)] : [];
    }

    private static object? Design(AdminOrderItemResponse i) => i switch
    {
        { RibbonCustomization: { } r } => new
        {
            main_text = r.MainText, school = Text(r.School), color = r.Color, material = r.Material, print_type = r.PrintType, text_color = r.TextColor,
            extra_text_color = r.ExtraTextColor, font = r.Font, emblem_number = r.EmblemKey, comment = Text(r.Comment),
        },
        // The photo itself may be megabytes of text
        { BadgeCustomization: { } b } => new { size = b.SizeLabel, top_text = Text(b.TopText), bottom_text = Text(b.BottomText), comment = Text(b.Comment) },
        { CertificateCustomization: { } c } => new { template = c.TemplateName, paper = c.PaperTypeName, title = c.Title, body = c.BodyText, organization = c.Organization, year = c.Year, comment = Text(c.Comment) },
        { NamesData.School: { Length: > 0 } school } => new { school },
        _ => null,
    };

    private static string Time(DateTime utc) => KyivTime.From(utc).ToString("yyyy-MM-dd HH:mm");
    private static string? Text(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;
}
