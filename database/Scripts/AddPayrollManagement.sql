-- Chạy toàn bộ file sau khi xác minh đích, backup và các migration nền theo database/updateSQL.txt.
DECLARE @ExpectedInstance sysname = NULL;
DECLARE @ExpectedDatabase sysname = NULL;
IF @@TRANCOUNT <> 0
    THROW 51600, N'Mở cửa sổ query mới trước khi triển khai.', 1;

IF NULLIF(TRIM(@ExpectedInstance), N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase), N'') IS NULL
   OR DB_ID() <= 4
   OR CONVERT(sysname, SERVERPROPERTY(N'ServerName')) IS NULL
   OR CONVERT(sysname, SERVERPROPERTY(N'ServerName')) COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
   OR DATALENGTH(CONVERT(sysname, SERVERPROPERTY(N'ServerName'))) <> DATALENGTH(@ExpectedInstance)
   OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
   OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
    THROW 51601, N'Instance hoặc database chưa được xác minh.', 1;

IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51602, N'Cần VIEW DEFINITION để xác minh schema.', 1;

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET IMPLICIT_TRANSACTIONS OFF;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications', @LockMode = N'Exclusive',
        @LockOwner = N'Transaction', @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51603, N'Không lấy được khóa triển khai database.', 1;

    IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        THROW 51604, N'Thiếu bảng migration history.', 1;

    DECLARE @ExpectedHistory TABLE (MigrationId nvarchar(150) PRIMARY KEY);
    INSERT INTO @ExpectedHistory VALUES
        (N'20261102064120_InitialAuthentication'),
        (N'20261107083846_AddShiftManagement'),
        (N'20261117041914_AddEmployeeProfiles'),
        (N'20261201064335_AddNotifications'),
        (N'20261201133748_AddAttendance'),
        (N'20261202021603_AddLeaveRequests'),
        (N'20261202090215_AddShiftChangeRequests'),
        (N'20261206032034_AddLeaveRequestReview'),
        (N'20261214025313_AddEmployeeSalaryRates');

    IF EXISTS (
        SELECT MigrationId FROM @ExpectedHistory
        EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion = N'9.0.2'
    ) OR OBJECT_ID(N'dbo.Users', N'U') IS NULL
      OR OBJECT_ID(N'dbo.Attendances', N'U') IS NULL
      OR OBJECT_ID(N'dbo.ShiftAssignments', N'U') IS NULL
      OR OBJECT_ID(N'dbo.EmployeeProfiles', N'U') IS NULL
      OR COL_LENGTH(N'dbo.LeaveRequests', N'RejectionReason') <> 2000
      OR COL_LENGTH(N'dbo.LeaveRequests', N'ReviewedAtUtc') <> 8
      OR COL_LENGTH(N'dbo.LeaveRequests', N'ReviewedByUserId') <> 16
      OR COL_LENGTH(N'dbo.LeaveRequests', N'RejectionReason') IS NULL
      OR COL_LENGTH(N'dbo.LeaveRequests', N'ReviewedAtUtc') IS NULL
      OR COL_LENGTH(N'dbo.LeaveRequests', N'ReviewedByUserId') IS NULL
      OR NOT EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N'dbo.EmployeeSalaryRates', N'U') AND name = N'HourlyRate'
            AND TYPE_NAME(user_type_id) = N'decimal' AND precision = 18 AND scale = 2 AND is_nullable = 0
    )
        THROW 51605, N'Thiếu migration nền hoặc schema nguồn chưa đồng bộ.', 1;

    DECLARE @Migration nvarchar(150) = N'20261215001219_AddPayrollManagement';
    DECLARE @AlreadyApplied bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @Migration
    ) THEN 1 ELSE 0 END;

    IF EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory h
        WHERE NOT EXISTS (SELECT 1 FROM @ExpectedHistory e WHERE e.MigrationId = h.MigrationId)
          AND (h.MigrationId <> @Migration OR h.ProductVersion <> N'9.0.2')
    )
        THROW 51606, N'Migration history nằm ngoài baseline hỗ trợ của script.', 1;

    IF @AlreadyApplied = 0
    BEGIN
        IF OBJECT_ID(N'dbo.Payrolls') IS NOT NULL OR OBJECT_ID(N'dbo.PayrollItems') IS NOT NULL
            THROW 51607, N'Payroll đã có object nhưng thiếu migration history. Dừng đối chiếu.', 1;

        CREATE TABLE [dbo].[Payrolls] (
            [Id] uniqueidentifier NOT NULL,
            [Year] int NOT NULL,
            [Month] int NOT NULL,
            [PeriodStart] date NOT NULL,
            [PeriodEndExclusive] date NOT NULL,
            [TotalEmployees] int NOT NULL,
            [TotalWorkingMinutes] bigint NOT NULL,
            [TotalAmount] decimal(18,0) NOT NULL,
            [Currency] varchar(3) NOT NULL,
            [PreviewHash] varchar(64) NOT NULL,
            [CalculationVersion] int NOT NULL,
            [ConfirmedAtUtc] datetimeoffset NOT NULL,
            [ConfirmedByUserId] uniqueidentifier NOT NULL,
            CONSTRAINT [PK_Payrolls] PRIMARY KEY ([Id]),
            CONSTRAINT [CK_Payrolls_Currency] CHECK ([Currency] = 'VND'),
            CONSTRAINT [CK_Payrolls_Period] CHECK ([Year] BETWEEN 2000 AND 2100 AND [Month] BETWEEN 1 AND 12 AND [PeriodEndExclusive] > [PeriodStart]),
            CONSTRAINT [CK_Payrolls_Totals] CHECK ([TotalEmployees] > 0 AND [TotalWorkingMinutes] >= 0 AND CAST([TotalAmount] AS decimal(18,0)) >= 0),
            CONSTRAINT [FK_Payrolls_Users_ConfirmedByUserId] FOREIGN KEY ([ConfirmedByUserId]) REFERENCES [dbo].[Users] ([Id])
        );

        CREATE TABLE [dbo].[PayrollItems] (
            [Id] uniqueidentifier NOT NULL,
            [PayrollId] uniqueidentifier NOT NULL,
            [UserId] uniqueidentifier NOT NULL,
            [EmployeeCodeSnapshot] nvarchar(24) NOT NULL,
            [FullNameSnapshot] nvarchar(200) NOT NULL,
            [SalaryRateId] uniqueidentifier NULL,
            [HourlyRateSnapshot] decimal(18,2) NULL,
            [EffectiveYearSnapshot] int NULL,
            [EffectiveMonthSnapshot] int NULL,
            [TotalWorkingMinutes] bigint NOT NULL,
            [TotalSalary] decimal(18,0) NOT NULL,
            [AttendanceCount] int NOT NULL,
            [EvidenceJson] nvarchar(max) NOT NULL,
            CONSTRAINT [PK_PayrollItems] PRIMARY KEY ([Id]),
            CONSTRAINT [CK_PayrollItems_Rate] CHECK (([SalaryRateId] IS NULL AND [HourlyRateSnapshot] IS NULL AND [EffectiveYearSnapshot] IS NULL
            AND [EffectiveMonthSnapshot] IS NULL AND [TotalWorkingMinutes] = 0 AND CAST([TotalSalary] AS decimal(18,0)) = 0)
        OR
        ([SalaryRateId] IS NOT NULL AND [HourlyRateSnapshot] IS NOT NULL AND CAST([HourlyRateSnapshot] AS decimal(18,2)) > 0
            AND [EffectiveYearSnapshot] IS NOT NULL AND [EffectiveYearSnapshot] BETWEEN 2000 AND 2100
            AND [EffectiveMonthSnapshot] IS NOT NULL AND [EffectiveMonthSnapshot] BETWEEN 1 AND 12)),
            CONSTRAINT [CK_PayrollItems_Totals] CHECK ([TotalWorkingMinutes] >= 0 AND CAST([TotalSalary] AS decimal(18,0)) >= 0 AND [AttendanceCount] >= 0),
            CONSTRAINT [FK_PayrollItems_EmployeeSalaryRates_SalaryRateId] FOREIGN KEY ([SalaryRateId]) REFERENCES [dbo].[EmployeeSalaryRates] ([Id]),
            CONSTRAINT [FK_PayrollItems_Payrolls_PayrollId] FOREIGN KEY ([PayrollId]) REFERENCES [dbo].[Payrolls] ([Id]),
            CONSTRAINT [FK_PayrollItems_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
        );

        CREATE UNIQUE INDEX [IX_PayrollItems_PayrollId_UserId] ON [dbo].[PayrollItems] ([PayrollId], [UserId]);

        CREATE INDEX [IX_PayrollItems_SalaryRateId] ON [dbo].[PayrollItems] ([SalaryRateId]);

        CREATE INDEX [IX_PayrollItems_UserId] ON [dbo].[PayrollItems] ([UserId]);

        CREATE INDEX [IX_Payrolls_ConfirmedByUserId] ON [dbo].[Payrolls] ([ConfirmedByUserId]);

        CREATE UNIQUE INDEX [IX_Payrolls_Year_Month] ON [dbo].[Payrolls] ([Year] DESC, [Month] DESC);
    END;

    DECLARE @ExpectedColumns TABLE (
        TableName sysname, ColumnName sysname, TypeName sysname, Nullable bit,
        ByteLength smallint NULL, ExpectedPrecision tinyint NULL, ExpectedScale tinyint NULL
    );
    INSERT INTO @ExpectedColumns VALUES
        (N'Payrolls', N'Id', N'uniqueidentifier', 0, NULL, NULL, NULL),
        (N'Payrolls', N'Year', N'int', 0, NULL, NULL, NULL),
        (N'Payrolls', N'Month', N'int', 0, NULL, NULL, NULL),
        (N'Payrolls', N'PeriodStart', N'date', 0, NULL, NULL, NULL),
        (N'Payrolls', N'PeriodEndExclusive', N'date', 0, NULL, NULL, NULL),
        (N'Payrolls', N'TotalEmployees', N'int', 0, NULL, NULL, NULL),
        (N'Payrolls', N'TotalWorkingMinutes', N'bigint', 0, NULL, NULL, NULL),
        (N'Payrolls', N'TotalAmount', N'decimal', 0, NULL, 18, 0),
        (N'Payrolls', N'Currency', N'varchar', 0, 3, NULL, NULL),
        (N'Payrolls', N'PreviewHash', N'varchar', 0, 64, NULL, NULL),
        (N'Payrolls', N'CalculationVersion', N'int', 0, NULL, NULL, NULL),
        (N'Payrolls', N'ConfirmedAtUtc', N'datetimeoffset', 0, NULL, NULL, NULL),
        (N'Payrolls', N'ConfirmedByUserId', N'uniqueidentifier', 0, NULL, NULL, NULL),
        (N'PayrollItems', N'Id', N'uniqueidentifier', 0, NULL, NULL, NULL),
        (N'PayrollItems', N'PayrollId', N'uniqueidentifier', 0, NULL, NULL, NULL),
        (N'PayrollItems', N'UserId', N'uniqueidentifier', 0, NULL, NULL, NULL),
        (N'PayrollItems', N'EmployeeCodeSnapshot', N'nvarchar', 0, 48, NULL, NULL),
        (N'PayrollItems', N'FullNameSnapshot', N'nvarchar', 0, 400, NULL, NULL),
        (N'PayrollItems', N'SalaryRateId', N'uniqueidentifier', 1, NULL, NULL, NULL),
        (N'PayrollItems', N'HourlyRateSnapshot', N'decimal', 1, NULL, 18, 2),
        (N'PayrollItems', N'EffectiveYearSnapshot', N'int', 1, NULL, NULL, NULL),
        (N'PayrollItems', N'EffectiveMonthSnapshot', N'int', 1, NULL, NULL, NULL),
        (N'PayrollItems', N'TotalWorkingMinutes', N'bigint', 0, NULL, NULL, NULL),
        (N'PayrollItems', N'TotalSalary', N'decimal', 0, NULL, 18, 0),
        (N'PayrollItems', N'AttendanceCount', N'int', 0, NULL, NULL, NULL),
        (N'PayrollItems', N'EvidenceJson', N'nvarchar', 0, -1, NULL, NULL);

    IF EXISTS (
        SELECT 1 FROM @ExpectedColumns e
        LEFT JOIN sys.columns c ON c.object_id = OBJECT_ID(N'dbo.' + e.TableName, N'U') AND c.name = e.ColumnName
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName OR c.is_nullable <> e.Nullable
            OR (e.ByteLength IS NOT NULL AND c.max_length <> e.ByteLength)
            OR (e.ExpectedPrecision IS NOT NULL AND c.precision <> e.ExpectedPrecision)
            OR (e.ExpectedScale IS NOT NULL AND c.scale <> e.ExpectedScale)
    ) OR (SELECT COUNT(*) FROM sys.columns WHERE object_id IN (OBJECT_ID(N'dbo.Payrolls'), OBJECT_ID(N'dbo.PayrollItems'))) <> 26
        THROW 51608, N'Các cột Payroll không khớp migration.', 1;

    DECLARE @ExpectedIndexes TABLE (TableName sysname, IndexName sysname, FirstKey sysname, SecondKey sysname NULL, IsUnique bit, Descending bit);
    INSERT INTO @ExpectedIndexes VALUES
        (N'Payrolls', N'PK_Payrolls', N'Id', NULL, 1, 0),
        (N'PayrollItems', N'PK_PayrollItems', N'Id', NULL, 1, 0),
        (N'Payrolls', N'IX_Payrolls_Year_Month', N'Year', N'Month', 1, 1),
        (N'Payrolls', N'IX_Payrolls_ConfirmedByUserId', N'ConfirmedByUserId', NULL, 0, 0),
        (N'PayrollItems', N'IX_PayrollItems_PayrollId_UserId', N'PayrollId', N'UserId', 1, 0),
        (N'PayrollItems', N'IX_PayrollItems_SalaryRateId', N'SalaryRateId', NULL, 0, 0),
        (N'PayrollItems', N'IX_PayrollItems_UserId', N'UserId', NULL, 0, 0);

    IF EXISTS (
        SELECT 1 FROM @ExpectedIndexes e
        WHERE NOT EXISTS (
            SELECT 1 FROM sys.indexes i
            WHERE i.object_id = OBJECT_ID(N'dbo.' + e.TableName) AND i.name = e.IndexName
                AND i.is_unique = e.IsUnique AND i.is_disabled = 0 AND i.has_filter = 0
                AND i.is_primary_key = CASE WHEN LEFT(e.IndexName, 3) = N'PK_' THEN 1 ELSE 0 END
                AND (SELECT COUNT(*) FROM sys.index_columns k WHERE k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal > 0)
                    = CASE WHEN e.SecondKey IS NULL THEN 1 ELSE 2 END
                AND NOT EXISTS (
                    SELECT 1 FROM sys.index_columns k
                    WHERE k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal > 0
                        AND (COL_NAME(k.object_id, k.column_id) <> CASE k.key_ordinal WHEN 1 THEN e.FirstKey ELSE e.SecondKey END
                             OR k.is_descending_key <> e.Descending)
                )
        )
    )
        THROW 51609, N'PK hoặc indexes Payroll không khớp migration.', 1;

    IF (SELECT COUNT(*) FROM sys.check_constraints
        WHERE is_disabled = 0 AND is_not_trusted = 0 AND (
            (parent_object_id = OBJECT_ID(N'dbo.Payrolls') AND name IN (N'CK_Payrolls_Currency', N'CK_Payrolls_Period', N'CK_Payrolls_Totals')) OR
            (parent_object_id = OBJECT_ID(N'dbo.PayrollItems') AND name IN (N'CK_PayrollItems_Rate', N'CK_PayrollItems_Totals')))) <> 5
        THROW 51610, N'Thiếu CHECK constraint Payroll hoặc constraint chưa trusted.', 1;

    DECLARE @ExpectedFks TABLE (SourceTable sysname, SourceColumn sysname, TargetTable sysname, FkName sysname);
    INSERT INTO @ExpectedFks VALUES
        (N'Payrolls', N'ConfirmedByUserId', N'Users', N'FK_Payrolls_Users_ConfirmedByUserId'),
        (N'PayrollItems', N'UserId', N'Users', N'FK_PayrollItems_Users_UserId'),
        (N'PayrollItems', N'PayrollId', N'Payrolls', N'FK_PayrollItems_Payrolls_PayrollId'),
        (N'PayrollItems', N'SalaryRateId', N'EmployeeSalaryRates', N'FK_PayrollItems_EmployeeSalaryRates_SalaryRateId');

    IF EXISTS (
        SELECT 1 FROM @ExpectedFks e WHERE NOT EXISTS (
            SELECT 1 FROM sys.foreign_keys f JOIN sys.foreign_key_columns c ON c.constraint_object_id = f.object_id
            WHERE f.name = e.FkName AND c.parent_object_id = OBJECT_ID(N'dbo.' + e.SourceTable)
                AND c.referenced_object_id = OBJECT_ID(N'dbo.' + e.TargetTable)
                AND COL_NAME(c.parent_object_id, c.parent_column_id) = e.SourceColumn
                AND COL_NAME(c.referenced_object_id, c.referenced_column_id) = N'Id'
                AND f.delete_referential_action = 0 AND f.update_referential_action = 0
                AND f.is_disabled = 0 AND f.is_not_trusted = 0
                AND (SELECT COUNT(*) FROM sys.foreign_key_columns k WHERE k.constraint_object_id = f.object_id) = 1
        )
    )
        THROW 51611, N'FK Payroll không khớp migration.', 1;

    IF @AlreadyApplied = 0
        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@Migration, N'9.0.2');

    COMMIT TRANSACTION;
    SELECT @Migration AS MigrationId, @AlreadyApplied AS AlreadyApplied, DB_NAME() AS DatabaseName;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
