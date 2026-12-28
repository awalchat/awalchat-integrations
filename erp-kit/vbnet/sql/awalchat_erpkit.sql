/*
  AwalChat ERP kit — tables inside the ERP database (SQL Server 2012+).
  Method 1 (direct template send): one setting per operation + branch + recipient type, custom fields, send log.
  Method 2 (invoices): one AwalChat "ERP & invoices" setting per operation; the ERP keeps its integration_uuid.
  Run once. Safe to re-run (creates only what is missing).
*/

IF OBJECT_ID('dbo.AwalChatConnection') IS NULL
CREATE TABLE dbo.AwalChatConnection (
    Id              INT           NOT NULL CONSTRAINT PK_AwalChatConnection PRIMARY KEY DEFAULT 1 CHECK (Id = 1),
    BaseUrl         NVARCHAR(200) NOT NULL DEFAULT N'https://api.awalchat.com/api/developer',
    AuthMode        NVARCHAR(10)  NOT NULL DEFAULT N'api_key',   -- api_key | hmac
    SecretsBlob     VARBINARY(MAX) NULL,                          -- api key / hmac values, encrypted (DPAPI) by the app
    UpdatedAt       DATETIME2     NOT NULL DEFAULT SYSUTCDATETIME()
);
GO

-- Operations that can send a template, and their ready fields (extend freely).
IF OBJECT_ID('dbo.AwalChatOperations') IS NULL
CREATE TABLE dbo.AwalChatOperations (
    Code            NVARCHAR(50)  NOT NULL CONSTRAINT PK_AwalChatOperations PRIMARY KEY,
    Name            NVARCHAR(100) NOT NULL,
    SortOrder       INT           NOT NULL DEFAULT 0
);
GO

IF OBJECT_ID('dbo.AwalChatOperationFields') IS NULL
CREATE TABLE dbo.AwalChatOperationFields (
    OperationCode   NVARCHAR(50)  NOT NULL REFERENCES dbo.AwalChatOperations(Code),
    FieldKey        NVARCHAR(50)  NOT NULL,
    Label           NVARCHAR(100) NOT NULL,
    SortOrder       INT           NOT NULL DEFAULT 0,
    CONSTRAINT PK_AwalChatOperationFields PRIMARY KEY (OperationCode, FieldKey)
);
GO

-- Method 1: the setting of one operation (+ branch, + recipient type).
IF OBJECT_ID('dbo.AwalChatTemplateSettings') IS NULL
CREATE TABLE dbo.AwalChatTemplateSettings (
    Id                   INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AwalChatTemplateSettings PRIMARY KEY,
    OperationCode        NVARCHAR(50)  NOT NULL REFERENCES dbo.AwalChatOperations(Code),
    BranchId             NVARCHAR(50)  NULL,                  -- NULL = every branch (general setting)
    RecipientType        NVARCHAR(20)  NOT NULL DEFAULT N'customer', -- customer | employee
    IsEnabled            BIT           NOT NULL DEFAULT 1,
    TemplateName         NVARCHAR(128) NOT NULL,
    Language             NVARCHAR(32)  NOT NULL,
    Category             NVARCHAR(30)  NULL,
    ParameterFormat      NVARCHAR(20)  NULL,                  -- POSITIONAL | NAMED
    AccountName          NVARCHAR(200) NULL,                  -- the template's WhatsApp account (shown with it)
    PhoneNumberId        NVARCHAR(64)  NOT NULL,              -- a number of that account
    LinePhone            NVARCHAR(32)  NULL,
    DeliveryMode         NVARCHAR(20)  NULL,                  -- NULL | direct_send
    RecipientJson        NVARCHAR(MAX) NOT NULL,              -- {"phone": spec, "name": spec|null}
    MappingJson          NVARCHAR(MAX) NOT NULL,              -- {"header": spec|null, "body": [...], "buttons": [...]}
    TemplateSnapshotJson NVARCHAR(MAX) NULL,                  -- the template when saved (detect changes)
    UpdatedAt            DATETIME2     NOT NULL DEFAULT SYSUTCDATETIME(),
    UpdatedBy            NVARCHAR(100) NULL,
    BranchKey AS ISNULL(BranchId, N'*') PERSISTED,
    CONSTRAINT UQ_AwalChatTemplateSettings UNIQUE (OperationCode, BranchKey, RecipientType)
);
GO

-- Fields the user adds for mapping.
IF OBJECT_ID('dbo.AwalChatCustomFields') IS NULL
CREATE TABLE dbo.AwalChatCustomFields (
    Id              INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AwalChatCustomFields PRIMARY KEY,
    FieldKey        NVARCHAR(50)  NOT NULL,
    Label           NVARCHAR(100) NOT NULL,
    OperationCode   NVARCHAR(50)  NULL,                       -- NULL = every operation
    SourceKind      NVARCHAR(10)  NOT NULL DEFAULT N'column', -- column | sql | fixed
    SourcePath      NVARCHAR(MAX) NOT NULL,                   -- column key, SELECT with @field parameters, or the constant
    Format          NVARCHAR(10)  NOT NULL DEFAULT N'text',   -- text | number | money | date | template
    FormatPattern   NVARCHAR(100) NULL,
    OperationKey AS ISNULL(OperationCode, N'*') PERSISTED,
    CONSTRAINT UQ_AwalChatCustomFields UNIQUE (FieldKey, OperationKey)
);
GO

-- Every send attempt; one row per document and recipient (no double send).
IF OBJECT_ID('dbo.AwalChatSendLog') IS NULL
CREATE TABLE dbo.AwalChatSendLog (
    Id              BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AwalChatSendLog PRIMARY KEY,
    OperationCode   NVARCHAR(50)  NOT NULL,
    DocumentId      NVARCHAR(64)  NOT NULL,
    BranchId        NVARCHAR(50)  NULL,
    RecipientPhone  NVARCHAR(20)  NOT NULL,
    SettingId       INT           NULL,
    Method          NVARCHAR(10)  NOT NULL DEFAULT N'template', -- template | invoice
    Uuid            NVARCHAR(64)  NULL,
    Status          NVARCHAR(20)  NOT NULL,                      -- pending | sent | duplicate | failed | skipped
    HttpStatus      INT           NULL,
    Wamid           NVARCHAR(128) NULL,
    CorrelationId   NVARCHAR(64)  NULL,
    ErrorCode       NVARCHAR(64)  NULL,
    ErrorMessage    NVARCHAR(1000) NULL,
    Attempts        INT           NOT NULL DEFAULT 0,
    CreatedAt       DATETIME2     NOT NULL DEFAULT SYSUTCDATETIME(),
    UpdatedAt       DATETIME2     NOT NULL DEFAULT SYSUTCDATETIME(),
    CONSTRAINT UQ_AwalChatSendLog UNIQUE (OperationCode, DocumentId, RecipientPhone)
);
GO

-- Method 2: which AwalChat "ERP & invoices" setting each operation (and branch) uses.
IF OBJECT_ID('dbo.AwalChatInvoiceRoutes') IS NULL
CREATE TABLE dbo.AwalChatInvoiceRoutes (
    Id              INT IDENTITY(1,1) NOT NULL CONSTRAINT PK_AwalChatInvoiceRoutes PRIMARY KEY,
    OperationCode   NVARCHAR(50)  NOT NULL REFERENCES dbo.AwalChatOperations(Code),
    BranchId        NVARCHAR(50)  NULL,
    IntegrationUuid NVARCHAR(64)  NOT NULL,
    BranchKey AS ISNULL(BranchId, N'*') PERSISTED,
    CONSTRAINT UQ_AwalChatInvoiceRoutes UNIQUE (OperationCode, BranchKey)
);
GO

-- Starting operations and ready fields (rename / add to match your ERP).
MERGE dbo.AwalChatOperations AS t
USING (VALUES
    (N'sales_invoice',   N'فاتورة مبيعات', 1),
    (N'receipt_voucher', N'سند قبض',       2),
    (N'payment_voucher', N'سند صرف',       3),
    (N'sales_return',    N'مرتجع مبيعات',  4),
    (N'employee_notice', N'إشعار موظف',    5)
) AS s (Code, Name, SortOrder)
ON t.Code = s.Code
WHEN NOT MATCHED THEN INSERT (Code, Name, SortOrder) VALUES (s.Code, s.Name, s.SortOrder);
GO

MERGE dbo.AwalChatOperationFields AS t
USING (VALUES
    (N'sales_invoice', N'customer_phone', N'جوال العميل', 1), (N'sales_invoice', N'customer_name', N'اسم العميل', 2),
    (N'sales_invoice', N'invoice_number', N'رقم الفاتورة', 3), (N'sales_invoice', N'invoice_date', N'تاريخ الفاتورة', 4),
    (N'sales_invoice', N'invoice_total', N'إجمالي الفاتورة', 5), (N'sales_invoice', N'invoice_pdf_url', N'رابط PDF الفاتورة', 6),
    (N'sales_invoice', N'invoice_token', N'رمز رابط الفاتورة', 7), (N'sales_invoice', N'branch_name', N'اسم الفرع', 8),
    (N'receipt_voucher', N'customer_phone', N'جوال العميل', 1), (N'receipt_voucher', N'customer_name', N'اسم العميل', 2),
    (N'receipt_voucher', N'voucher_number', N'رقم السند', 3), (N'receipt_voucher', N'voucher_date', N'تاريخ السند', 4),
    (N'receipt_voucher', N'amount', N'المبلغ', 5),
    (N'payment_voucher', N'customer_phone', N'جوال المستفيد', 1), (N'payment_voucher', N'customer_name', N'اسم المستفيد', 2),
    (N'payment_voucher', N'voucher_number', N'رقم السند', 3), (N'payment_voucher', N'amount', N'المبلغ', 4),
    (N'sales_return', N'customer_phone', N'جوال العميل', 1), (N'sales_return', N'customer_name', N'اسم العميل', 2),
    (N'sales_return', N'return_number', N'رقم المرتجع', 3), (N'sales_return', N'return_total', N'قيمة المرتجع', 4),
    (N'employee_notice', N'employee_phone', N'جوال الموظف', 1), (N'employee_notice', N'employee_name', N'اسم الموظف', 2),
    (N'employee_notice', N'notice_title', N'عنوان الإشعار', 3), (N'employee_notice', N'notice_text', N'نص الإشعار', 4)
) AS s (OperationCode, FieldKey, Label, SortOrder)
ON t.OperationCode = s.OperationCode AND t.FieldKey = s.FieldKey
WHEN NOT MATCHED THEN INSERT (OperationCode, FieldKey, Label, SortOrder) VALUES (s.OperationCode, s.FieldKey, s.Label, s.SortOrder);
GO
