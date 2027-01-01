using Microsoft.EntityFrameworkCore;
using VypusknykPlus.Application.Entities;

namespace VypusknykPlus.Application.Data;

public static class AppSettingSeeder
{
    private const string RibbonsTogether = "Рахуємо разом усі стрічки замовлення з однієї тканини";

    public static async Task SeedAsync(AppDbContext db)
    {
        if (await db.AppSettings.AnyAsync()) return;

        var now = DateTime.UtcNow;

        var settings = new List<AppSetting>
        {
            // orders
            new() { Key = "min_order_amount",        Value = "0",     Type = "number",  Group = "orders",      Label = "Мінімальна сума замовлення",           Description = "У гривнях, 0 = без мінімальної суми", UpdatedAt = now },
            new() { Key = "free_delivery_threshold", Value = "1500",  Type = "number",  Group = "orders",      Label = "Безкоштовна доставка від",             Description = "Сума замовлення від якої доставка безкоштовна", UpdatedAt = now },
            new() { Key = "production_days_from",    Value = "1",     Type = "number",  Group = "orders",      Label = "Термін виготовлення, від",              Description = "Робочих днів, коли роботи мало", UpdatedAt = now },
            new() { Key = "production_days",         Value = "5",     Type = "number",  Group = "orders",      Label = "Термін виготовлення, до",               Description = "Робочих днів, коли роботи багато. На сайті буде «від–до», наприклад 1–5", UpdatedAt = now },
            new() { Key = "production_days_peak",    Value = "5",     Type = "number",  Group = "orders",      Label = "Термін виготовлення в сезон",           Description = "Робочих днів. Показується замість «від–до», коли ввімкнено режим сезонного навантаження", UpdatedAt = now },
            new() { Key = "pickup_place",            Value = "",      Type = "string",  Group = "orders",      Label = "Самовивіз: адреса й години",            Description = "Вулиця, будинок, дні й години. Бачить лише покупець, який замовив із самовивозом. Поки порожньо, пишемо «адресу й час повідомить менеджер»", UpdatedAt = now },

            // prices
            new() { Key = "price_ribbon", Value = "60", Type = "number", Group = "prices", Label = "Атласна стрічка", Description = "Друк фольгою чи плівкою, без імені", UpdatedAt = now },
            new() { Key = "price_ribbon_3d", Value = "65", Type = "number", Group = "prices", Label = "Атласна з обʼємним написом", Description = "Без імені", UpdatedAt = now },
            new() { Key = "price_ribbon_extra_text", Value = "20", Type = "number", Group = "prices", Label = "Школа або клас на атласній стрічці", Description = "Доплата, якщо немає імен", UpdatedAt = now },
            new() { Key = "price_ribbon_named", Value = "100", Type = "number", Group = "prices", Label = "Іменна атласна", UpdatedAt = now },
            new() { Key = "price_ribbon_named_bulk", Value = "80", Type = "number", Group = "prices", Label = "Іменна атласна, гуртом", UpdatedAt = now },
            new() { Key = "price_ribbon_named_bulk_from", Value = "20", Type = "number", Group = "prices", Label = "Іменна атласна: гуртова ціна від, шт", Description = RibbonsTogether, UpdatedAt = now },
            new() { Key = "price_satin", Value = "90", Type = "number", Group = "prices", Label = "Сатинова стрічка", Description = "Без імені", UpdatedAt = now },
            new() { Key = "price_satin_bulk", Value = "70", Type = "number", Group = "prices", Label = "Сатинова стрічка, гуртом", UpdatedAt = now },
            new() { Key = "price_satin_bulk_from", Value = "20", Type = "number", Group = "prices", Label = "Сатинова: гуртова ціна від, шт", Description = RibbonsTogether, UpdatedAt = now },
            new() { Key = "price_satin_named", Value = "175", Type = "number", Group = "prices", Label = "Іменна сатинова", UpdatedAt = now },
            new() { Key = "price_satin_named_bulk", Value = "125", Type = "number", Group = "prices", Label = "Іменна сатинова, гуртом", UpdatedAt = now },
            new() { Key = "price_satin_named_bulk_from", Value = "10", Type = "number", Group = "prices", Label = "Іменна сатинова: гуртова ціна від, шт", Description = RibbonsTogether, UpdatedAt = now },

            // payment: test account, UA00 is never a real one
            new() { Key = "payment_recipient", Value = "ТЕСТОВИЙ ОТРИМУВАЧ",                Type = "string", Group = "payment", Label = "Отримувач",      UpdatedAt = now },
            new() { Key = "payment_iban",      Value = "UA000000000000000000000000000",      Type = "string", Group = "payment", Label = "IBAN",           Description = "Поки IBAN починається з UA00, покупець бачить попередження, що реквізити тестові", UpdatedAt = now },
            new() { Key = "payment_tax_id",    Value = "0000000000",                         Type = "string", Group = "payment", Label = "ЄДРПОУ / ІПН",  UpdatedAt = now },
            new() { Key = "payment_bank",      Value = "Тестовий банк",                      Type = "string", Group = "payment", Label = "Банк",           UpdatedAt = now },

            // store
            new() { Key = "catalog_enabled",             Value = "true",                                            Type = "boolean", Group = "store", Label = "Каталог увімкнено",                   UpdatedAt = now },
            new() { Key = "constructor_enabled",         Value = "true",                                            Type = "boolean", Group = "store", Label = "Конструктор увімкнено",               UpdatedAt = now },
            new() { Key = "online_payment_enabled",      Value = "false",                                           Type = "boolean", Group = "store", Label = "Онлайн-оплата увімкнена",             UpdatedAt = now },
            new() { Key = "peak_season_mode",            Value = "false",                                           Type = "boolean", Group = "store", Label = "Режим сезонного навантаження",        UpdatedAt = now },
            new() { Key = "peak_season_banner_text",     Value = "Зараз підвищений попит. Терміни виготовлення збільшені.", Type = "string", Group = "store", Label = "Текст банера сезонного навантаження", UpdatedAt = now },
            new() { Key = "maintenance_mode",            Value = "false",                                           Type = "boolean", Group = "store", Label = "Технічні роботи",                     UpdatedAt = now },
            new() { Key = "maintenance_text",            Value = "Сайт тимчасово недоступний. Спробуйте пізніше.", Type = "string",  Group = "store", Label = "Текст сторінки технічних робіт",      UpdatedAt = now },

            // ribbon
            new() { Key = "ribbon_max_text_length",      Value = "30", Type = "number", Group = "ribbon", Label = "Макс. символів основного тексту",     UpdatedAt = now },
            new() { Key = "ribbon_max_school_length",    Value = "50", Type = "number", Group = "ribbon", Label = "Макс. символів назви школи",           UpdatedAt = now },
            new() { Key = "ribbon_max_classes",          Value = "20", Type = "number", Group = "ribbon", Label = "Макс. кількість класів в замовленні",  UpdatedAt = now },
            new() { Key = "ribbon_max_names_per_class",  Value = "40", Type = "number", Group = "ribbon", Label = "Макс. імен в одному класі",            UpdatedAt = now },

            // badge
            new() { Key = "badge_max_top_text_length",    Value = "25", Type = "number", Group = "badge", Label = "Макс. символів верхнього тексту",  UpdatedAt = now },
            new() { Key = "badge_max_bottom_text_length", Value = "25", Type = "number", Group = "badge", Label = "Макс. символів нижнього тексту",   UpdatedAt = now },

            // certificate
            new() { Key = "certificate_max_title_length", Value = "80",  Type = "number", Group = "certificate", Label = "Макс. символів заголовку",        UpdatedAt = now },
            new() { Key = "certificate_max_body_length",  Value = "300", Type = "number", Group = "certificate", Label = "Макс. символів основного тексту", UpdatedAt = now },

            // contacts
            new() { Key = "contact_phone",    Value = "+380 (67) 671-45-10",                  Type = "string", Group = "contacts", Label = "Телефон",          UpdatedAt = now },
            new() { Key = "contact_email",    Value = "vypusk.org@gmail.com",                 Type = "string", Group = "contacts", Label = "Email",             UpdatedAt = now },
            new() { Key = "working_hours",    Value = "Пн–Пт, 9:00–18:00",                   Type = "string", Group = "contacts", Label = "Робочі години",     UpdatedAt = now },
            new() { Key = "social_instagram", Value = "https://www.instagram.com/vypusk_org/", Type = "string", Group = "contacts", Label = "Instagram URL",    UpdatedAt = now },
            new() { Key = "social_viber",     Value = "+380676714510",                         Type = "string", Group = "contacts", Label = "Viber номер",      UpdatedAt = now },
            new() { Key = "social_telegram",  Value = "+380676714510",                         Type = "string", Group = "contacts", Label = "Telegram",         UpdatedAt = now },
        };

        db.AppSettings.AddRange(settings);
        await db.SaveChangesAsync();
    }
}
