-- Đích do người triển khai xác nhận trong cửa sổ query trước khi chạy toàn bộ file.
-- Áp dụng sau khi đã đồng bộ đủ 8 migration nền (bao gồm 20261206032034_AddLeaveRequestReview).
-- Xem quy trình backup trong database/updateSQL.txt.
DECLARE @ExpectedInstance sysname = NULL;
DECLARE @ExpectedDatabase sysname = NULL;

SET NOCOUNT ON;

IF @@TRANCOUNT <> 0
BEGIN
    RAISERROR(N'Hãy mở cửa sổ query mới không có transaction đang chạy.', 16, 1);
    RETURN;
END;

DECLARE @ActualInstance sysname = CONVERT(sysname, SERVERPROPERTY(N'ServerName'));
DECLARE @Message nvarchar(2048);

IF NULLIF(TRIM(@ExpectedInstance), N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase), N'') IS NULL
    THROW 51500, N'Hãy điền @ExpectedInstance và @ExpectedDatabase đã xác minh trước khi chạy AddEmployeeSalaryRates.', 1;

IF @ActualInstance IS NULL OR DB_ID() <= 4
    OR @ActualInstance COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
    OR DATALENGTH(@ActualInstance) <> DATALENGTH(@ExpectedInstance)
    OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
    OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
BEGIN
    SET @Message = CONCAT(N'Đích không khớp. Kết nối hiện tại: ', @ActualInstance, N' / ', DB_NAME(), N'.');
    THROW 51501, @Message, 1;
END;

IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51502, N'Cần quyền VIEW DEFINITION trên database đích để đối chiếu đầy đủ metadata.', 1;

SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET IMPLICIT_TRANSACTIONS OFF;

BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51503, N'Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.', 1;

    DECLARE @MigrationId nvarchar(150) = N'20261214025313_AddEmployeeSalaryRates';
    DECLARE @PrereqMigrationId nvarchar(150) = N'20261206032034_AddLeaveRequestReview';
    DECLARE @ProductVersion nvarchar(32) = N'9.0.2';

    IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
        THROW 51504, N'Thiếu bảng dbo.__EFMigrationsHistory.', 1;

    IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
        THROW 51505, N'Thiếu bảng nền dbo.Users.', 1;

    DECLARE @HasTargetHistory bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @MigrationId
    ) THEN 1 ELSE 0 END;
    DECLARE @HasTargetTable bit = CASE WHEN OBJECT_ID(N'dbo.EmployeeSalaryRates', N'U') IS NOT NULL THEN 1 ELSE 0 END;

    IF @HasTargetHistory <> @HasTargetTable
        THROW 51506, N'Trạng thái dbo.EmployeeSalaryRates và __EFMigrationsHistory không đồng bộ. Dừng kiểm tra.', 1;

    DECLARE @Required TABLE (Id nvarchar(150) PRIMARY KEY);
    INSERT INTO @Required VALUES
        (N'20261102064120_InitialAuthentication'),
        (N'20261107083846_AddShiftManagement'),
        (N'20261117041914_AddEmployeeProfiles'),
        (N'20261201064335_AddNotifications'),
        (N'20261201133748_AddAttendance'),
        (N'20261202021603_AddLeaveRequests'),
        (N'20261202090215_AddShiftChangeRequests'),
        (@PrereqMigrationId);
    IF EXISTS (
        SELECT Id FROM @Required
        EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion = @ProductVersion
    ) OR EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory h
        WHERE h.ProductVersion <> @ProductVersion
           OR (h.MigrationId <> @MigrationId AND NOT EXISTS (SELECT 1 FROM @Required r WHERE r.Id = h.MigrationId))
    ) OR OBJECT_ID(N'dbo.Payrolls') IS NOT NULL OR OBJECT_ID(N'dbo.PayrollItems') IS NOT NULL
        THROW 51507, N'Migration nền chưa đồng bộ hoặc history nằm ngoài trạng thái hỗ trợ.', 1;

    IF @HasTargetHistory = 0
    BEGIN
    CREATE TABLE [dbo].[EmployeeSalaryRates] (
        [Id] uniqueidentifier NOT NULL,
        [UserId] uniqueidentifier NOT NULL,
        [HourlyRate] decimal(18, 2) NOT NULL,
        [EffectiveYear] int NOT NULL,
        [EffectiveMonth] int NOT NULL,
        [CreatedAt] datetime2 NOT NULL,
        [UpdatedAt] datetime2 NULL,
        [CreatedBy] nvarchar(36) NULL,
        [UpdatedBy] nvarchar(36) NULL,
        CONSTRAINT [PK_EmployeeSalaryRates] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_EmployeeSalaryRates_EffectiveMonth] CHECK ([EffectiveMonth] >= 1 AND [EffectiveMonth] <= 12),
        CONSTRAINT [CK_EmployeeSalaryRates_EffectiveYear] CHECK ([EffectiveYear] >= 2000 AND [EffectiveYear] <= 2100),
        CONSTRAINT [CK_EmployeeSalaryRates_HourlyRate] CHECK ([HourlyRate] > 0),
        CONSTRAINT [FK_EmployeeSalaryRates_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
    );

    CREATE UNIQUE INDEX [IX_EmployeeSalaryRates_UserId_EffectiveYear_EffectiveMonth]
        ON [dbo].[EmployeeSalaryRates] ([UserId], [EffectiveYear], [EffectiveMonth]);

    END;

    DECLARE @RateTable int = OBJECT_ID(N'dbo.EmployeeSalaryRates', N'U');
    DECLARE @Columns TABLE (Name sysname, TypeName sysname, Bytes smallint, Nullable bit, ExpectedScale tinyint);
    INSERT INTO @Columns VALUES
        (N'Id', N'uniqueidentifier', 16, 0, 0), (N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'HourlyRate', N'decimal', 9, 0, 2), (N'EffectiveYear', N'int', 4, 0, 0),
        (N'EffectiveMonth', N'int', 4, 0, 0), (N'CreatedAt', N'datetime2', 8, 0, 7),
        (N'UpdatedAt', N'datetime2', 8, 1, 7), (N'CreatedBy', N'nvarchar', 72, 1, 0),
        (N'UpdatedBy', N'nvarchar', 72, 1, 0);
    IF EXISTS (
        SELECT 1 FROM @Columns e LEFT JOIN sys.columns c ON c.object_id = @RateTable AND c.name = e.Name
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName OR c.max_length <> e.Bytes
            OR c.is_nullable <> e.Nullable OR c.scale <> e.ExpectedScale OR c.default_object_id <> 0
            OR c.is_computed <> 0 OR (e.Name = N'HourlyRate' AND c.precision <> 18)
    ) OR (SELECT COUNT(*) FROM sys.columns WHERE object_id = @RateTable) <> 9
        THROW 51508, N'Các cột EmployeeSalaryRates không khớp migration.', 1;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes i JOIN sys.index_columns k
           ON k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal = 1
        WHERE i.object_id = @RateTable AND i.name = N'PK_EmployeeSalaryRates'
           AND i.is_primary_key = 1 AND i.is_disabled = 0 AND COL_NAME(k.object_id, k.column_id) = N'Id'
           AND 1 = (SELECT COUNT(*) FROM sys.index_columns x WHERE x.object_id = i.object_id AND x.index_id = i.index_id AND x.key_ordinal > 0)
    ) OR NOT EXISTS (
        SELECT 1 FROM sys.indexes i
        WHERE i.object_id = @RateTable AND i.name = N'IX_EmployeeSalaryRates_UserId_EffectiveYear_EffectiveMonth'
           AND i.is_unique = 1 AND i.is_disabled = 0 AND i.has_filter = 0
           AND 3 = (SELECT COUNT(*) FROM sys.index_columns x WHERE x.object_id = i.object_id AND x.index_id = i.index_id AND x.key_ordinal > 0)
           AND NOT EXISTS (
               SELECT 1 FROM sys.index_columns x WHERE x.object_id = i.object_id AND x.index_id = i.index_id AND x.key_ordinal > 0
                   AND (x.is_descending_key <> 0 OR COL_NAME(x.object_id, x.column_id) <>
                        CASE x.key_ordinal WHEN 1 THEN N'UserId' WHEN 2 THEN N'EffectiveYear' ELSE N'EffectiveMonth' END)
           )
    )
        THROW 51509, N'PK hoặc unique index EmployeeSalaryRates không khớp.', 1;

    IF NOT EXISTS (
        SELECT 1 FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id = f.object_id
        WHERE f.name = N'FK_EmployeeSalaryRates_Users_UserId' AND f.parent_object_id = @RateTable
          AND f.referenced_object_id = OBJECT_ID(N'dbo.Users', N'U') AND f.is_disabled = 0 AND f.is_not_trusted = 0
          AND f.delete_referential_action = 0 AND f.update_referential_action = 0
          AND COL_NAME(k.parent_object_id, k.parent_column_id) = N'UserId'
          AND COL_NAME(k.referenced_object_id, k.referenced_column_id) = N'Id'
          AND 1 = (SELECT COUNT(*) FROM sys.foreign_key_columns x WHERE x.constraint_object_id = f.object_id)
    ) OR 3 <> (
        SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = @RateTable AND is_disabled = 0
           AND is_not_trusted = 0 AND name IN (N'CK_EmployeeSalaryRates_EffectiveMonth', N'CK_EmployeeSalaryRates_EffectiveYear', N'CK_EmployeeSalaryRates_HourlyRate')
    )
        THROW 51510, N'FK hoặc CHECK của EmployeeSalaryRates không khớp.', 1;

    IF @HasTargetHistory = 0
        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@MigrationId, @ProductVersion);

    COMMIT TRANSACTION;

    SELECT @MigrationId AS MigrationId, @HasTargetHistory AS AlreadyApplied;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO

