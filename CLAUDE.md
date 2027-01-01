# Випускник+ (VypusknykPlus) Backend

## Опис проекту

E-commerce платформа для замовлення персоналізованих випускних стрічок, медалей, грамот та аксесуарів для українських шкіл.

## Технології

- **.NET 8.0**, ASP.NET Core Web API, C#
- **PostgreSQL** + Entity Framework Core 8 (Npgsql)
- **JWT Bearer** автентифікація (BCrypt для хешування паролів)
- **MinIO** — S3-compatible object storage для фото продуктів
- **Serilog** — логування (Console + File)
- **FluentValidation** — валідація DTO через ActionFilter
- **Swagger/OpenAPI** для документації

## Структура проекту

```
src/
├── VypusknykPlus.Api/
│   ├── Controllers/
│   │   ├── AuthController.cs
│   │   ├── ProductsController.cs
│   │   ├── OrdersController.cs
│   │   ├── DesignsController.cs
│   │   ├── CartController.cs
│   │   ├── AdminAuthController.cs
│   │   ├── AdminUsersController.cs
│   │   ├── AdminOrdersController.cs
│   │   ├── AdminProductsController.cs
│   │   ├── AdminDesignsController.cs
│   │   ├── AdminCorelController.cs       # файли CorelDRAW і шаблони з них
│   │   ├── AdminAdminsController.cs
│   │   ├── AdminWarehouseController.cs   # GET stats/categories/subcategories/products, POST transactions/products
│   │   ├── AdminDeliveriesController.cs  # GET/POST deliveries, receive item, receive-all (→204)
│   │   ├── AdminSuppliersController.cs   # CRUD постачальників
│   │   ├── AdminAuditLogsController.cs   # GET /api/v1/admin/audit-logs (?entityTypes[], entityId, adminId, action, from, to, page, pageSize)
│   │   ├── AdminRibbonPrintTypesController.cs  # CRUD /admin/ribbon-print-types
│   │   ├── AdminRibbonEmblemsController.cs     # CRUD /admin/ribbon-emblems + POST svg/left, POST svg/right
│   │   ├── AdminConstructorRulesController.cs  # CRUD /admin/constructor-rules/incompatibilities + /forced-texts
│   │   ├── BadgeDesignsController.cs           # [Authorize] /api/v1/badge-designs — user CRUD
│   │   ├── AdminBadgeDesignsController.cs      # [Authorize(Roles="Admin")] /api/v1/admin/badge-designs — list, get, delete, GET by-user/{userId}
│   │   ├── RibbonPrintTypesController.cs       # Public GET /api/v1/ribbon-print-types
│   │   ├── RibbonEmblemsController.cs          # Public GET /api/v1/ribbon-emblems
│   │   └── ConstructorRulesController.cs       # Public GET /api/v1/constructor/rules
│   ├── Infrastructure/
│   │   └── CurrentAdminProvider.cs  # ICurrentAdminProvider impl — читає adminId/adminName з IHttpContextAccessor claims
│   │                                 # Super Admin: sub=0, name з env; DB admin: sub=adminId, name=FullName
│   ├── Middleware/
│   │   ├── ExceptionHandlingMiddleware.cs  # ArgumentException→400, KeyNotFound→404, else→500
│   │   └── MaintenanceMiddleware.cs        # Якщо maintenance_mode=true → 503 + JSON для не-адмін шляхів
│   │                                        # Пропускає: /api/v1/admin/*, /api/v1/settings, /hubs/*, /healthz
│   └── Program.cs  # AddHttpContextAccessor, AddScoped<ICurrentAdminProvider>, AddScoped<AuditInterceptor>
│                    # + AddScoped<IAppSettingsService, AppSettingsService> + AppSettingSeeder + MaintenanceMiddleware
│                    # AddDbContext factory pattern: (sp, options) => options.UseNpgsql(...).AddInterceptors(sp.GetRequiredService<AuditInterceptor>())
│
└── VypusknykPlus.Application/
    ├── Entities/
    │   ├── BaseEntity.cs          # Id (long), CreatedAt, UpdatedAt, IsDeleted
    │   ├── AuditLog.cs            # NOT BaseEntity; AdminId (long?, nullable, no FK), AdminName (string),
    │   │                          # EntityType (string), EntityId (long), Action (string),
    │   │                          # ChangesJson (string?), CreatedAt (DateTime UTC)
    │   ├── User.cs                # + IsEmailVerified, IsNameVerified, IsPhoneVerified (bool)
    │   │                          # + GoogleId (string?, nullable) — встановлюється при Google OAuth
    │   ├── EmailVerificationToken.cs  # Token (string), ExpiresAt, IsUsed, UserId FK; IsValid computed
    │   ├── Admin.cs               # LastLoginAt?, RoleId? FK → Role
    │   ├── Role.cs                # Name, Color, Pages (text[]), IsSuperAdmin; soft delete
    │   ├── Product.cs             # CategoryId FK → ProductCategory, SubcategoryId? FK → ProductSubcategory
    │   ├── ProductCategory.cs     # Id, Name, Order; seed: Стрічки(1)/Медалі(2)/Грамоти(3)/Аксесуари(4), решту додає MoreProductCategories
    │   ├── ProductSubcategory.cs  # Id, CategoryId, Name, Order; ValueGeneratedOnAdd()
    │   ├── ProductImage.cs
    │   ├── Order.cs
    │   ├── OrderItem.cs           # NamesData (JSONB), RibbonCustomization (JSONB)
    │   ├── SavedDesign.cs
    │   ├── SavedBadgeDesign.cs     # DesignName, SavedAt, StateJson (TEXT), UserId FK → User
    │   ├── CartItem.cs
    │   ├── StockCategory.cs       # Id, Name, Order
    │   ├── StockSubcategory.cs    # Id, CategoryId, Name, Order
    │   ├── StockProduct.cs        # SubcategoryId, Name, HasColor, HasMaterial
    │   ├── StockVariant.cs        # ProductId, Material, Color; унікальний індекс (ProductId, Material, Color)
    │   ├── StockTransaction.cs    # VariantId, DeliveryItemId?, OrderId?, Type, Quantity, Date, Note
    │   ├── Supplier.cs            # Name, ContactPerson?, Phone?, Email?, TaxId?, Address?, Notes?, IsDeleted
    │   ├── Delivery.cs            # Number (DEL-YYYY-NNNN), SupplierId?, ExpectedDate, Status, IsDeleted
    │   ├── DeliveryItem.cs        # DeliveryId, ProductId, Material, Color, ExpectedQty, ReceivedQty, ReceivedAt?
    │   ├── RibbonPrintType.cs     # Name, Slug, PriceModifier, IsActive, SortOrder
    │   ├── RibbonEmblem.cs        # Name, Slug, SvgKeyLeft?, SvgKeyRight?, IsActive, SortOrder (номер у замовленнях, не змінюється), Position (місце у списку)
    │   ├── ConstructorIncompatibility.cs  # TypeA, SlugA, TypeB, IsWarning, Message; Targets[]
    │   ├── ConstructorIncompatibilityTarget.cs  # RuleId FK, SlugB
    │   ├── ConstructorForcedText.cs       # TriggerType, TriggerSlug, TargetField, Message; Values[]
    │   ├── ConstructorForcedTextValue.cs  # RuleId FK, Value
    │   ├── NotificationTriggerConfig.cs   # TriggerType (PK string), EmailEnabled/Recipients/Subject/Message,
    │   │                                  # TelegramEnabled/UserIds/GroupEnabled/Message,
    │   │                                  # SystemEnabled/AdminIds/Title/Message; Recipients/UserIds/AdminIds = JSON
    │   ├── AdminNotification.cs           # AdminId FK (long), TriggerType, Title, Body, EntityType?, EntityId?,
    │   │                                  # IsRead, CreatedAt
    │   ├── Promotion.cs                   # Name, Description?, DiscountType, DiscountValue, Scope (Global/Category/Volume/Bundle),
    │   │                                  # MinOrderAmount?, StartsAt?, EndsAt?, IsActive, IsOneTimePerUser, soft delete
    │   │                                  # Navigation: TargetCategories[], VolumeTiers[], BundleItems[], Usages[]
    │   ├── PromotionTargetCategory.cs     # PromotionId FK, CategoryId?, SubcategoryId?
    │   ├── PromotionVolumeTier.cs         # PromotionId FK, MinQty, DiscountType, DiscountValue
    │   ├── PromotionBundleItem.cs         # PromotionId FK, SubcategoryId FK, RequiredQty
    │   ├── PromotionUsage.cs              # OrderId FK, UserId? FK, PromotionId? FK, PromoCodeId? FK,
    │   │                                  # PromotionDiscount, PromoCodeDiscount
    │   ├── PromoCode.cs                   # Code (string?, nullable — null для task-only карток),
    │   │                                  # DisplayName, CardColor, Description?, DiscountType, DiscountValue,
    │   │                                  # MinOrderAmount?, MaxUsages?, IsOneTimePerUser, StartsAt?, EndsAt?, soft delete
    │   │                                  # Partial unique index: WHERE "Code" IS NOT NULL
    │   ├── UserPromoCodeCard.cs           # UserId FK, PromoCodeId FK, ActivatedAt; картка юзера
    │   ├── UserTask.cs                    # Name, Description?, TaskType (enum 0-7), TargetValue,
    │   │                                  # TargetCategoryId?, RewardPromoCodeId FK, IsVisibleToGuests,
    │   │                                  # EndsAt?, IsActive, SortOrder, soft delete
    │   │                                  # TaskType: Registration=0, FirstOrder=1, ProfileComplete=2,
    │   │                                  #   OrdersCount=3, TotalSpent=4, OrderAmount=5,
    │   │                                  #   CategoryOrders=6, AccountActivation=7
    │   ├── UserTaskProgress.cs            # TaskId FK, UserId FK, Progress (decimal), CompletedAt?,
    │   │                                  # AwardedCardId? FK → UserPromoCodeCard; unique (TaskId, UserId)
    │   └── AppSetting.cs                  # Key (string PK), Value (string), Group (string), Label (string), Type (string)
    │                                      # Type: 'boolean' | 'number' | 'string'
    │                                      # AppSettingSeeder — 24 дефолтних налаштувань (orders/store/ribbon/badge/certificate/contacts)
    ├── Migrations/
    │   ├── InitialCreate
    │   ├── AddProductImages
    │   ├── AddOrderItemPersonalization
    │   ├── AddAdminLastLoginAt
    │   ├── AddWarehouseManagement           # StockCategory/Subcategory/Product/Variant/Transaction + seed 28 products
    │   ├── RemoveStockVariantCurrentStock   # CurrentStock видалено — обчислюється з транзакцій
    │   ├── AddStockSubcategoryAndProductParams  # HasColor, HasMaterial + subcategory hierarchy
    │   ├── FixStockProductIdAutoGenerate    # Виправляє sequence після explicit-ID seeding
    │   ├── AddDeliveriesAndSuppliers        # Supplier, Delivery, DeliveryItem + DeliveryItemId на StockTransaction
    │   ├── AddSupplierExtraFields           # TaxId, Address, Notes на Supplier
    │   ├── AddStockTransactionOrderId       # OrderId на StockTransaction
    │   ├── AddRoles                         # Role (text[] Pages), Admin.RoleId FK; seed SuperAdmin/Manager/Warehouse
    │   ├── AddProductCategoriesTable        # ProductCategories/Subcategories; data-міграція Category string→CategoryId FK
    │   ├── AddRibbonPrintTypesTable         # RibbonPrintTypes + seed: foil/film/3d
    │   ├── AddRibbonEmblemsTable            # RibbonEmblems + seed: bell(0)/star(1)/diploma(2)/heart(3)/torch(4)/star-3d(5)
    │   ├── SplitEmblemSvgKeys              # DROP SvgKey → ADD SvgKeyLeft + SvgKeyRight
    │   ├── AddConstructorRulesTables       # ConstructorIncompatibilities + Targets + ForcedTexts + Values (CASCADE)
    │   ├── AddUserVerificationFields       # IsEmailVerified, IsNameVerified, IsPhoneVerified на User
    │   ├── AddEmailVerificationToken       # EmailVerificationTokens таблиця (Token, ExpiresAt, IsUsed, UserId FK)
    │   ├── AddNotifications                # NotificationTriggerConfigs (PK string) + AdminNotifications (AdminId FK)
    │   ├── AddNotificationTemplates        # +5 колонок на NotificationTriggerConfigs: SystemTitle, SystemMessage,
    │   │                                   # EmailSubject, EmailMessage, TelegramMessage
    │   ├── AddAuditLogs                    # AuditLogs table (AdminId long? NO FK, AdminName, EntityType, EntityId,
    │   │                                   # Action, ChangesJson, CreatedAt); indexes на EntityType+EntityId, AdminId, CreatedAt
    │   ├── AddGoogleIdToUser               # GoogleId (text, nullable) на Users
    │   ├── RefactorPromotionScopes        # Promotion.Scope: Global/Category/Volume/Bundle + TargetCategories/VolumeTiers/BundleItems
    │   ├── AddUserTasksSystem             # UserTasks + UserTaskProgresses + UserPromoCodeCards;
    │   │                                  # PromoCode.Code nullable + partial unique index WHERE Code IS NOT NULL
    │   ├── AddSavedBadgeDesignsTable      # SavedBadgeDesigns (DesignName, SavedAt, StateJson TEXT, UserId FK), global query filter (!IsDeleted)
    │   └── AddAppSettings               # AppSettings (Key TEXT PK, Value TEXT, Group TEXT, Label TEXT, Type TEXT)
    ├── Controllers/
    │   ├── AdminProductCategoriesController.cs  # [Route("api/v1/admin/product-categories")] CRUD + subcategories
    │   ├── ProductCategoriesController.cs       # Public GET /api/v1/product-categories
    │   └── AppSettingsController.cs             # GET /api/v1/settings (public → Dictionary<string,string>)
    │                                             # GET /api/v1/admin/settings (admin → AppSettingResponse[])
    │                                             # PUT /api/v1/admin/settings (bulk update UpdateAppSettingRequest[])
    ├── Data/
    │   ├── AppDbContext.cs        # Global query filters (!IsDeleted) на: User, Order, OrderItem,
    │   │                          # SavedDesign, CartItem, Product, Admin, Supplier, Delivery
    │   ├── AuditInterceptor.cs    # SaveChangesInterceptor — трекає зміни 22 типів сутностей
    │   │                          # SavingChangesAsync: CaptureChanges → _pending list
    │   │                          # SavedChangesAsync: Detach non-AuditLog entities → INSERT AuditLogs
    │   │                          # TrackedTypes (22): Order, Product, User, Admin, Role, Delivery, Supplier,
    │   │                          #   ProductCategory, ProductSubcategory, StockProduct, DeliveryMethod,
    │   │                          #   PaymentMethod, OrderStatus, NotificationTriggerConfig,
    │   │                          #   RibbonColor, RibbonMaterial, RibbonPrintColor, RibbonFont,
    │   │                          #   RibbonPrintType, RibbonEmblem, ConstructorIncompatibility, ConstructorForcedText
    │   │                          # MergeChildChanges<T>: ConstructorIncompatibilityTarget/ForcedTextValue → parent entry
    │   │                          # ВАЖЛИВО: Detach перед 2-м SaveChanges → запобігає re-save tracked entities
    │   ├── ICurrentAdminProvider.cs  # Interface (Application layer): (long? AdminId, string AdminName) GetCurrent()
    │   └── Configurations/
    ├── DTOs/Admin/
    │   ├── WarehouseDtos.cs       # StockCategoryResponse, StockProductSummary, StockProductDetail,
    │   │                          # StockVariantResponse, StockTransactionResponse (deliveryId?, orderId?,
    │   │                          # orderNumber?, orderCreatedAt?), WarehouseStats,
    │   │                          # CreateStockTransactionRequest (orderId?), CreateStockProductRequest
    │   └── DeliveryDtos.cs        # SupplierResponse, SaveSupplierRequest, DeliverySummary, DeliveryDetail,
    │                              # DeliveryItemResponse (receiveHistory: ReceiveTransactionInfo[]),
    │                              # ReceiveTransactionInfo, CreateDeliveryRequest, ReceiveDeliveryItemRequest,
    │                              # ReceiveAllRequest, DeliveryQuery
    ├── DTOs/Admin/
    │   ├── ProductCategoryDtos.cs   # ProductCategoryResponse, ProductSubcategoryResponse, SaveProductCategoryRequest
    │   └── DashboardChartResponse.cs # (розширено) SalesByCategoryResponse, SalesCategoryEntry,
    │                                  # SalesSubcategoryEntry, SalesProductEntry
    └── Services/
        ├── IAppSettingsService / AppSettingsService
        │   # GetPublicAsync() → Dictionary<string,string> (всі налаштування для публічного API)
        │   # GetAllAsync() → AppSettingResponse[] (для адмін-панелі, з group/label/type)
        │   # UpdateManyAsync(requests[]) → bulk upsert
        │   # Налаштування: min_order_amount, free_delivery_threshold, production_days_from, production_days,
        │   #   catalog_enabled, constructor_enabled, online_payment_enabled, maintenance_mode, maintenance_text,
        │   #   ribbon_max_text_length, ribbon_max_school_length, badge_max_top/bottom_text_length,
        │   #   certificate_max_body_length, peak_season_mode, peak_season_banner_text,
        │   #   contact_phone, contact_email, contact_viber, contact_telegram, contact_address,
        │   #   facebook_url, instagram_url, tiktok_url
        ├── IAuditLogService / AuditLogService
        │   # GetLogsAsync(entityTypes[]?, entityId?, adminId?, action?, from?, to?, page, pageSize)
        │   # entityTypes — масив для multi-filter (використовує .Contains)
        │   # Повертає PagedResponse<AuditLogResponse>
        ├── IEmailService / EmailService   # SendPasswordResetEmailAsync, SendOrderConfirmationEmailAsync,
        │                                  # SendActivationEmailAsync (брендований HTML), SendRawEmailAsync
        ├── IAuthService / AuthService     # + VerifyEmailAsync(token), ResendActivationEmailAsync(userId)
        │                                  # + GoogleLoginAsync(GoogleLoginRequest) → POST /api/v1/auth/google
        │                                  #   Верифікує access_token через GET googleapis.com/oauth2/v3/userinfo
        │                                  #   Знаходить за GoogleId → або за Email → або створює нового юзера
        │                                  #   IsEmailVerified=true для нових Google-юзерів
        │                                  #   ВАЖЛИВО: ToAuthResponse() мусить бути ПЕРЕД fire-and-forget задачами
        │                                  #   (інакше DbContext concurrency error)
        │                                  # RegisterAsync: fire-and-forget SendActivationEmailInBackgroundAsync
        │                                  #   + ClaimGuestOrdersInBackgroundAsync — обидва через IServiceScopeFactory
        │                                  # RegisterAsync + VerifyEmailAsync + UpdateProfileAsync:
        │                                  #   fire-and-forget CheckAndAwardAsync для відповідних тригерів
        │                                  # VerifyEmailAsync: CheckAndAwardAsync(IsEmailVerified=true)
        │                                  # UpdateProfileAsync: CheckAndAwardAsync(IsProfileUpdated=true)
        │                                  # ВАЖЛИВО: ProfileComplete task — тригер і при реєстрації, і при оновленні профілю
        │                                  # ВАЖЛИВО: fire-and-forget мусить створювати scope через
        │                                  #   IServiceScopeFactory.CreateAsyncScope() — інакше DbContext concurrency
        ├── IAdminService / AdminService   # + PatchUserInfoAsync, PatchUserVerificationAsync,
        │                                  # SendUserActivationEmailAsync, SendUserEmailAsync
        ├── IProductCategoryService / ProductCategoryService  # CRUD ProductCategories + Subcategories
        ├── IWarehouseService / WarehouseService
        │   # GetStats, GetCategories, GetSubcategories, GetProducts, GetProductDetail,
        │   # AddTransaction (зберігає OrderId, резолвує orderNumber/orderCreatedAt),
        │   # CreateProduct
        │   # CurrentStock = SUM(income) - SUM(outcome) по StockTransactions
        │   # GetProductDetail: резолвує DeliveryId (через DeliveryItems) і OrderId (через Orders) для транзакцій
        ├── IDashboardService / DashboardService
        │   # GetSalesByCategoryAsync: агрегує OrderItems по ProductName → join in-memory до Products
        │   # (OrderItem не має ProductId FK — тільки Name string). period: week/month/year/all
        ├── INotificationService / NotificationService
        │   # OnNewOrderAsync(orderId, orderNumber, context) — тригер "new_order"
        │   # OnOrderStatusChangedAsync(orderId, orderNumber, newStatusName, context) — тригер "order_status_changed"
        │   #   + "order_status_changed:{statusName}" (обидва незалежно)
        │   # OnNewUserAsync(userId, context) — тригер "new_user"
        │   # context = Dictionary<string,string> — передається з caller-а, сервіс додає orderUrl/userUrl
        │   # ApplyTemplate: {{variable}} підстановка; OrDefault: fallback якщо шаблон порожній
        │   # System канал: DispatchAsync → INSERT AdminNotifications + SignalR PushToAdminAsync
        │   # Email канал: SendEmailsAsync → SendRawEmailAsync до кожного отримувача
        │   # Telegram канал: ITelegramNotifier → черга TelegramMessages, надсилає бот; лише під'єднаним адмінам
        │   # Super Admin (id=0): DispatchAsync пропускає DB INSERT, тільки SignalR push
        │   # GetTriggerConfigsAsync, UpdateTriggerConfigAsync, GetMyNotificationsAsync,
        │   # MarkReadAsync, MarkAllReadAsync, GetUnreadCountAsync
        ├── INotificationPushService / SignalRNotificationPushService
        │   # PushToAdminAsync(adminId, dto) → Hub.Clients.Group("admin:{id}").SendAsync("ReceiveAdminNotification")
        ├── IBadgeDesignService / BadgeDesignService
        │   # GetUserDesigns(userId), GetDesign(id, userId), CreateDesign, UpdateDesign, DeleteDesign (user-owned)
        │   # GetAdminDesigns(page, pageSize), GetAdminDesign(id), DeleteAdminDesign(id), GetDesignsByUser(userId)
        │   # State зберігається як raw JSON string (request.State.GetRawText()); читається через JsonSerializer.Deserialize<JsonElement>
        │   # Include(d => d.User) для адмін-запитів; [Authorize(Roles="Admin")] для адмін-контролера
        └── IDeliveryService / DeliveryService
            # GetSuppliers/Create/Update/Delete (soft)
            # GetDeliveries, GetDeliveryDetail (ThenInclude Transactions → ReceiveHistory)
            # CreateDelivery (номер DEL-YYYY-NNNN через COUNT+1, unique index захищає)
            # ReceiveItemAsync: Delivery завантажується окремо через IgnoreQueryFilters()
            #   щоб уникнути null від global query filter при Include
            # ReceiveAllAsync: IgnoreQueryFilters()
            # FindOrCreateVariantAsync: приватний helper
```

## Admin Auth

Два типи адмінів:
- **Super Admin** — env vars `Admin:Email` / `Admin:Password`, id=0, не в БД, завжди повний доступ
- **DB Admin** — таблиця `Admins`, BCrypt, `LastLoginAt` оновлюється при логіні, має `RoleId FK → Roles`

JWT з роллю `"Admin"` + custom claims: `roleId`, `roleName`, `roleColor`, `isSuperAdmin`, `pages` (JSON array).
Всі `/api/v1/admin/*` захищені `[Authorize(Roles = "Admin")]`.

**Система ролей:**
- `Role`: Name, Color, Pages (text[]), IsSuperAdmin, soft delete
- 3 дефолтних ролі (seed у міграції): SuperAdmin (isSuperAdmin=true), Manager, Warehouse
- SuperAdmin роль захищена від PUT/DELETE на рівні сервісу (`InvalidOperationException`)
- `AdminAuthResponse` містить `RoleInfo?` з id/name/color/isSuperAdmin/pages

## API ендпоінти (Admin)

### Auth (публічні + авторизовані)
| Метод | Шлях | Опис |
|-------|------|------|
| POST | /api/v1/auth/google | Google OAuth login/register ({ accessToken }) → AuthResponse |
| GET | /api/v1/auth/verify-email?token= | Підтвердити email за токеном → 200/400 |
| POST | /api/v1/auth/resend-activation | Повторно надіслати лист активації (Authorize) → 204 |

### Юзери (адмін)
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/users | Список (paginated) |
| GET | /api/v1/admin/users/{id} | Деталі + orders[] + savedDesigns[] |
| PATCH | /api/v1/admin/users/{id}/info | Оновити fullName/phone → AdminUserDetailResponse |
| PATCH | /api/v1/admin/users/{id}/verification | Оновити isEmailVerified/isNameVerified/isPhoneVerified |
| POST | /api/v1/admin/users/{id}/send-activation-email | Надіслати лист активації → 204 |
| POST | /api/v1/admin/users/{id}/send-email | Надіслати кастомний лист (subject, body) → 204 |

### Замовлення / Продукти / Адміни — стандартні CRUD (незмінні)

**Характеристики товару** (`Product.Attributes`, jsonb, список «назва: значення»): правила в `ProductAttribute.Clean` (без порожніх і повторів, до 40). У `PUT` поле `attributes` без значення лишає збережені, порожній список стирає. Які характеристики пропонувати категорії, вирішує `ProductAttributeSets` за частиною її назви («стріч», «медал», «грамот»…), решта категорій отримує загальний набір; віддає `GET /api/v1/admin/products/attribute-sets`. Нова категорія з особливими виробами: додати набір туди. Значення не вигадувати: їх бачать покупець, Google та AI-помічники (`catalog` у `/mcp` шукає і в них).

**Товари через Excel** (`ProductSheetService`, `/api/v1/admin/products`): `GET excel` складає файл (ClosedXML, аркуш на категорію, випадні списки), `POST import` приймає рядки клітинок і повертає зміни й помилки, з `?save=true` ще й зберігає рядки без помилок одним записом. Нове поле товару: додати в `Fields`, і воно з'явиться у файлі, перевірці й переліку змін. Правила: порожня клітинка й відсутня колонка нічого не змінюють, «-» стирає; без ID товар шукається за назвою, тому повторний імпорт нічого не дублює; незнайома колонка стає характеристикою лише за згодою (`addUnknown`). Фото: `POST {id}/images/by-link`, `ProductImage.Source` пам'ятає посилання або назву файлу, щоб не додати двічі.

**Наявність, артикул, вага** (`Product`): `Availability` з `ProductAvailability` (звичайне «Під замовлення»), `OutOfStock` лишає сторінку, але замовити не дають `OrderPricingService`, кошик і `/mcp`. `Sku` унікальний без огляду на регістр (`CheckSkuAsync`, те саме в імпорті). Вага в грамах і розміри в сантиметрах однієї запакованої штуки: з них `ParcelEstimate` рахує посилку для накладної (`parcel` у деталях замовлення). Якщо хоч в одної позиції ваги чи розмірів немає, не рахує зовсім. У `PUT` ці поля без значення лишають збережене, порожній текст стирає.

**Варіанти** (`ProductVariants`): окремі товари з однаковим текстом у `Product.VariantGroup`. `PUT /admin/products/{id}/variants` (`productIds`) задає всю групу, порожній список виводить із неї лише цей товар, останній у групі виходить сам. Магазин отримує `variants` тільки в одного товару: з характеристик у `ProductVariants.Choices` (варіант, напис, зображення, оздоблення, колір, матеріал, колір напису, розмір, особливості, емблема, ширина, довжина, діаметр) ті, що в групі різні, у цьому самому порядку. Схожі товари (`related`) варіантів не показують. У списках, де один товар стоїть за всю групу, є `variantPreviews`: решта варіантів, які картка показує по черзі (в наявності, з фото, підходять під фільтр, для широкої картки лише з широким превʼю). Через них список довгий, тому `/api/v1/products` віддається стисненим (`UseResponseCompression`, лише ця публічна адреса). Каталог просить `?onePerGroup=true`: від групи лишається один товар, який підходить під фільтри (з наявних популярний, далі доданий першим; за ціною найдешевший), з `variantCount`, `variantPriceFrom` (найнижча ціна в групі) і `variantColors` (порожній, якщо колір уже визначено зображенням або оздобленням). Без цього параметра список повний: він потрібен карті сайту й `llms.txt`.

**Видалені товари**: `Product.IsRemoved` завжди разом з `IsDeleted`, тому магазин перевіряє лише `IsDeleted`. В адмінці, експорті й MCP їх немає, список показує їх із `?withRemoved=true`. Рядок таблиці з назвою видаленого товару створює новий, за ID знаходить видалений. `DELETE /admin/products/{id}` видаляє саме так, рядок у базі лишається. `GET /admin/products/{id}/neighbors` (ті самі фільтри, що в списку) повертає `previousId` і `nextId`.

**Статус багатьох товарів**: `PATCH /api/v1/admin/products/status` (`ids`, `isDeleted`, `isRemoved`) показує, ховає або видаляє до 5000 товарів, відповідає, скільки справді змінилося. Список товарів має фільтр `?hidden=true|false` і пошук `?search=` (ID, артикул, слова назви). Зміни йдуть через `SaveChanges`, а не `ExecuteUpdate`, щоб кожен товар мав рядок в історії: приховування пишеться як `Delete`, повернення як `Update` з полем `IsDeleted` (Прихований → Активний).

**Ціни багатьох товарів** (`ProductPriceService`): `GET /api/v1/admin/products/prices` віддає всі товари, крім видалених, з характеристиками для фільтрів і `namedPrice` (ціна звичайної іменної стрічки з `RibbonPrices.NamedPrice`; порожня, якщо імен на товарі немає). Нові ціни рахує адмінка, `PATCH` на ту саму адресу лише перевіряє і зберігає до 5000 (`items`: `id`, `was`, `price`). `was` це ціна, яку бачила людина: якщо вона вже інша або товар видалено, він потрапляє в `skipped`. `GET …/prices/changes` віддає 20 останніх змін, що зачепили кілька товарів, для повернення старих цін. Окремої таблиці немає: це рядки `AuditLogs` з однаковим `CreatedAt`, тому `AuditInterceptor` ставить усім рядкам одного збереження той самий час. Не міняти. Ціни з Excel теж там.

**Товари через MCP** (`ProductAssistant`, право `products`): `products`, `product_fields` (категорії, набори характеристик), `preview_products`, `save_products`. Перевірка й збереження ті самі, що для Excel: перелік перетворюється на таблицю для `ProductSheetService`. `preview_products` нічого не зберігає й віддає `preview_id` (3 години в пам'яті, лише для того самого адміна), `save_products` приймає тільки його: зберігається саме те, на що людина погодилась. Якщо товари за цей час змінилися, показує новий перегляд. Нові товари завжди приховані, статусу серед полів немає навмисно: відкриває товар людина. Фото за посиланнями додаються частинами (до 20 або 20 секунд за виклик), далі той самий виклик ще раз. Нове поле товару: додати в `AssistantProduct` і в `ToSheet`.

**Файли CorelDRAW** (`CorelService`, `Services/Corel/`, `/api/v1/admin/corel`, право `products`): адмін завантажує `.cdr` із шаблонами (до 14 МБ), обводить на картинці аркуша стрічку, і вона стає шаблоном (`CorelTemplate`: об'єкти файлу та які написи є іменем, класом і школою). Файли й картинки лежать у закритому сховищі (`IPrivateFiles`, ключі `corel/…`), картинка одразу стиснена.
- Ендпоінти: `GET|POST files`, `GET|PUT|DELETE files/{id}`, `GET files/{id}/picture`, `GET|POST templates`, `PUT|DELETE templates/{id}`, `GET templates/{id}/picture|example`, `PUT products/{id}` (`templateId`, `namedTemplateId`). Готовий файл: `GET /admin/orders/{id}/items/{itemId}/corel` і `GET /admin/designs/{id}/corel`.
- Товар має два шаблони: `CorelTemplateId` (замовлення без імен) і `CorelNamedTemplateId` (з іменами). Якщо вибрано один, він іде на всі замовлення. Чого з імені, класу й школи в шаблоні немає, дописується Georgia над написом або під ним. Стрічка з конструктора шаблону не потребує: `RibbonSheet` складає її на порожньому аркуші (`blank.cdr`).
- `hasCorel` у позиції замовлення: `true` файл буде, `false` стрічка з каталогу без шаблону, немає поля в інших товарів.
- Заміна файлу (`PUT files/{id}`) лишає шаблони: номери об'єктів (`usdn`) у Corel після збереження ті самі. Чиїх об'єктів у новому файлі немає, повертаються в `broken`.
- **Формат**: `.cdr` це zip, усередині `content/root.dat` і дерево RIFF. `CdrFile` розбирає його й складає назад, `CdrPage` читає й замінює об'єкти аркуша, `CdrMaker` робить нові, `CdrPicture` малює SVG. Перший об'єкт у файлі лежить зверху. Напрямні (вид 22) живуть на майстер-сторінці, сторонні об'єкти звідти `Replace` прибирає. Копії об'єкта потрібні і новий `spnd`, і новий номер у `txsm`. Corel показує лише 22 м від центру, тому кожні 100 стрічок починається нова колонка.
- **Пов'язані об'єкти** (`CdrLinks`, шматок `lnkt`): пари «рамка і текст у ній», «ефект і його крива» за номерами `spnd`. Якщо одного з пари у файлі немає, Corel при відкритті пише «missing a linked object». Копія пари додається в таблицю, пара без об'єкта прибирається, новий номер не може збігатися з номером у таблиці. Ефекти (тінь, контур) лежать у `lnkg`, для нас це та сама група.
- **Розкладка** як у майстерні: стрічки одна під одною з кроком 120 мм. До класу виду «11-Б» чи «9» у файлі з шаблону дописується слово «клас». Напис-зразок, нахилений до 3°, вважається рівним і випрямляється, нахилений більше замінити не можна. Довге ім'я не заходить на велику літеру напису, довга школа не йде лівіше за свій зразок.
- **Пам'ять**: файли з шаблону складаються по одному (`OneAtATime`), бо кольоровий шаблон має понад 10 000 об'єктів. Більше за `MaxShapes` об'єктів на всі стрічки разом не складає, пише поділити замовлення.
- Картинка аркуша: номер растру в об'єкті лежить з байта 48 властивості 30, колір `SPOT` (Pantone) береться з його RGB.
- Емблеми конструктора без своїх SVG беруться з `RibbonEmblems`. У завантажених SVG у файл ідуть лише залиті фігури: емблема з самих ліній вийде порожньою.
- `RibbonEmblem.SortOrder` це номер емблеми (`EmblemKey`) у замовленнях і дизайнах. Його дає сервер, він не змінюється й не повторюється навіть після видалення. Порядок у списку задає `Position`.
- Емблема номер 5 (`RibbonEmblems.Print3D`) одна для всього 3Д-друку: ліва картинка (ромбики й дзвоник) і права (вишивка) різні, ширші за інші й не віддзеркалюються. Білі частини в Corel сірі, щоб їх було видно на аркуші. Розміри ті самі, що в `ribbonLayout.ts` магазину. З 3Д-друком, атласом і золотими літерами її зв'язують правила конструктора в базі.
- Емблеми майстерні (ID 7–25) узято з файлу Corel і збережено лише в MinIO та базі, у репозиторії їх немає. Це один контур `evenodd` без ліній, `viewBox` від нуля. Нову емблему, яка не підходить для 3Д, треба додати до правила несумісності.
- **Шрифти майстерні** здебільшого платні, на сайті їх показувати не можна. Тому в конструкторі стоять безкоштовні схожі: з Google Fonts і три власні (`public/fonts` магазину), а у файл `WorkshopFont` пише справжній: Vypusk Script → ArtScript, Vypusk Script Bold і прихований Lobster → Country Western Script Black, Vypusk Swash → Copyist (у ньому немає Є, І, Ї, Ґ і №, тому напис із цими літерами та всі дрібні тексти йдуть ArtScript), Old Standard TT → Clarendon Cn BT (Rus by me), EB Garamond → Palatino Linotype, Cormorant Infant → Gabriola. Самих файлів шрифтів у репозиторій не додавати.
- Ширина написів рахується за `font-widths.json`, новий шрифт конструктора треба додати туди (під назвою шрифту у файлі), інакше рахує як для Georgia. Для чотирьох шрифтів майстерні це ширина безкоштовного, помножена на відношення, заміряне за написами в шаблонах; для Clarendon і Gabriola вона приблизна. Шрифти мають стояти на комп'ютері, де відкривають файл, інакше Corel попередить і підставить інші.
- Після зміни в цьому коді відкрити готовий файл у CorelDRAW: тести перевіряють лише те, що файл читається назад. Файлів майстерні в репозиторій не додавати, він відкритий.

**Завантаження за чужим посиланням** — лише через `IRemoteImages`: він не з'єднується з внутрішніми адресами сервера (база, MinIO, інші проєкти). Звичайний `HttpClient` для адрес, які вписала людина, не брати.

### Адміни та Ролі
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/admins | Список (paginated, Include Role) |
| GET | /api/v1/admin/admins/{id} | Деталі (Include Role) |
| POST | /api/v1/admin/admins | Створити (з RoleId?) |
| DELETE | /api/v1/admin/admins/{id} | Soft delete |
| PATCH | /api/v1/admin/admins/{id}/password | Змінити пароль → 204 |
| PATCH | /api/v1/admin/admins/{id}/role | Змінити роль → AdminAdminDetailResponse |
| PATCH | /api/v1/admin/admins/{id}/info | Ім'я (своє або SuperAdmin), email (лише SuperAdmin) |
| GET | /api/v1/admin/admins/{id}/security | Двофакторний вхід, браузери, невдалі входи, посилання AI (SuperAdmin або сам адмін) |
| GET | /api/v1/admin/admins/{id}/logs | Журнал адміна (?kind=actions, logins, account), право `history` або сам адмін |
| DELETE | /api/v1/admin/admins/{id}/assistant-tokens/{tokenId} | Відкликати посилання AI → 204 |
| GET | /api/v1/admin/roles | Список ролей |
| POST | /api/v1/admin/roles | Створити роль |
| PUT | /api/v1/admin/roles/{id} | Оновити (SuperAdmin → 400) |
| DELETE | /api/v1/admin/roles/{id} | Soft delete (SuperAdmin → 400) |

### Категорії продуктів
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/product-categories | Публічний список (з підкатегоріями) |
| GET | /api/v1/admin/product-categories | Адмін список |
| POST | /api/v1/admin/product-categories | Створити категорію |
| PUT | /api/v1/admin/product-categories/{id} | Оновити |
| DELETE | /api/v1/admin/product-categories/{id} | Видалити |
| POST | /api/v1/admin/product-categories/{id}/subcategories | Створити підкатегорію |
| PUT | /api/v1/admin/product-categories/{catId}/subcategories/{id} | Оновити підкатегорію |
| DELETE | /api/v1/admin/product-categories/{catId}/subcategories/{id} | Видалити підкатегорію |

### Дашборд (додаткові ендпоінти)
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/dashboard/sales-by-category?period= | Продажі за категоріями (week/month/year/all) |

### Дизайни значків
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/badge-designs | Дизайни поточного юзера |
| POST | /api/v1/badge-designs | Зберегти дизайн |
| PUT | /api/v1/badge-designs/{id} | Оновити |
| DELETE | /api/v1/badge-designs/{id} | Soft delete (тільки свій) |
| GET | /api/v1/admin/badge-designs | Адмін список (paginated) |
| GET | /api/v1/admin/badge-designs/{id} | Адмін деталі |
| DELETE | /api/v1/admin/badge-designs/{id} | Soft delete (адмін) |
| GET | /api/v1/admin/badge-designs/by-user/{userId} | Дизайни конкретного юзера |

**BadgeDesignResponse:** id, designName, savedAt, state (JsonElement)
**AdminBadgeDesignResponse:** + userId, userFullName, userEmail?

### Акції та Промокоди
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/promotions | Публічний список активних акцій |
| GET | /api/v1/admin/promotions | Адмін список усіх акцій |
| GET | /api/v1/admin/promotions/{id} | Деталі акції |
| POST | /api/v1/admin/promotions | Створити акцію |
| PUT | /api/v1/admin/promotions/{id} | Оновити |
| DELETE | /api/v1/admin/promotions/{id} | Soft delete |
| GET | /api/v1/promotions/my-cards | Картки поточного юзера |
| POST | /api/v1/promotions/activate | Активувати промокод за кодом |
| POST | /api/v1/promotions/calculate | Розрахувати знижку (CartItemForDiscount[]) |
| GET | /api/v1/admin/promo-codes | Список промокодів |
| POST | /api/v1/admin/promo-codes | Створити промокод (Code nullable) |
| PUT | /api/v1/admin/promo-codes/{id} | Оновити |
| DELETE | /api/v1/admin/promo-codes/{id} | Soft delete |

**PromotionScope:** Global=0, Category=1, Volume=2, Bundle=3
**CalcCategoryDiscount:** знижка тільки на matchingTotal (не на весь orderTotal якщо 0)
**CalcVolumeDiscount:** рахує qty відповідних items, бере кращий tier
**CartItemForDiscount:** `{ ProductId?, Qty, UnitPrice }` — передається з checkout, не list<productId>

### Налаштування магазину
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/settings | Публічний — всі налаштування як Dictionary<string,string> |
| GET | /api/v1/admin/settings | Адмін — з group/label/type |
| PUT | /api/v1/admin/settings | Bulk update (UpdateAppSettingRequest[]) |

**ProductsController** (primary constructor): перевіряє `catalog_enabled=false` → 403 на публічному GET list.
**PaymentMethodsController** (primary constructor): фільтрує онлайн-методи якщо `online_payment_enabled=false`.
**OrderService**: перевіряє `min_order_amount` при `CreateOrderAsync` → `ArgumentException` якщо менше.

### Завдання (Tasks)
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/tasks | Публічний список (фільтр видимості + приховує виконані) |
| GET | /api/v1/admin/tasks | Адмін список |
| POST | /api/v1/admin/tasks | Створити завдання |
| PUT | /api/v1/admin/tasks/{id} | Оновити |
| DELETE | /api/v1/admin/tasks/{id} | Soft delete |

**CheckAndAwardAsync** — fire-and-forget з: реєстрації (IsRegistration+IsProfileUpdated), оновлення профілю (IsProfileUpdated), верифікації email (IsEmailVerified), замовлення (IsOrderPlaced+OrderAmount+OrderCategoryId)
**GetPublicTasksAsync** — фільтрує виконані (CompletedAt != null) — одноразові завдання зникають після виконання
**CategoryOrders** — рахує distinct OrderId де OrderItem.ProductCategory == category.Name (string match, OrderItem без ProductId FK)

### Конструктор — типи друку
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/ribbon-print-types | Публічний список активних |
| GET | /api/v1/admin/ribbon-print-types | Адмін список усіх |
| POST | /api/v1/admin/ribbon-print-types | Створити |
| PUT | /api/v1/admin/ribbon-print-types/{id} | Оновити |
| DELETE | /api/v1/admin/ribbon-print-types/{id} | Soft delete |

### Конструктор — емблеми
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/ribbon-emblems | Публічний список активних, `?withHidden=true` додає приховані й видалені (для раніше зроблених стрічок) |
| GET | /api/v1/admin/ribbon-emblems | Адмін список усіх, `?withDeleted=true` додає видалені |
| POST | /api/v1/admin/ribbon-emblems | Створити |
| PUT | /api/v1/admin/ribbon-emblems/{id} | Оновити |
| DELETE | /api/v1/admin/ribbon-emblems/{id} | Soft delete |
| POST | /api/v1/admin/ribbon-emblems/{id}/svg/left | Upload SVG ліва → MinIO `emblems/{id}-left.svg` |
| POST | /api/v1/admin/ribbon-emblems/{id}/svg/right | Upload SVG права → MinIO `emblems/{id}-right.svg` |

### Сповіщення адмінів
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/notification-triggers | Список тригерів з конфігом |
| PUT | /api/v1/admin/notification-triggers/{triggerType} | Оновити конфіг тригера |
| GET | /api/v1/admin/notification-triggers/recipients | DB-адміни + Super Admin (id=0) для вибору отримувачів |
| GET | /api/v1/admin/notifications | Мої сповіщення (?limit=50) |
| GET | /api/v1/admin/notifications/unread-count | Кількість непрочитаних |
| POST | /api/v1/admin/notifications/{id}/read | Позначити прочитаним |
| POST | /api/v1/admin/notifications/read-all | Позначити всі прочитаними |

**Тригери:** `new_order`, `order_status_changed`, `order_status_changed:{statusName}` (composite key), `new_user`

**context dict (new_order):** orderNumber, orderUrl, customerName, customerPhone, customerEmail, total, itemCount, deliveryCity, deliveryMethod, paymentMethod, comment

**context dict (order_status_changed):** orderNumber, orderUrl, statusName, previousStatus, customerName, customerPhone, customerEmail, total, deliveryCity, deliveryMethod, adminName

**context dict (new_user):** fullName, userUrl, email, phone, registrationDate

### Аудит-лог
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/audit-logs | Журнал дій адмінів (?entityTypes[], entityId, adminId, action, from, to, page, pageSize) |

**TrackedTypes (27):** Order, Product, User, Admin, Role, Delivery, Supplier, ProductCategory, ProductSubcategory, StockProduct, DeliveryMethod, PaymentMethod, OrderStatus, NotificationTriggerConfig, + 6 ribbon types + ConstructorIncompatibility + ConstructorForcedText + Promotion + PromoCode + UserTask + CorelFile + CorelTemplate
**Excluded fields:** PasswordHash, IsDeleted, CreatedAt, UpdatedAt
**adminId=null** → система; **adminId=0** → Super Admin (немає рядка в Admins)

### Конструктор — правила (нові)
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/constructor/rules | Публічний — ConstructorRulesResponse (обидва списки) |
| GET | /api/v1/admin/constructor-rules/incompatibilities | Список несумісностей |
| POST | /api/v1/admin/constructor-rules/incompatibilities | Створити |
| PUT | /api/v1/admin/constructor-rules/incompatibilities/{id} | Оновити (Delete+Insert Targets) |
| DELETE | /api/v1/admin/constructor-rules/incompatibilities/{id} | Видалити (CASCADE targets) |
| GET | /api/v1/admin/constructor-rules/forced-texts | Список форс-правил тексту |
| POST | /api/v1/admin/constructor-rules/forced-texts | Створити |
| PUT | /api/v1/admin/constructor-rules/forced-texts/{id} | Оновити (Delete+Insert Values) |
| DELETE | /api/v1/admin/constructor-rules/forced-texts/{id} | Видалити (CASCADE values) |

### Складський облік
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/warehouse/stats | Статистика |
| GET | /api/v1/admin/warehouse/categories | Категорії |
| GET | /api/v1/admin/warehouse/subcategories | Підкатегорії |
| GET | /api/v1/admin/warehouse/products | Список (paginated) |
| GET | /api/v1/admin/warehouse/products/{id} | Деталі + варіанти + транзакції |
| POST | /api/v1/admin/warehouse/products | Створити товар |
| POST | /api/v1/admin/warehouse/transactions | Додати прихід/видачу |

### Постачальники
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/suppliers | Список |
| POST | /api/v1/admin/suppliers | Створити |
| PUT | /api/v1/admin/suppliers/{id} | Оновити |
| DELETE | /api/v1/admin/suppliers/{id} | Soft delete |

### Поставки
| Метод | Шлях | Опис |
|-------|------|------|
| GET | /api/v1/admin/deliveries | Список (paginated, фільтри) |
| GET | /api/v1/admin/deliveries/{id} | Деталі + items[].receiveHistory[] |
| POST | /api/v1/admin/deliveries | Створити |
| POST | /api/v1/admin/deliveries/{id}/items/{itemId}/receive | Прийняти позицію |
| POST | /api/v1/admin/deliveries/{id}/receive-all | Прийняти всі → **204 NoContent** |

## Важливі патерни

- **AuditInterceptor**: `SaveChangesInterceptor` → `SavingChangesAsync` захоплює зміни до save, `SavedChangesAsync` вставляє AuditLogs після save. Перед 2-м `SaveChangesAsync` — detach всіх non-AuditLog entities щоб уникнути re-save. Використовує `entry.Metadata.ClrType` (не `entry.Entity.GetType()`) — EF Core proxy-типи не кастяться напряму. `ICurrentAdminProvider` — interface в Application, `CurrentAdminProvider` — impl в Api (через `IHttpContextAccessor`). `AddDbContext` через factory pattern: `AddDbContext<AppDbContext>((sp, opts) => opts.UseNpgsql(...).AddInterceptors(sp.GetRequiredService<AuditInterceptor>()))`.
- **Global query filters** на Delivery і Supplier (як на всіх інших). При завантаженні через Include EF Core застосовує фільтр до JOIN — якщо є ризик null, завантажувати окремо з `IgnoreQueryFilters()`.
- **EF Core JSONB**: `OwnsOne(e => e.Field, b => { b.ToJson(); })` — NamesData, RibbonCustomization
- **Soft delete**: `IsDeleted = true`, ніколи не видаляти фізично
- **ID категорій**: ProductCategories і ProductSubcategories — `ValueGeneratedOnAdd()` (IDENTITY). З `ValueGeneratedNever()` EF Core надсилає `Id=0`, і другий INSERT падає по PK. Підкатегорія «Інші стрічки» на проді має ID 0 з тих часів: порівнювати з `null`, а не перевіряти на «порожньо».
- **Назви категорій** «Стрічки», «Медалі», «Грамоти», «Значки» не перейменовувати: від них залежать іменна ціна, малюнки товарів на сайті й набори характеристик.
- **StockProduct seed** (ID 1–28 явні): після будь-якого re-seeding потрібна міграція `setval(pg_get_serial_sequence('"StockProducts"', 'Id'), MAX(Id), true)`
- **CurrentStock**: `SUM(income qty) - SUM(outcome qty)` з StockTransactions. Поле `CurrentStock` на `StockVariant` — видалено.
- **Delivery number**: `DEL-{year}-{COUNT+1:D4}`. Unique index на Number захищає від дублів.
- **ReceiveAll** повертає `NoContent()` (204) — не `Ok()`.
- **EF Core projection**: не можна викликати instance методи (наприклад `_imageService.GetPublicUrl()`) всередині LINQ `.Select()` — EF Core кидає `InvalidOperationException: contains a reference to a constant expression through the instance method`. Рішення: спочатку `ToListAsync()`, потім маппінг в пам'яті (`rows.Select(Map)`).
- **Fire-and-forget + DbContext**: scoped `DbContext` не можна шарити між потоками. Будь-яка fire-and-forget операція (email, claim guest orders) мусить отримувати власний DbContext через `IServiceScopeFactory.CreateAsyncScope()`. Інакше — `ObjectDisposedException` або race condition на disposed context.
- **Email activation**: надсилається автоматично при `RegisterAsync` (fire-and-forget). Токен — таблиця `EmailVerificationTokens`, старі токени інвалідуються при повторній відправці. Термін дії 24 год.
- **SVG upload**: `IImageService.UploadAsync(objectKey, stream, "image/svg+xml")`. Емблеми зберігаються під ключами `emblems/{id}-left.svg` / `emblems/{id}-right.svg`.

## Безпека та ціни

- **Права адмінів**: кожен адмін-контролер або метод має `[AdminPage("ключ")]` чи `[AnyAdmin]` (`Api/Infrastructure/AdminPageAccess.cs`). Без атрибута доступ має лише SuperAdmin; тест `AdminAccessTests` падає, якщо атрибут забули. `ReadAlso` відкриває тільки GET. Права читаються з БД на кожен запит, а не з JWT.
- **Ціни**: рахує лише `OrderPricingService`. Замовлення з ціною, що не збігається, отримує 400. Константи продубльовані на фронті (`CartStore.ts`, `RibbonConstructor.tsx`, `badgeData.ts`, `certificateData.ts`): міняти разом.
- `POST /api/v1/orders/quote`: актуальні ціни для товарів кошика.
- `GET/PUT /api/v1/cart/state`: кошик юзера між пристроями (таблиця `UserCarts`, jsonb).
- `OrderItems.BadgeCustomization` / `CertificateCustomization` (jsonb): дизайн значка чи грамоти в замовленні.
- **Google Ads** (`Services/Ads`, `GET/POST /api/v1/admin/ads`, `GET/PUT/DELETE /{id}`, `PATCH /{id}/budget`, `PATCH /{id}/state`, `PUT /limit` лише SuperAdmin; право `ads`): REST API v26, працює до листопада 2027, потім підняти версію в `GoogleAds.ApiUrl`. Вхід сервісним акаунтом `vypusk-ads@…`, доданим у Google Ads як користувач. У `.env` сервера `GOOGLE_ADS_CUSTOMER_ID` і `GOOGLE_ADS_KEY` (JSON-ключ у base64). Рівень доступу Explorer: 2880 операцій на день, без підбору ключових слів. Ліміт на місяць у таблиці `AdsSettings` (не в `AppSettings`, бо ті видно всім) порівнюється із сумою денних бюджетів запущених кампаній × 30,4. Google не приймає двох змін того самого об'єкта в одному запиті. Перевірити запит без змін: `validateOnly: true`. Історія змін пише `AdCampaign` сама, не через `AuditInterceptor`.
- **Пошук Google** (`GoogleSearch`, `GET /api/v1/admin/dashboard/search?from=&to=`): запити й сторінки із Search Console, кеш 1 год. Вхід тим самим сервісним акаунтом (`GoogleServiceAccount`, спільний з рекламою), він власник домену через TXT-запис `google-site-verification=Trq2…` у Cloudflare: не видаляти. Код просить лише читання.
- **Нова Пошта**: сайт шукає міста й відділення лише через `GET /api/v1/nova-poshta/cities?search=` і `/cities/{settlementRef}/warehouses?search=` (`NovaPoshtaService`, кеш 1 год; збій НП → 503). Замовлення зберігає `Delivery.CityRef` і `Delivery.WarehouseRef` для накладних; порожні, якщо адресу вписали вручну.
- **Накладні НП** (`WaybillService`, таблиця `OrderWaybills`, 1:1 із замовленням): `POST/DELETE /api/v1/admin/orders/{id}/waybill`, `POST .../refresh`, `GET .../label` (PDF 100x100). Відправник і вид післяплати (`money` / `control`) лежать у `DeliveryMethod.Settings` (`NovaPoshtaSettings`). Доставку платить покупець, а якщо `Order.FreeDelivery` (сума від `free_delivery_threshold` на момент замовлення), то магазин; адмін може змінити у формі накладної.
- **Відстеження**: `NovaPoshtaTracker` раз на 30 хв оновлює активні посилки й рухає замовлення лише вперед: у дорозі → «Відправлено», отримано → «Доставлено». Ці назви статусів шукаються за текстом, не перейменовувати. Відмова лише показується.
- **Лист покупцю** з номером посилки йде один раз, коли НП вперше показує посилку в дорозі (`OrderWaybill.CustomerNotifiedAt`; після збою пошти наступний обхід пробує знову).
- **Відмова** (коди 102, 103, 105) запускає тригер сповіщень `parcel_refused`.
- **Орієнтовна ціна**: `GET /api/v1/nova-poshta/price?cityRef=&amount=&cod=&postomat=`, посилка 2 кг. Текст пошуку міста чистить `NovaPoshtaSearch`: один зайвий символ НП вважає помилкою.
- Для HTTP-клієнта НП вимкнено логи: адреса етикетки містить API-ключ.
- **Джерело й чернетки замовлень**: `Order.Source` (`OrderSource`: site, agent, bot, admin) ставить лише сервер, другим аргументом `OrderService.CreateAsync(userId, request, source)`; у запиті покупця його немає. `agent` створює чернетку: статус з `OrderStatus.IsDraft` (вбудований, видалити не можна), без гостя, знижок за промокодом, сповіщень і листів. `ConfirmDraftAsync` (`POST /api/v1/admin/orders/{id}/confirm`) робить з неї звичайне замовлення і запускає все, що йде після оформлення. **Нові вибірки замовлень** (статистика, списки): `_db.Orders.Confirmed(_db)`; нові дії із замовленням: `db.EnsureConfirmedAsync(id)`.
- **Метрики** (`MetricsService`, таблиця `DailyCounters`: день, назва, кількість; без жодних даних про людину): `metrics.Count(Metric.X)` рахує у фоні й ніколи не ламає сам запит. Відвідування шле сайт (`POST /api/v1/metrics/visit`, відкритий, лише слова зі списку `VisitChannel`, той самий список у `channel.ts` сайту й `metrics.ts` адмінки), `POST /api/v1/metrics/steps`: шлях до покупки (`VisitStep`), виклики MCP рахує фільтр у `McpSetup`. `Order.Channel`: звідки прийшов покупець, лише для замовлень із сайту. `Order.AdClick`: останнє натискання на рекламу Google за 30 днів (`gclid=…`, `gbraid=…`, `wbraid=…`), є й тоді, коли `Channel` уже інший; за ним Google можна буде повідомити про оплату, поки нікуди не передається. Почнемо передавати: спершу оновити політику конфіденційності. Звіт: `GET /api/v1/admin/dashboard/metrics?from=&to=`, право `dashboard`.
- **Сторінка перевірки чернетки** (`OrderService.Drafts.cs`): `GET`/`PUT /api/v1/orders/draft/{token}`, `POST …/confirm`, без входу. Токен робить лише сервер, він приходить у `OrderResponse.DraftToken` під час створення; посилання для покупця: `{сайт}/draft/{token}`. `version` не дає змінити або підтвердити те, чого людина вже не бачить. Перед підтвердженням ціни рахуються заново: якщо сума інша, сервер зберігає нову і просить підтвердити ще раз. Для перерахунку в `OrderItem` є `ProductId` (у замовленнях до 28.12.2026 порожній).
- **MCP для покупців** (`/mcp`, `Api/Mcp/ShopTools.cs` і `McpSetup.cs`, логіка в `Application/Services/Assistant`): інструменти для AI-помічників, без входу. `catalog`, `ribbon_options`, `validate_names` (`NameList`), `quote`, `find_delivery_point`, `create_order_draft`, `order_status`. Помічник створює лише чернетку, підтверджує й платить покупець. Правила конструктора перевіряє `RibbonChoices` (ті самі в `RibbonConstructor.tsx` магазину). У лог іде тільки назва інструмента й результат, аргументи не писати: там імена, телефони й адреси. Невідоме поле у вхідних даних є помилкою, щоб не загубити імена. Нове поле чи інструмент: опис `[Description]` читає модель, тому писати, коли і як ним користуватись. Ліміти: 600 запитів/хв з адреси (усі користувачі одного помічника приходять з кількох адрес), 10 чернеток/год на телефон, 15 перевірок статусу за 15 хв. Пакет `ModelContextProtocol.AspNetCore` 2.4.1 остання версія для .NET 8, з 2.5.0 потрібен .NET 10.
- **MCP для адмінки** (`/mcp/admin/{токен}`, `Api/Mcp/AdminTools.cs` і `AdminMcpAuth.cs`, логіка в `AdminAssistant`): `orders`, `order_details`, `names_for_print`, `change_order_status` (без `confirmed` лише показує зміну), `stock`, товари (див. «Товари через MCP»). Обидва MCP мають спільний сервер, набір інструментів вибирає `McpSetup` за адресою на кожен запит. `[AdminPage]` на інструменті діє як на контролері, без атрибута він лише для SuperAdmin. Інструментів для паролів, ролей і налаштувань не додавати. Токен (`AdminMcpTokenService`, в БД лише SHA-256) створюється з паролем, перестає діяти після зміни пароля чи ролі або через 90 днів без використання, у звичайному API не працює. Він частина адреси, тому `HideToken` прибирає його до всіх журналів і має стояти першим після `UseForwardedHeaders`; у nginx для цього окремий `location ~* ^/mcp/admin`.
- **Telegram-бот** (окремий проект `vypusknyk-plus-bot`; тут `Application/Services/Telegram`, `Api/Infrastructure/BotAuth.cs`, `BotController`, `BotAdminController`). Бот не має своїх товарів і замовлень, усе бере з API `/api/v1/bot/*`. Входить ключем `X-Bot-Key` (`Telegram__BotKey`, від 32 символів; без ключа або `Telegram__BotUsername` усе вимкнено) і каже, від кого запит: `X-Telegram-Id`. Для `/api/v1/bot/admin` схема `BotAdmin` дає ті самі права, що й токен адмінки, тож `[AdminPage]` працює; в журналі змін ім'я з «(через Telegram)». Паролів, ролей і налаштувань у боті немає навмисно.
  - **Прив'язка** (`TelegramAccounts`, таблиця `TelegramAccounts`): посилання `t.me/бот?start=код` на 10 хвилин і один раз, бот спершу показує, чий це акаунт. Адміну потрібен пароль. Зміна пароля чи ролі від'єднує, як і сесії. Замовлення без акаунта тримаються на `TelegramAccount.GuestToken` (до 36 символів, як у замовленні) і переходять в акаунт після прив'язки.
  - **Одне замовлення без акаунта**: `POST /api/v1/orders/guest/{token}/{id}/telegram` дає посилання «Стежити в Telegram», під'єднане замовлення має `Order.TelegramId`. Навмисно лише одне, а не всі за токеном: за шкільним комп'ютером замовляють різні люди. В акаунт переходить після прив'язки.
  - **Повідомлення** йдуть через чергу `TelegramMessages`: `ITelegramNotifier` кладе, бот забирає `GET service/outbox` і звітує `POST`. Токен Telegram є лише в бота. Усе, що ввели люди, через `TelegramNotifier.E`: текст це HTML. Дії кнопок описано біля `TelegramButton`, нову треба додати й у бота.
  - **Посилання на сайті**: `GET /api/v1/settings` віддає `telegram_bot` (назва без @), лише коли бот увімкнений.
  - **Чат** спільний із сайтом: повідомлення завжди через `IChatRelay`, він доносить їх на сайт, в адмінку і в Telegram.
  - **Файли в Telegram**: файл, який людина надіслала боту, бот віддає разом із вмістом (`POST bot/chat/file`, `bot/orders/{id}/payment-proof/file`, `bot/admin/chats/{id}/file`), а далі в Telegram він іде за `FileId`. Файл із сайту чи адмінки бот забирає сам: у черзі є `fileName`, вміст за `GET bot/service/files/{id черги}`. Те, чого магазин не зберігає (відео, понад 10 МБ), лишається в чаті позначкою «[Файл у Telegram-боті]».
- **Дошка замовлень**: `GET /api/v1/admin/orders/board` (`AdminService.GetOrderBoardAsync`), усі незавершені замовлення за статусами й завершені за останні 14 днів. Першими йдуть ті, де передоплата отримана, далі найстаріші.
- **Кабінет покупця**: `GET/PUT/DELETE /api/v1/account/delivery` (`SavedDeliveryService`, jsonb `User.SavedDelivery`, немає в журналі змін). GET віддає збережену доставку (`saved: true`), інакше з останнього замовлення, інакше 204. `OrderResponse.Contents` (склад з іменами в тому самому вигляді, що й запит на замовлення) заповнює лише `GetByIdAsync`.
- **Зміна пароля покупця** (`PUT /api/v1/auth/password`): потрібен поточний, усі сесії закриваються, у відповіді нова. Невірний поточний пароль це 400, а не 401: на 401 сайт вважає, що сесія скінчилась. `AuthResponse.HasPassword` = false в акаунтів Google.
- **Облік оплати** (`OrderPayments`, `OrderPaymentService`): `POST /api/v1/admin/orders/{id}/payments`, `DELETE .../payments/{paymentId}`, фільтр списку `?awaitingPayment=true`. Скільки треба до виробництва: `OrderPayment.Required` (`prepay-50` → половина з округленням угору, `prepay-100` → усе, `cod` → 0); те саме правило повторене в запиті `AdminService.GetOrdersAsync`. Решта за `prepay-50` іде накладним платежем.
- **Номер замовлення**: 8 випадкових цифр, `4827-1593` (`OrderCode`). Номер, який вписала людина, перед пошуком проходить через `OrderCode.Normalize`: риску можна не писати. Призначення платежу «Оплата за товар, замовлення …» однакове в `PaymentRequisites.Purpose` і в `PaymentRequisites.tsx` магазину.
- **Реквізити**: налаштування `payment_*` (публічні), у листі їх показує `PaymentRequisites`. IBAN з `UA00` означає тестові, порожній: «надішле менеджер».
- **Укрпошта** працює без API (ключі дають лише з договором): номер посилки вписує адмін, `PUT /api/v1/admin/orders/{id}/tracking` → `Order.TrackingNumber`, статус стає «Відправлено», покупець отримує лист (вид `tracking:{номер}`, новий номер = новий лист). Для Нової Пошти номер лише в `OrderWaybill`.
- **Самовивіз** (`Pickup.cs`, метод `pickup`): адреси в замовленні немає, місто завжди «Вінниця», `FreeDelivery` завжди false, посилки й накладної немає. «Відправлено» означає «готове, можна забирати», про це йде окремий лист. Адреса й години в налаштуванні `pickup_place`: `GET /api/v1/settings` його не віддає, покупець бачить його в `delivery.warehouse` свого підтвердженого замовлення (у чернетці ні). Вимкнути самовивіз можна в «Методи доставки».
- **Гостьові замовлення** переходять в акаунт лише за токеном пристрою (`POST /orders/claim`) або за підтвердженим email. Номер телефону нічого не відкриває: реєстрація завжди створює новий акаунт і забирає номер у гостя. Гостьове замовлення на номер чужого акаунта має `UserId = null`.
- **Токени в базі лише хешовані** (`TokenHash`, SHA-256): сесії, скидання пароля, підтвердження email. Кожен вхід має свій ланцюжок (`RefreshToken.Family`); той самий токен приймається повторно 60 с (дві вкладки), пізніше це закриває весь ланцюжок.
- **Токен адміна** діє лише на `/api/v1/admin` і `/hubs`: ID адмінів і покупців перетинаються.
- **Вхід адміна** (`AdminAuthService`, таблиця `AdminSecurities`, ключ `AdminId`, 0 = адмін з `.env`): TOTP з резервними кодами, код діє один раз. Секрет і хеші залежать від `Jwt:Key` (`AdminSecrets`): після його зміни коди із застосунку не підійдуть. Аварійне вимкнення на сервері: `UPDATE "AdminSecurities" SET "IsEnabled" = false, "Secret" = NULL WHERE "AdminId" = 0;`.
- **Сесія адміна** має відбиток пароля й ролі (`AdminAccess.StampClaim`), він звіряється на кожному запиті: зміна пароля або ролі закриває сесії. Пароль адміна від 12 символів.
- **Новий пароль покупця**: від 8 символів. У лог помилкою пишуться тільки відповіді 5xx, відмови є попередженнями (монітор рахує помилки).
- **Вхід через Google** (`GoogleAccounts`): токен має бути виданий для `Google:ClientId`, email підтверджений. Без ClientId вхід вимкнено. Прив'язка до акаунта з непідтвердженим email скидає пароль і сесії.
- **Перевірка на робота** (`HumanCheck`, `[HumanOnly]`): вхід, реєстрація й «Забули пароль» вимагають токен Cloudflare Turnstile у заголовку `X-Human-Check`; покупцю, який уже ввійшов, він не потрібен. Працює, коли задано `TURNSTILE_SECRET_KEY`. Якщо Cloudflare не відповідає або ключ неправильний, вхід не блокується, у журналі буде помилка. На оформлення замовлення не ставити: його роблять і AI-помічники.
- **Ліміти запитів**: за IP `[EnableRateLimiting(RateLimits.…)]` (`Api/Infrastructure/RateLimits.cs`), за email чи користувачем `AttemptLimiter`; обидва в пам'яті, відповідь 429. IP береться з `X-Forwarded-For` від nginx; якщо nginx його не передає, ліміт за IP не діє. Новий публічний ендпоінт, що шле листи чи перевіряє паролі, теж обмежувати.
- **Листи**: усе, що ввів покупець, через `WebUtility.HtmlEncode`, вітання через `EmailService.Greeting`. Імена перевіряє `PersonName`.
- **Нові ендпоінти, що змінюють дані**: тест `SharedData_IsChangedOnlyByAdmins` падає, якщо контролер не адмінський і не внесений у список відкритих для покупців.
- **Превʼю товару**: `Product.PreviewWide` (картка на весь рядок) і `PreviewCrop` (частина головного фото, частки від 0 до 1, jsonb), `PUT /admin/products/{id}/preview`. Зміна головного фото скидає `PreviewCrop`. Саме фото не обрізається, це робить магазин.
- **Пошук товарів** (`ProductSearch`, `?search=` у `/products` і `/products/facets`, ним же шукають бот і `CatalogAsync` для AI-помічників): кожне слово має бути в товарі, закінчення, апострофи, російські літери й подвоєння не важливі. Спершу збіг у назві чи артикулі, далі в категорії, тегах і характеристиках, в описі лише тоді, коли кращого немає. Характеристики з `UseAttributes` («Подія», «Для кого»…) рахуються як опис: вони є майже в усіх товарів. Як люди називають товар інакше, додавати в `Synonyms`. Товари читаються в пам'ять, для кількох сотень це до 50 мс.
- **Каталог магазину** (`ProductService`): фільтри, порядок і сторінки рахує API (`category`, `subcategory`, `color` списками через кому, `isNew`, `onePerCategory`), `GET /products/facets` дає кількість товарів кожного виду для фільтрів, `/products/{id}/related` схожі товари. Усі фото (`images`) є лише в одного товару, у списках тільки головне. Звичайний порядок: наявні, далі за `Order` категорії (його задають в адмінці), у категорії спершу товари з найбільшою кількістю варіантів, тоді популярні й нові. Назва товару має порядок `uk-x-icu`, інакше «І» та «Є» йдуть перед «А». Кольори: `ProductColors`, той самий список у `Catalog.tsx` і `types/product.ts` магазину та `productColors.ts` адмінки.
- **Ціни стрічок**: налаштування групи `prices` (`price_*`), рахує `RibbonPrices` (атлас/сатин, з іменем/без, гуртова ціна від N шт). Кількість для гуртової ціни рахує `OrderPricingService` разом по всіх рядках замовлення з однієї тканини, написи можуть бути різні; атлас, сатин і шовк окремо, стрічки «без напису» й рядки з помилкою не рахуються (`PricedItem.Counted`, тканина: `RibbonPrices.Fabric`). Ті самі правила в `ribbonPrice.ts` магазину, міняти разом. У конструкторі стрічка без імені не дорожча за іменну. З каталогу (`Ready`): готова стрічка без імені завжди коштує свою ціну, з іменем більшу з двох: свою або іменної. Виняток: стрічка рівно за ціною іменної (100 атлас, 175 сатин) сама і є звичайною іменною, для неї діє й гуртова ціна. На стрічках «без напису» (назва або «Вид виробу», `TakesNames`) імен немає, ціна одна. Значки, грамоти: константи в `OrderPricingService`.
- **Накладний платіж** (`cod`) дозволений лише для кошика без імен: `OrderPricingService.HasNames`, у магазині `hasNames` у `CartStore.ts`.
- **Листи покупцю** (`CustomerNotifier`, таблиця `CustomerEmails`): замовлення прийнято, оплату отримано (якщо адмін залишив прапорець), статус «Виробництво», статус «Відправлено» без накладної НП (з накладною лист шле `WaybillService`). Кожен вид раз на замовлення; якщо пошта не відповіла, запис видаляється і лист можна повторити. Назви статусів шукаються за текстом, не перейменовувати. Адреса: `Order.ContactEmail`.
- **Нагорода за завдання** (`RewardNotifier`, викликає `TaskService.CheckAndAwardAsync`): лист і повідомлення в Telegram, про кожну один раз (`UserTaskProgress.EmailedAt`, ключ `task:{id}` у черзі). Лист іде лише на підтверджену адресу або одразу після замовлення: зареєструватися можна з чужою адресою. Гостям і про знижку, яка вже не діє, не пишемо. Нова подія для завдань: `CheckTasks` в `AuthService`.
- **API-ключ доставки** лежить у `DeliveryMethod.Settings` і назовні не віддається: публічний API дає `{}`, адмінка бачить лише `hasApiKey`, журнал змін його маскує (`DeliverySettings`).
- **Фонові задачі**: `IBackgroundTaskRunner.Run(назва, sp => ...)`, власний scope і лог помилок. Голий `Task.Run` не використовувати.
- **Телефони** зберігаються лише як `+380XXXXXXXXX`: будь-який запис проходить через `PhoneNumber.Normalize`. Номер унікальний серед усіх користувачів і гостей, зайнятий номер дає 400 з поясненням.
- **ChatHub**: клієнт має доступ лише до власної розмови, адмін лише з правом `chats`.
- **Міграції**: написана вручну міграція без `[DbContext]` + `[Migration]` мовчки пропускається EF.

- **Одночасні запити**: перевірка й запис знижки, промокоду чи оплати йдуть в одній транзакції з `RowLock` (користувач → промокод → замовлення). `ExpectedTotal` у замовленні: сума, яку бачив покупець.
- **Межі даних покупця**: `BuyerData` (позиції, імена, тексти, фото, кількість дизайнів). Тіло запиту до 2 МБ, ендпоінти з фото мають `[RequestSizeLimit(BuyerData.PhotoBody)]`. `PageLimits` обрізає `pageSize` до 200.
- **Файли**: тип картинки визначає `ImageFile` за вмістом, SVG проходить через `SvgCleaner`, фото значка лише `data:image` або наше сховище.
- **Файли в чаті** (`ChatFile` список дозволених і розмір, `PrivateFiles`, поля `File*` у `ChatMessage`): лежать в окремому закритому бакеті `chat-files`, бо там списки дітей, а бакет із фото товарів відкритий усім. Адреси файлу немає, його віддає лише API: `GET /api/v1/chat/my/files/{messageId}` власнику розмови, `GET /api/v1/admin/chats/{id}/files/{messageId}` з правом `chats`. Надсилання: `POST` на ті самі адреси без `messageId`, multipart `file` + `text`. До 10 МБ файл, до 300 МБ розмова. У браузері відкриваються лише JPG, PNG і WebP, решта тільки завантажується. Не давати бакету публічного доступу.

## Резервні копії й нагляд

Щоденна копія бази, фото й налаштувань, листи про збої, кроки відновлення: `deploy/README.md`. Скрипти з `deploy/` копіюються на сервер вручну, деплой їх не оновлює.
У логи не писати пошту, телефон і токени покупців, лише ID.

## Конфігурація

- **БД** (dev): `Host=localhost;Port=5432;Database=vypusknyk_plus;Username=postgres;Password=postgres`
- **JWT**: `Jwt__Key`, 15 хв (user), 8 год (admin)
- **Admin**: `Admin:Email`, `Admin:Password`
- **CORS**: `Cors__AllowedOrigins`
- **MinIO**: `Minio__Endpoint`, `Minio__AccessKey`, `Minio__SecretKey`, `MINIO_PUBLIC_ENDPOINT`
- **Email__AdminPanelUrl**: URL адмін-панелі для посилань у сповіщеннях; у docker-compose = `ADMIN_URL`
- **Google__ClientId**: OAuth 2.0 Client ID (не використовується для верифікації — лише placeholder); env var `GOOGLE_CLIENT_ID` в `.env`
- **Порт**: `5272` (dev), `8080` (Docker)

## Команди

```bash
# Запуск
dotnet run --project src/VypusknykPlus.Api

# Міграції (з src/VypusknykPlus.Api щоб env vars завантажились)
cd src/VypusknykPlus.Api
dotnet ef migrations add <Name> --project ../VypusknykPlus.Application
dotnet ef database update --project ../VypusknykPlus.Application

# Docker (prod) — вручну, лише якщо GitHub Actions недоступний
docker buildx build --platform linux/amd64 -t stepll/vypusknyk-plus:latest --push .
# На сервері:
cd ~/vypusknyk-plus/prod && docker compose pull && docker compose up -d
docker logs prod-api-1 --tail 50
```

## Деплой

**Автоматично:** push у `main` запускає GitHub Actions (`.github/workflows/deploy.yml`): тести → Docker Hub → SSH на сервер → `docker compose` для `api`. Push у `staging` так само оновлює staging. Гілки лише проходять CI, тому ризиковані зміни роби в гілці.

- Сервер: `vmi3229320` (IP: `75.119.152.4`), Contabo VPS
- Docker Compose: api + db (PostgreSQL) + minio
- **Автоміграції**: `MigrateAsync()` в `Program.cs` при старті
- Адреси: магазин `https://vypusk.com.ua`, адмінка `https://admin.vypusk.com.ua`, API `https://api.vypusk.com.ua`. Стара адреса API `75.119.152.4.sslip.io` вимкнена 30.12.2026 (відповідь 410), nginx лише перенаправляє з неї `/storage/` на новий домен, для старих посилань на картинки
- **Cloudflare** (з 30.12.2026): DNS домену `vypusk.com.ua` в акаунті Cloudflare власника, реєстратор HOSTiQ. Через Cloudflare йде лише `api` (Proxied), магазин і адмінка напряму на Vercel (DNS only). Справжню адресу покупця nginx бере з `CF-Connecting-IP` лише від адрес Cloudflare (`snippets/cloudflare-real-ip.conf`, список із cloudflare.com/ips): без цього ліміт запитів рахував би всіх за одного. SSL «Full (strict)». Browser Integrity Check вимкнено, Security Level найнижчий, Bot Fight Mode не вмикати: інакше блокуються AI-помічники на `/mcp`.
- **Docker Hub**: сервер входить токеном `vps` (лише читання), тож образ може бути приватним
- Nginx: `sites-available/vypusknyk`, спільні правила обох адрес у `snippets/vypusknyk-api.conf`, окремий сертифікат на кожну адресу. Reverse proxy + HTTPS, `client_max_body_size 15m`, `/storage/` → MinIO :9000 (лише читання: `limit_except GET`, API пише в MinIO напряму). Порти 8080, 9000, 9001 відкриті лише для 127.0.0.1, nginx передає `X-Forwarded-For $remote_addr` (за ним рахується ліміт). Вхід на сервер тільки за SSH-ключем, працює fail2ban. Консоль MinIO: `ssh -L 9001:127.0.0.1:9001`. Образ MinIO з Docker Hub прибрали, копія лежить у /root на сервері

**Скинути БД на сервері:**
```bash
docker stop prod-api-1
docker exec prod-db-1 psql -U postgres -c "DROP DATABASE vypusknyk_plus;"
docker exec prod-db-1 psql -U postgres -c "CREATE DATABASE vypusknyk_plus;"
docker start prod-api-1
```

## TODO

- [ ] CORS: додати admin Vercel URL до `Cors:AllowedOrigins`
- [ ] Домен: купити домен, оновити Nginx + Let's Encrypt
- [ ] Зображення продуктів: завантажити реальні фото через admin panel
