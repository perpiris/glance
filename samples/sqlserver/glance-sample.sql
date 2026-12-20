-- GlanceSample: a SQL Server sample database for Glance development and the SQL Server provider tests.
-- It uses the main SQL Server features: schemas, many data types, keys, constraints, computed columns,
-- indexes, an indexed view, functions, procedures, triggers, a sequence, a synonym, user-defined types,
-- a temporal table, dynamic data masking, extended properties and a read-only login for agents.
-- All data is generated from fixed rules (no NEWID or RAND), so the row counts and values are the same each time.
--
-- WARNING: this script drops the database GlanceSample and creates it again.

SET NOCOUNT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
GO

IF DB_ID(N'GlanceSample') IS NOT NULL
BEGIN
    ALTER DATABASE GlanceSample SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
    DROP DATABASE GlanceSample;
END;
GO

CREATE DATABASE GlanceSample;
GO

USE GlanceSample;
GO

-- Schemas -------------------------------------------------------------------------------------------------

CREATE SCHEMA hr;
GO
CREATE SCHEMA inventory;
GO
CREATE SCHEMA sales;
GO

-- User-defined types and a sequence -------------------------------------------------------------------------

CREATE TYPE dbo.Email FROM nvarchar(254) NOT NULL;
GO

CREATE TYPE sales.OrderLineList AS TABLE
(
    ProductId int NOT NULL PRIMARY KEY,
    Quantity  int NOT NULL CHECK (Quantity > 0)
);
GO

CREATE SEQUENCE sales.InvoiceNumber AS int START WITH 100001 INCREMENT BY 1;
GO

-- hr ---------------------------------------------------------------------------------------------------------

CREATE TABLE hr.Departments
(
    DepartmentId int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Departments PRIMARY KEY,
    Name         nvarchar(100) NOT NULL CONSTRAINT UQ_Departments_Name UNIQUE,
    CreatedAt    datetime2(0) NOT NULL CONSTRAINT DF_Departments_CreatedAt DEFAULT ('2026-01-01')
);
GO

-- A system-versioned temporal table with a self-reference, a hierarchyid and a computed column.
CREATE TABLE hr.Employees
(
    EmployeeId   int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Employees PRIMARY KEY,
    FirstName    nvarchar(100) NOT NULL,
    LastName     nvarchar(100) NOT NULL,
    FullName     AS (FirstName + N' ' + LastName),
    Email        dbo.Email CONSTRAINT UQ_Employees_Email UNIQUE,
    DepartmentId int NOT NULL CONSTRAINT FK_Employees_Departments REFERENCES hr.Departments (DepartmentId),
    ManagerId    int NULL CONSTRAINT FK_Employees_Manager REFERENCES hr.Employees (EmployeeId),
    OrgNode      hierarchyid NULL,
    HireDate     date NOT NULL,
    Salary       decimal(10, 2) NOT NULL CONSTRAINT CK_Employees_Salary CHECK (Salary > 0),
    IsActive     bit NOT NULL CONSTRAINT DF_Employees_IsActive DEFAULT (1),
    ValidFrom    datetime2(7) GENERATED ALWAYS AS ROW START HIDDEN NOT NULL,
    ValidTo      datetime2(7) GENERATED ALWAYS AS ROW END HIDDEN NOT NULL,
    PERIOD FOR SYSTEM_TIME (ValidFrom, ValidTo)
)
WITH (SYSTEM_VERSIONING = ON (HISTORY_TABLE = hr.EmployeesHistory));
GO

CREATE INDEX IX_Employees_DepartmentId ON hr.Employees (DepartmentId);
GO

-- inventory --------------------------------------------------------------------------------------------------

CREATE TABLE inventory.Categories
(
    CategoryId       smallint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Categories PRIMARY KEY,
    ParentCategoryId smallint NULL CONSTRAINT FK_Categories_Parent REFERENCES inventory.Categories (CategoryId),
    Name             nvarchar(100) NOT NULL,
    Slug             varchar(100) NOT NULL CONSTRAINT UQ_Categories_Slug UNIQUE
);
GO

CREATE TABLE inventory.Products
(
    ProductId    int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Products PRIMARY KEY,
    Sku          char(12) NOT NULL CONSTRAINT UQ_Products_Sku UNIQUE,
    Name         nvarchar(200) NOT NULL,
    CategoryId   smallint NOT NULL CONSTRAINT FK_Products_Categories REFERENCES inventory.Categories (CategoryId),
    Price        money NOT NULL CONSTRAINT CK_Products_Price CHECK (Price >= 0),
    Cost         decimal(19, 4) NOT NULL,
    Margin       AS (Price - Cost) PERSISTED,
    WeightKg     real NULL,
    Rating       float NULL,
    Tags         nvarchar(max) NULL CONSTRAINT CK_Products_Tags CHECK (ISJSON(Tags) = 1),
    Attributes   xml NULL,
    Discontinued bit NOT NULL CONSTRAINT DF_Products_Discontinued DEFAULT (0),
    RowGuid      uniqueidentifier ROWGUIDCOL NOT NULL CONSTRAINT DF_Products_RowGuid DEFAULT (NEWSEQUENTIALID()),
    RowVer       rowversion NOT NULL,
    CreatedAt    datetimeoffset(3) NOT NULL CONSTRAINT DF_Products_CreatedAt DEFAULT ('2026-01-01T00:00:00+02:00')
);
GO

CREATE INDEX IX_Products_CategoryId ON inventory.Products (CategoryId) INCLUDE (Name, Price);
CREATE INDEX IX_Products_Active ON inventory.Products (Name) WHERE Discontinued = 0;
GO

CREATE TABLE inventory.Warehouses
(
    WarehouseCode char(3) NOT NULL CONSTRAINT PK_Warehouses PRIMARY KEY,
    Name          nvarchar(100) NOT NULL,
    Location      geography NULL
);
GO

-- A composite primary key and a cascading foreign key.
CREATE TABLE inventory.Stock
(
    ProductId     int NOT NULL CONSTRAINT FK_Stock_Products REFERENCES inventory.Products (ProductId) ON DELETE CASCADE,
    WarehouseCode char(3) NOT NULL CONSTRAINT FK_Stock_Warehouses REFERENCES inventory.Warehouses (WarehouseCode),
    Quantity      int NOT NULL CONSTRAINT CK_Stock_Quantity CHECK (Quantity >= 0),
    CONSTRAINT PK_Stock PRIMARY KEY (ProductId, WarehouseCode)
);
GO

-- sales ------------------------------------------------------------------------------------------------------

-- Dynamic data masking on Email and Phone: a user without UNMASK, for example glance_agent, sees masked values.
CREATE TABLE sales.Customers
(
    CustomerId  int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Customers PRIMARY KEY,
    Name        nvarchar(200) NOT NULL,
    Email       dbo.Email MASKED WITH (FUNCTION = 'email()') CONSTRAINT UQ_Customers_Email UNIQUE,
    Phone       varchar(30) MASKED WITH (FUNCTION = 'partial(0, "XXX-XXX-", 4)') NULL,
    Country     char(2) NOT NULL,
    LoyaltyCode varchar(20) SPARSE NULL,
    CreatedAt   datetime2(3) NOT NULL CONSTRAINT DF_Customers_CreatedAt DEFAULT ('2026-01-01')
);
GO

CREATE TABLE sales.Orders
(
    OrderId       bigint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_Orders PRIMARY KEY,
    InvoiceNumber int NOT NULL CONSTRAINT DF_Orders_InvoiceNumber DEFAULT (NEXT VALUE FOR sales.InvoiceNumber)
                      CONSTRAINT UQ_Orders_InvoiceNumber UNIQUE,
    CustomerId    int NOT NULL CONSTRAINT FK_Orders_Customers REFERENCES sales.Customers (CustomerId),
    EmployeeId    int NULL CONSTRAINT FK_Orders_Employees REFERENCES hr.Employees (EmployeeId) ON DELETE SET NULL,
    OrderDate     datetime2(0) NOT NULL,
    Status        varchar(20) NOT NULL CONSTRAINT CK_Orders_Status CHECK (Status IN ('New', 'Paid', 'Shipped', 'Cancelled')),
    ShippedAt     datetime NULL,
    Total         money NOT NULL CONSTRAINT DF_Orders_Total DEFAULT (0),
    CONSTRAINT CK_Orders_Shipped CHECK (Status <> 'Shipped' OR ShippedAt IS NOT NULL)
);
GO

CREATE INDEX IX_Orders_Customer_Date ON sales.Orders (CustomerId, OrderDate DESC);
GO

CREATE TABLE sales.OrderLines
(
    OrderId    bigint NOT NULL CONSTRAINT FK_OrderLines_Orders REFERENCES sales.Orders (OrderId) ON DELETE CASCADE,
    LineNumber smallint NOT NULL,
    ProductId  int NOT NULL CONSTRAINT FK_OrderLines_Products REFERENCES inventory.Products (ProductId),
    Quantity   int NOT NULL CONSTRAINT CK_OrderLines_Quantity CHECK (Quantity > 0),
    UnitPrice  money NOT NULL,
    Discount   decimal(4, 3) NOT NULL CONSTRAINT DF_OrderLines_Discount DEFAULT (0)
                   CONSTRAINT CK_OrderLines_Discount CHECK (Discount BETWEEN 0 AND 1),
    LineTotal  AS (CAST(Quantity * UnitPrice * (1 - Discount) AS decimal(19, 4))),
    CONSTRAINT PK_OrderLines PRIMARY KEY (OrderId, LineNumber)
);
GO

CREATE INDEX IX_OrderLines_ProductId ON sales.OrderLines (ProductId);
GO

-- dbo --------------------------------------------------------------------------------------------------------

-- 100,000 rows for the paging and grid tests, with a nonclustered columnstore index.
CREATE TABLE dbo.AppEvents
(
    EventId    bigint IDENTITY(1, 1) NOT NULL CONSTRAINT PK_AppEvents PRIMARY KEY,
    OccurredAt datetime2(3) NOT NULL,
    Level      tinyint NOT NULL,
    Source     varchar(50) NOT NULL,
    Message    nvarchar(400) NOT NULL,
    Payload    nvarchar(max) NULL,
    Duration   time(3) NOT NULL
);
GO

CREATE NONCLUSTERED COLUMNSTORE INDEX CCI_AppEvents ON dbo.AppEvents (OccurredAt, Level, Source);
GO

-- 1 column for each data type. Row 1 has typical values, row 2 has extreme values, row 3 has NULL values.
CREATE TABLE dbo.TypeSamples
(
    Id                 int IDENTITY(1, 1) NOT NULL CONSTRAINT PK_TypeSamples PRIMARY KEY,
    BigIntValue        bigint NULL,
    IntValue           int NULL,
    SmallIntValue      smallint NULL,
    TinyIntValue       tinyint NULL,
    BitValue           bit NULL,
    DecimalValue       decimal(38, 10) NULL,
    NumericValue       numeric(9, 2) NULL,
    MoneyValue         money NULL,
    SmallMoneyValue    smallmoney NULL,
    FloatValue         float NULL,
    RealValue          real NULL,
    DateValue          date NULL,
    TimeValue          time(7) NULL,
    DateTimeValue      datetime NULL,
    DateTime2Value     datetime2(7) NULL,
    SmallDateTimeValue smalldatetime NULL,
    DateTimeOffsetValue datetimeoffset(7) NULL,
    CharValue          char(10) NULL,
    VarCharValue       varchar(50) NULL,
    VarCharMaxValue    varchar(max) NULL,
    NCharValue         nchar(10) NULL,
    NVarCharValue      nvarchar(50) NULL,
    NVarCharMaxValue   nvarchar(max) NULL,
    BinaryValue        binary(8) NULL,
    VarBinaryValue     varbinary(50) NULL,
    VarBinaryMaxValue  varbinary(max) NULL,
    GuidValue          uniqueidentifier NULL,
    XmlValue           xml NULL,
    JsonValue          json NULL,
    VectorValue        vector(3) NULL,
    VariantValue       sql_variant NULL,
    HierarchyIdValue   hierarchyid NULL,
    GeographyValue     geography NULL,
    GeometryValue      geometry NULL,
    RowVersionValue    rowversion NOT NULL
);
GO

-- Names that need quoting: spaces, a keyword, a semicolon, a closing bracket and non-ASCII letters. No primary key (a heap).
CREATE TABLE dbo.[Odd Names]
(
    [Column With Spaces] int NULL,
    [select]             nvarchar(20) NULL,
    [semi;colon]         int NULL,
    [bracket]]s]         int NULL,
    [ünïcödé]            nvarchar(20) NULL
);
GO

CREATE SYNONYM dbo.Products FOR inventory.Products;
GO

-- Functions --------------------------------------------------------------------------------------------------

CREATE FUNCTION inventory.fnPriceWithTax (@Price money, @TaxRate decimal(5, 4) = 0.24)
RETURNS money
WITH SCHEMABINDING
AS
BEGIN
    RETURN ROUND(@Price * (1 + @TaxRate), 2);
END;
GO

CREATE FUNCTION sales.fnCustomerOrders (@CustomerId int)
RETURNS TABLE
AS
RETURN
(
    SELECT o.OrderId, o.OrderDate, o.Status, o.Total, COUNT(l.LineNumber) AS LineCount
    FROM sales.Orders AS o
    LEFT JOIN sales.OrderLines AS l ON l.OrderId = o.OrderId
    WHERE o.CustomerId = @CustomerId
    GROUP BY o.OrderId, o.OrderDate, o.Status, o.Total
);
GO

CREATE FUNCTION hr.fnReportingChain (@EmployeeId int)
RETURNS @Chain TABLE
(
    Level      int NOT NULL,
    EmployeeId int NOT NULL,
    FullName   nvarchar(201) NOT NULL
)
AS
BEGIN
    DECLARE @Level int = 0;
    DECLARE @Current int = @EmployeeId;
    WHILE @Current IS NOT NULL
    BEGIN
        INSERT INTO @Chain (Level, EmployeeId, FullName)
        SELECT @Level, EmployeeId, FullName FROM hr.Employees WHERE EmployeeId = @Current;
        SET @Current = (SELECT ManagerId FROM hr.Employees WHERE EmployeeId = @Current);
        SET @Level += 1;
    END;
    RETURN;
END;
GO

-- Views ------------------------------------------------------------------------------------------------------

CREATE VIEW sales.vOrderSummary
AS
SELECT o.OrderId, o.InvoiceNumber, o.OrderDate, o.Status, c.Name AS CustomerName, c.Country, o.Total,
       e.FirstName + N' ' + e.LastName AS SalesRep
FROM sales.Orders AS o
JOIN sales.Customers AS c ON c.CustomerId = o.CustomerId
LEFT JOIN hr.Employees AS e ON e.EmployeeId = o.EmployeeId;
GO

-- An indexed view.
CREATE VIEW inventory.vProductStock
WITH SCHEMABINDING
AS
SELECT s.ProductId, SUM(s.Quantity) AS TotalQuantity, COUNT_BIG(*) AS WarehouseCount
FROM inventory.Stock AS s
GROUP BY s.ProductId;
GO

CREATE UNIQUE CLUSTERED INDEX IX_vProductStock ON inventory.vProductStock (ProductId);
GO

CREATE VIEW hr.vActiveEmployees
AS
SELECT EmployeeId, FullName, Email, DepartmentId, HireDate
FROM hr.Employees
WHERE IsActive = 1;
GO

-- Triggers ---------------------------------------------------------------------------------------------------

CREATE TRIGGER sales.trg_OrderLines_Total ON sales.OrderLines
AFTER INSERT, UPDATE, DELETE
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE o
    SET Total = ISNULL((SELECT SUM(l.LineTotal) FROM sales.OrderLines AS l WHERE l.OrderId = o.OrderId), 0)
    FROM sales.Orders AS o
    WHERE o.OrderId IN (SELECT OrderId FROM inserted UNION SELECT OrderId FROM deleted);
END;
GO

-- A DELETE on the view makes the employee inactive and keeps the row.
CREATE TRIGGER hr.trg_vActiveEmployees_Delete ON hr.vActiveEmployees
INSTEAD OF DELETE
AS
BEGIN
    SET NOCOUNT ON;
    UPDATE hr.Employees SET IsActive = 0 WHERE EmployeeId IN (SELECT EmployeeId FROM deleted);
END;
GO

-- Procedures -------------------------------------------------------------------------------------------------

CREATE PROCEDURE sales.usp_PlaceOrder
    @CustomerId int,
    @Lines sales.OrderLineList READONLY,
    @OrderId bigint OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;
    IF NOT EXISTS (SELECT 1 FROM @Lines)
    BEGIN
        THROW 50010, N'An order needs at least 1 line.', 1;
    END;

    BEGIN TRANSACTION;
    INSERT INTO sales.Orders (CustomerId, OrderDate, Status) VALUES (@CustomerId, SYSUTCDATETIME(), 'New');
    SET @OrderId = SCOPE_IDENTITY();
    INSERT INTO sales.OrderLines (OrderId, LineNumber, ProductId, Quantity, UnitPrice)
    SELECT @OrderId, ROW_NUMBER() OVER (ORDER BY l.ProductId), l.ProductId, l.Quantity, p.Price
    FROM @Lines AS l
    JOIN inventory.Products AS p ON p.ProductId = l.ProductId;
    COMMIT TRANSACTION;

    PRINT CONCAT(N'Order ', @OrderId, N' placed.');
END;
GO

-- 2 result sets and 2 messages.
CREATE PROCEDURE sales.usp_CustomerReport
    @CustomerId int
AS
BEGIN
    SET NOCOUNT ON;
    PRINT N'Customer report started.';
    SELECT CustomerId, Name, Email, Country FROM sales.Customers WHERE CustomerId = @CustomerId;
    SELECT OrderId, OrderDate, Status, Total FROM sales.Orders WHERE CustomerId = @CustomerId ORDER BY OrderDate DESC;
    DECLARE @Count int = @@ROWCOUNT;
    RAISERROR (N'%d orders found.', 0, 1, @Count) WITH NOWAIT;
END;
GO

CREATE PROCEDURE dbo.usp_Fail
AS
BEGIN
    THROW 50001, N'This procedure always fails. Use it to test errors.', 1;
END;
GO

-- Waits, then returns 1 row. Use it to test cancel and timeouts.
CREATE PROCEDURE dbo.usp_Slow
    @Seconds int = 5
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @Delay char(8) = CONVERT(char(8), DATEADD(SECOND, @Seconds, 0), 108);
    WAITFOR DELAY @Delay;
    SELECT @Seconds AS WaitedSeconds;
END;
GO

-- Data -------------------------------------------------------------------------------------------------------

INSERT INTO hr.Departments (Name)
VALUES (N'Management'), (N'Sales'), (N'Warehouse'), (N'Engineering'), (N'Support');

INSERT INTO hr.Employees (FirstName, LastName, Email, DepartmentId, ManagerId, OrgNode, HireDate, Salary)
VALUES
    (N'Eleni',    N'Papadopoulou', N'eleni@glance.example',    1, NULL, '/',       '2018-03-01', 9500.00),
    (N'Nikos',    N'Georgiou',     N'nikos@glance.example',    2, 1,    '/1/',     '2019-06-15', 6200.00),
    (N'Maria',    N'Ioannou',      N'maria@glance.example',    3, 1,    '/2/',     '2019-09-01', 5800.00),
    (N'Dimitris', N'Konstantinou', N'dimitris@glance.example', 4, 1,    '/3/',     '2020-01-10', 7400.00),
    (N'Sofia',    N'Nikolaou',     N'sofia@glance.example',    2, 2,    '/1/1/',   '2021-04-20', 3900.00),
    (N'Giorgos',  N'Pappas',       N'giorgos@glance.example',  2, 2,    '/1/2/',   '2021-11-02', 3750.00),
    (N'Anna',     N'Vlachou',      N'anna@glance.example',     3, 3,    '/2/1/',   '2022-02-14', 2900.00),
    (N'Kostas',   N'Dimitriou',    N'kostas@glance.example',   4, 4,    '/3/1/',   '2022-05-30', 5100.00),
    (N'Ioanna',   N'Antoniou',     N'ioanna@glance.example',   4, 8,    '/3/1/1/', '2023-08-01', 4300.00),
    (N'Petros',   N'Christou',     N'petros@glance.example',   5, 1,    '/4/',     '2023-10-16', 4100.00),
    (N'Katerina', N'Michailidou',  N'katerina@glance.example', 5, 10,   '/4/1/',   '2024-03-04', 2700.00),
    (N'Yannis',   N'Alexiou',      N'yannis@glance.example',   2, 2,    '/1/3/',   '2025-01-07', 3500.00);

-- A salary raise, so the history table has rows.
UPDATE hr.Employees SET Salary = Salary * 1.05 WHERE DepartmentId = 2;
-- An employee who left.
UPDATE hr.Employees SET IsActive = 0 WHERE EmployeeId = 6;

INSERT INTO inventory.Categories (ParentCategoryId, Name, Slug)
VALUES
    (NULL, N'Books', 'books'), (NULL, N'Electronics', 'electronics'), (NULL, N'Home', 'home'),
    (1, N'Fiction', 'books-fiction'), (1, N'Science', 'books-science'),
    (2, N'Audio', 'electronics-audio'), (2, N'Computers', 'electronics-computers'),
    (3, N'Kitchen', 'home-kitchen');

WITH n AS (SELECT TOP (40) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects)
INSERT INTO inventory.Products (Sku, Name, CategoryId, Price, Cost, WeightKg, Rating, Tags, Attributes, Discontinued)
SELECT
    CONCAT('GL-', RIGHT(CONCAT('000000000', i), 9)),
    CONCAT(CHOOSE(1 + i % 5, N'Novel', N'Guide', N'Speaker', N'Laptop', N'Pan'), N' ', i),
    4 + i % 5,
    CAST(5 + (i * 37) % 200 + 0.99 AS money),
    CAST((5 + (i * 37) % 200 + 0.99) * 0.6 AS decimal(19, 4)),
    i * 0.25,
    CASE WHEN i % 7 = 0 THEN NULL ELSE i % 5 + 0.5 END,
    CASE WHEN i % 4 = 0 THEN NULL ELSE CONCAT(N'["tag', i % 3, N'", "sample"]') END,
    CASE WHEN i % 3 = 0 THEN CAST(CONCAT(N'<attributes><color>', CHOOSE(1 + i % 3, N'red', N'blue', N'black'),
        N'</color><size>', i % 4, N'</size></attributes>') AS xml) END,
    CASE WHEN i % 10 = 0 THEN 1 ELSE 0 END
FROM n;

INSERT INTO inventory.Warehouses (WarehouseCode, Name, Location)
VALUES
    ('ATH', N'Athens', geography::Point(37.9838, 23.7275, 4326)),
    ('THE', N'Thessaloniki', geography::Point(40.6401, 22.9444, 4326)),
    ('LON', N'London', NULL);

INSERT INTO inventory.Stock (ProductId, WarehouseCode, Quantity)
SELECT p.ProductId, w.WarehouseCode, (p.ProductId * 13 + ASCII(w.WarehouseCode)) % 100
FROM inventory.Products AS p
CROSS JOIN inventory.Warehouses AS w
WHERE NOT (w.WarehouseCode = 'LON' AND p.ProductId % 2 = 0);

WITH n AS (SELECT TOP (200) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects)
INSERT INTO sales.Customers (Name, Email, Phone, Country, LoyaltyCode)
SELECT
    CONCAT(N'Customer ', i),
    CONCAT(N'customer', i, N'@example.com'),
    CASE WHEN i % 5 = 0 THEN NULL ELSE CONCAT('+30 210 ', RIGHT(CONCAT('0000000', i * 7919), 7)) END,
    CHOOSE(1 + i % 6, 'GR', 'GB', 'DE', 'FR', 'US', 'IT'),
    CASE WHEN i % 10 = 0 THEN CONCAT('LOYAL-', i) END
FROM n;

WITH n AS (SELECT TOP (2000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b)
INSERT INTO sales.Orders (CustomerId, EmployeeId, OrderDate, Status, ShippedAt)
SELECT
    1 + i % 200,
    CASE WHEN i % 9 = 0 THEN NULL ELSE CHOOSE(1 + i % 4, 2, 5, 6, 12) END,
    DATEADD(HOUR, -3 * i, CAST('2026-12-01' AS datetime2(0))),
    CHOOSE(1 + i % 4, 'New', 'Paid', 'Shipped', 'Cancelled'),
    CASE WHEN i % 4 = 2 THEN DATEADD(HOUR, 24 - 3 * i, CAST('2026-12-01' AS datetime)) END
FROM n;

-- 1 to 4 lines for each order: 5,000 lines in all. The trigger sets sales.Orders.Total.
WITH lines AS (SELECT LineNumber FROM (VALUES (1), (2), (3), (4)) AS v (LineNumber))
INSERT INTO sales.OrderLines (OrderId, LineNumber, ProductId, Quantity, UnitPrice, Discount)
SELECT
    o.OrderId,
    l.LineNumber,
    p.ProductId,
    1 + (o.OrderId + l.LineNumber) % 5,
    p.Price,
    CASE WHEN l.LineNumber = 1 AND o.OrderId % 5 = 0 THEN 0.1 ELSE 0 END
FROM sales.Orders AS o
JOIN lines AS l ON l.LineNumber <= 1 + o.OrderId % 4
JOIN inventory.Products AS p ON p.ProductId = 1 + (o.OrderId * 7 + l.LineNumber * 3) % 40;

WITH n AS (SELECT TOP (100000) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) AS i FROM sys.all_objects AS a CROSS JOIN sys.all_objects AS b)
INSERT INTO dbo.AppEvents (OccurredAt, Level, Source, Message, Payload, Duration)
SELECT
    DATEADD(SECOND, -30 * i, CAST('2026-12-01' AS datetime2(3))),
    i % 5,
    CHOOSE(1 + i % 4, 'api', 'worker', 'scheduler', 'web'),
    CONCAT(N'Event ', i, N' from ', CHOOSE(1 + i % 4, N'api', N'worker', N'scheduler', N'web')),
    CASE WHEN i % 100 = 0 THEN CONCAT(N'{"id":', i, N',"retry":', i % 3, N'}') END,
    DATEADD(MILLISECOND, i % 5000, CAST('00:00' AS time(3)))
FROM n;

INSERT INTO dbo.TypeSamples
(
    BigIntValue, IntValue, SmallIntValue, TinyIntValue, BitValue, DecimalValue, NumericValue, MoneyValue,
    SmallMoneyValue, FloatValue, RealValue, DateValue, TimeValue, DateTimeValue, DateTime2Value,
    SmallDateTimeValue, DateTimeOffsetValue, CharValue, VarCharValue, VarCharMaxValue, NCharValue,
    NVarCharValue, NVarCharMaxValue, BinaryValue, VarBinaryValue, VarBinaryMaxValue, GuidValue, XmlValue,
    JsonValue, VectorValue, VariantValue, HierarchyIdValue, GeographyValue, GeometryValue
)
VALUES
(
    1234567890123, 42, 7, 200, 1, 12345.6789012345, 1234.56, 99.99,
    9.99, 3.14159265358979, 2.5, '2026-12-20', '13:45:30.1234567', '2026-12-20T13:45:30.123', '2026-12-20T13:45:30.1234567',
    '2026-12-20T13:45:00', '2026-12-20T13:45:30.1234567+02:00', 'char', 'varchar', REPLICATE('x', 10000), N'nchar',
    N'Καλημέρα', REPLICATE(N'ü', 5000), 0x0102030405060708, 0xCAFE, 0xDEADBEEF, '6F9619FF-8B86-D011-B42D-00C04FC964FF', N'<root><item id="1">Glance</item></root>',
    N'{"name":"Glance","tags":["sql","agents"]}', '[0.1, 0.2, 0.3]', CAST(42 AS sql_variant), '/1/2/',
    geography::Point(37.9838, 23.7275, 4326), geometry::STGeomFromText('LINESTRING (0 0, 10 10)', 0)
),
(
    9223372036854775807, -2147483648, 32767, 0, 0, 9999999999999999999999999999.9999999999, -9999999.99, 922337203685477.5807,
    -214748.3648, 1.79E+308, -3.40E+38, '0001-01-01', '23:59:59.9999999', '1753-01-01T00:00:00', '9999-12-31T23:59:59.9999999',
    '2079-06-06T23:59:00', '0001-01-01T00:00:00-14:00', '', '', '', N'',
    N'', N'', 0x0000000000000000, 0x, 0x, '00000000-0000-0000-0000-000000000000', N'<empty/>',
    N'[]', '[0, 0, 0]', CAST(N'text in a variant' AS sql_variant), '/',
    geography::STGeomFromText('POLYGON ((23.7 37.9, 23.8 37.9, 23.8 38.0, 23.7 38.0, 23.7 37.9))', 4326), geometry::Point(0, 0, 0)
),
(
    NULL, NULL, NULL, NULL, NULL, NULL, NULL, NULL,
    NULL, NULL, NULL, NULL, NULL, NULL, NULL,
    NULL, NULL, NULL, NULL, NULL, NULL,
    NULL, NULL, NULL, NULL, NULL, NULL, NULL,
    NULL, NULL, NULL, NULL, NULL, NULL
);

INSERT INTO dbo.[Odd Names] ([Column With Spaces], [select], [semi;colon], [bracket]]s], [ünïcödé])
VALUES (1, N'from', 2, 3, N'Ελληνικά'), (NULL, NULL, NULL, NULL, NULL);
GO

-- Descriptions (extended properties) -------------------------------------------------------------------------

EXEC sys.sp_addextendedproperty @name = N'MS_Description', @value = N'The orders of the customers. A trigger on sales.OrderLines keeps Total up to date.',
    @level0type = N'SCHEMA', @level0name = N'sales', @level1type = N'TABLE', @level1name = N'Orders';
EXEC sys.sp_addextendedproperty @name = N'MS_Description', @value = N'The sum of the line totals of the order.',
    @level0type = N'SCHEMA', @level0name = N'sales', @level1type = N'TABLE', @level1name = N'Orders',
    @level2type = N'COLUMN', @level2name = N'Total';
EXEC sys.sp_addextendedproperty @name = N'MS_Description', @value = N'The current employees. A DELETE makes the employee inactive.',
    @level0type = N'SCHEMA', @level0name = N'hr', @level1type = N'VIEW', @level1name = N'vActiveEmployees';
GO

-- Read-only login for agents ---------------------------------------------------------------------------------
-- glance_agent can read all tables and views and see the definitions, but it cannot write or run procedures.
-- It has no UNMASK permission, so it sees masked values in sales.Customers.

USE master;
GO

IF SUSER_ID(N'glance_agent') IS NULL
BEGIN
    CREATE LOGIN glance_agent WITH PASSWORD = N'Glance-Agent-2026!', DEFAULT_DATABASE = GlanceSample, CHECK_POLICY = OFF;
END;
GO

USE GlanceSample;
GO

CREATE USER glance_agent FOR LOGIN glance_agent;
ALTER ROLE db_datareader ADD MEMBER glance_agent;
GRANT VIEW DEFINITION TO glance_agent;
GO

PRINT N'GlanceSample is ready.';
GO