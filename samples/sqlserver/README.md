# SQL Server sample

A local SQL Server 2025 (Developer edition) in Docker, with the sample database `GlanceSample`. Use it for development and for the SQL Server provider tests.

## Start the server and create the database

```powershell
docker compose -f samples/sqlserver/compose.yaml up -d --wait
docker compose -f samples/sqlserver/compose.yaml exec sqlserver /opt/mssql-tools18/bin/sqlcmd -C -S localhost -U sa -P "Glance-Dev-2026!" -b -f 65001 -i /samples/glance-sample.sql
```

**WARNING:** the script drops `GlanceSample` and creates it again. Changes that you made in the database are lost.

The data stays in the Docker volume `glance_sqlserver-data` when the container stops.

## Connect

| | |
|---|---|
| Server | `127.0.0.1,14330` |
| Admin login | `sa` / `Glance-Dev-2026!` |
| Agent login (read-only) | `glance_agent` / `Glance-Agent-2026!` |
| Database | `GlanceSample` |

The container uses a self-signed certificate. Use `TrustServerCertificate=True` in the connection string. The passwords are for this local container only, and the port is open on `127.0.0.1` only.

## What the database has

| Feature | Where |
|---|---|
| Schemas | `dbo`, `hr`, `inventory`, `sales` |
| 100,000 rows | `dbo.AppEvents` (with a nonclustered columnstore index) |
| All data types, extreme values and NULL values | `dbo.TypeSamples`, including `json`, `vector`, `sql_variant`, `hierarchyid`, `geography` and `geometry` |
| Names that need quoting | `dbo.[Odd Names]` (a heap, no primary key) |
| Identity, composite and self-referencing keys, cascading foreign keys | `sales.OrderLines`, `inventory.Stock`, `hr.Employees`, `inventory.Categories` |
| Check, unique and default constraints, a sequence default | `sales.Orders`, `inventory.Products` |
| Computed columns (persisted and not persisted), a sparse column, `rowversion` | `inventory.Products`, `sales.OrderLines`, `sales.Customers` |
| Filtered index and an index with included columns | `inventory.Products` |
| Temporal table with a history table | `hr.Employees`, `hr.EmployeesHistory` |
| Dynamic data masking | `sales.Customers.Email` and `Phone` |
| Views: plain, indexed (schema-bound), with an INSTEAD OF trigger | `sales.vOrderSummary`, `inventory.vProductStock`, `hr.vActiveEmployees` |
| Functions: scalar, inline table-valued, multi-statement table-valued | `inventory.fnPriceWithTax`, `sales.fnCustomerOrders`, `hr.fnReportingChain` |
| Procedures: table-valued and OUTPUT parameters, 2 result sets with messages, an error, a wait | `sales.usp_PlaceOrder`, `sales.usp_CustomerReport`, `dbo.usp_Fail`, `dbo.usp_Slow` |
| AFTER trigger | `sales.trg_OrderLines_Total` keeps `sales.Orders.Total` up to date |
| User-defined types, a synonym, descriptions | `dbo.Email`, `sales.OrderLineList`, `dbo.Products`, `MS_Description` |

`glance_agent` can read all tables and views and see their definitions. It cannot write or run procedures, and it sees masked values in `sales.Customers`.
