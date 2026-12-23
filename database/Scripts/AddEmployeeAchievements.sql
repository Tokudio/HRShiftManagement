-- Xác minh đích, tạm dừng tác vụ ghi và kiểm tra Full Backup theo database/updateSQL.txt.
DECLARE @ExpectedInstance sysname = NULL;
DECLARE @ExpectedDatabase sysname = NULL;
SET NOCOUNT ON;
IF @@TRANCOUNT <> 0
BEGIN
    RAISERROR(N'Mở cửa sổ query mới không có transaction.',16,1);
    RETURN;
END;
IF NULLIF(TRIM(@ExpectedInstance), N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase), N'') IS NULL
   OR DB_ID() <= 4
   OR ISNULL(CONVERT(sysname, SERVERPROPERTY(N'ServerName')), N'') COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
   OR DATALENGTH(CONVERT(sysname, SERVERPROPERTY(N'ServerName'))) <> DATALENGTH(@ExpectedInstance)
   OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
   OR DATALENGTH(DB_NAME()) <> DATALENGTH(@ExpectedDatabase)
   OR DATABASEPROPERTYEX(DB_NAME(), N'Updateability') <> N'READ_WRITE'
    THROW 51700, N'Instance hoặc database chưa được xác minh.', 1;
IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51701, N'Cần quyền VIEW DEFINITION.', 1;

SET XACT_ABORT ON;
SET IMPLICIT_TRANSACTIONS OFF;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @Lock int;
    EXEC @Lock = sys.sp_getapplock @Resource=N'HRShiftManagement:AddNotifications',
        @LockMode='Exclusive', @LockOwner='Transaction', @LockTimeout=10000;
    IF COALESCE(@Lock, -999) NOT IN (0,1)
        THROW 51702, N'Không lấy được khóa triển khai.', 1;

    IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL OR OBJECT_ID(N'dbo.Users', N'U') IS NULL
       OR OBJECT_ID(N'dbo.Payrolls', N'U') IS NULL OR OBJECT_ID(N'dbo.PayrollItems', N'U') IS NULL
       OR OBJECT_ID(N'dbo.EmployeeSalaryRates', N'U') IS NULL
       OR COL_LENGTH(N'dbo.PayrollItems', N'EvidenceJson') <> -1 OR COL_LENGTH(N'dbo.PayrollItems', N'EvidenceJson') IS NULL
        THROW 51703, N'Thiếu schema nền Payroll hoặc Users.', 1;

    DECLARE @Required TABLE (Id nvarchar(150) PRIMARY KEY);
    INSERT INTO @Required VALUES
        (N'20261102064120_InitialAuthentication'),
        (N'20261107083846_AddShiftManagement'),
        (N'20261117041914_AddEmployeeProfiles'),
        (N'20261201064335_AddNotifications'),
        (N'20261201133748_AddAttendance'),
        (N'20261202021603_AddLeaveRequests'),
        (N'20261202090215_AddShiftChangeRequests'),
        (N'20261206032034_AddLeaveRequestReview'),
        (N'20261214025313_AddEmployeeSalaryRates'),
        (N'20261215001219_AddPayrollManagement');
    DECLARE @Migration nvarchar(150) = N'20261215012725_AddEmployeeAchievements';
    IF EXISTS (SELECT Id FROM @Required EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion=N'9.0.2')
       OR EXISTS (
           SELECT 1 FROM dbo.__EFMigrationsHistory h
           WHERE h.ProductVersion<>N'9.0.2' OR (h.MigrationId<>@Migration AND NOT EXISTS(SELECT 1 FROM @Required r WHERE r.Id=h.MigrationId))
       )
        THROW 51704, N'Migration history nằm ngoài baseline được hỗ trợ.', 1;

    DECLARE @AlreadyApplied bit = CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId=@Migration) THEN 1 ELSE 0 END;
    IF @AlreadyApplied=0
    BEGIN
        IF OBJECT_ID(N'dbo.Badges') IS NOT NULL OR OBJECT_ID(N'dbo.EmployeeBadges') IS NOT NULL
            THROW 51705, N'Đã có bảng huy hiệu nhưng thiếu history. Dừng audit.', 1;

        CREATE TABLE [dbo].[Badges] (
            [Id] uniqueidentifier NOT NULL,
            [Name] nvarchar(120) NOT NULL,
            [Description] nvarchar(1000) NOT NULL,
            [ImagePath] varchar(80) NOT NULL,
            [RewardPoints] int NOT NULL,
            [IsActive] bit NOT NULL,
            [CreatedAt] datetime2 NOT NULL,
            [UpdatedAt] datetime2 NULL,
            [CreatedBy] nvarchar(max) NULL,
            [UpdatedBy] nvarchar(max) NULL,
            CONSTRAINT [PK_Badges] PRIMARY KEY ([Id]),
            CONSTRAINT [CK_Badges_Name] CHECK (TRIM([Name]) <> ''),
            CONSTRAINT [CK_Badges_RewardPoints] CHECK ([RewardPoints] > 0)
        );

        CREATE TABLE [dbo].[EmployeeBadges] (
            [Id] uniqueidentifier NOT NULL,
            [UserId] uniqueidentifier NOT NULL,
            [BadgeId] uniqueidentifier NOT NULL,
            [BadgeNameSnapshot] nvarchar(120) NOT NULL,
            [BadgeDescriptionSnapshot] nvarchar(1000) NOT NULL,
            [BadgeImageSnapshot] varchar(80) NOT NULL,
            [AwardedPoints] int NOT NULL,
            [AwardedAtUtc] datetime2 NOT NULL,
            [AwardedByUserId] uniqueidentifier NOT NULL,
            [CreatedAt] datetime2 NOT NULL,
            [UpdatedAt] datetime2 NULL,
            [CreatedBy] nvarchar(max) NULL,
            [UpdatedBy] nvarchar(max) NULL,
            CONSTRAINT [PK_EmployeeBadges] PRIMARY KEY ([Id]),
            CONSTRAINT [CK_EmployeeBadges_AwardedPoints] CHECK ([AwardedPoints] > 0),
            CONSTRAINT [FK_EmployeeBadges_Badges_BadgeId] FOREIGN KEY ([BadgeId]) REFERENCES [dbo].[Badges] ([Id]),
            CONSTRAINT [FK_EmployeeBadges_Users_AwardedByUserId] FOREIGN KEY ([AwardedByUserId]) REFERENCES [dbo].[Users] ([Id]),
            CONSTRAINT [FK_EmployeeBadges_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
        );

        CREATE INDEX [IX_EmployeeBadges_AwardedByUserId] ON [dbo].[EmployeeBadges] ([AwardedByUserId]);

        CREATE INDEX [IX_EmployeeBadges_BadgeId] ON [dbo].[EmployeeBadges] ([BadgeId]);

        CREATE INDEX [IX_EmployeeBadges_UserId_AwardedAtUtc_Id] ON [dbo].[EmployeeBadges] ([UserId], [AwardedAtUtc] DESC, [Id] DESC);

        CREATE UNIQUE INDEX [IX_EmployeeBadges_UserId_BadgeId] ON [dbo].[EmployeeBadges] ([UserId], [BadgeId]);
    END;

    DECLARE @Columns TABLE (TableName sysname, ColumnName sysname, TypeName sysname, Nullable bit, Bytes smallint NULL, ExpectedScale tinyint NULL);
    INSERT INTO @Columns VALUES
        (N'Badges', N'Id', N'uniqueidentifier', 0, NULL, NULL),
        (N'Badges', N'Name', N'nvarchar', 0, 240, NULL),
        (N'Badges', N'Description', N'nvarchar', 0, 2000, NULL),
        (N'Badges', N'ImagePath', N'varchar', 0, 80, NULL),
        (N'Badges', N'RewardPoints', N'int', 0, NULL, NULL),
        (N'Badges', N'IsActive', N'bit', 0, NULL, NULL),
        (N'Badges', N'CreatedAt', N'datetime2', 0, NULL, 7),
        (N'Badges', N'UpdatedAt', N'datetime2', 1, NULL, 7),
        (N'Badges', N'CreatedBy', N'nvarchar', 1, -1, NULL),
        (N'Badges', N'UpdatedBy', N'nvarchar', 1, -1, NULL),
        (N'EmployeeBadges', N'Id', N'uniqueidentifier', 0, NULL, NULL),
        (N'EmployeeBadges', N'UserId', N'uniqueidentifier', 0, NULL, NULL),
        (N'EmployeeBadges', N'BadgeId', N'uniqueidentifier', 0, NULL, NULL),
        (N'EmployeeBadges', N'BadgeNameSnapshot', N'nvarchar', 0, 240, NULL),
        (N'EmployeeBadges', N'BadgeDescriptionSnapshot', N'nvarchar', 0, 2000, NULL),
        (N'EmployeeBadges', N'BadgeImageSnapshot', N'varchar', 0, 80, NULL),
        (N'EmployeeBadges', N'AwardedPoints', N'int', 0, NULL, NULL),
        (N'EmployeeBadges', N'AwardedAtUtc', N'datetime2', 0, NULL, 7),
        (N'EmployeeBadges', N'AwardedByUserId', N'uniqueidentifier', 0, NULL, NULL),
        (N'EmployeeBadges', N'CreatedAt', N'datetime2', 0, NULL, 7),
        (N'EmployeeBadges', N'UpdatedAt', N'datetime2', 1, NULL, 7),
        (N'EmployeeBadges', N'CreatedBy', N'nvarchar', 1, -1, NULL),
        (N'EmployeeBadges', N'UpdatedBy', N'nvarchar', 1, -1, NULL);
    IF EXISTS (
        SELECT 1 FROM @Columns e LEFT JOIN sys.columns c ON c.object_id=OBJECT_ID(N'dbo.'+e.TableName,N'U') AND c.name=e.ColumnName
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id)<>e.TypeName OR c.is_nullable<>e.Nullable
           OR (e.Bytes IS NOT NULL AND c.max_length<>e.Bytes) OR (e.ExpectedScale IS NOT NULL AND c.scale<>e.ExpectedScale)
           OR c.default_object_id<>0 OR c.is_computed<>0
    ) OR (SELECT COUNT(*) FROM sys.columns WHERE object_id IN (OBJECT_ID(N'dbo.Badges'),OBJECT_ID(N'dbo.EmployeeBadges'))) <> 23
        THROW 51706, N'Cột huy hiệu không khớp migration.', 1;

    DECLARE @Indexes TABLE (TableName sysname, IndexName sysname, Keys nvarchar(200), IsUnique bit, IsPk bit);
    INSERT INTO @Indexes VALUES
        (N'Badges', N'PK_Badges', N'Id:0', 1, 1),
        (N'EmployeeBadges', N'PK_EmployeeBadges', N'Id:0', 1, 1),
        (N'EmployeeBadges', N'IX_EmployeeBadges_BadgeId', N'BadgeId:0', 0, 0),
        (N'EmployeeBadges', N'IX_EmployeeBadges_AwardedByUserId', N'AwardedByUserId:0', 0, 0),
        (N'EmployeeBadges', N'IX_EmployeeBadges_UserId_BadgeId', N'UserId:0,BadgeId:0', 1, 0),
        (N'EmployeeBadges', N'IX_EmployeeBadges_UserId_AwardedAtUtc_Id', N'UserId:0,AwardedAtUtc:1,Id:1', 0, 0);
    IF EXISTS (
        SELECT 1 FROM @Indexes e WHERE NOT EXISTS (
          SELECT 1 FROM sys.indexes i
          WHERE i.object_id=OBJECT_ID(N'dbo.'+e.TableName,N'U') AND i.name=e.IndexName
              AND i.is_unique=e.IsUnique AND i.is_primary_key=e.IsPk AND i.is_disabled=0 AND i.has_filter=0
              AND e.Keys=(
                  SELECT STRING_AGG(CONCAT(COL_NAME(k.object_id,k.column_id),N':',k.is_descending_key),N',')
                      WITHIN GROUP (ORDER BY k.key_ordinal)
                  FROM sys.index_columns k WHERE k.object_id=i.object_id AND k.index_id=i.index_id AND k.key_ordinal>0
              )
        )
    )
        THROW 51707, N'Index hoặc PK huy hiệu không khớp migration.', 1;

    DECLARE @Fks TABLE (FkName sysname, SourceColumn sysname, TargetTable sysname);
    INSERT INTO @Fks VALUES
        (N'FK_EmployeeBadges_Badges_BadgeId', N'BadgeId', N'Badges'),
        (N'FK_EmployeeBadges_Users_UserId', N'UserId', N'Users'),
        (N'FK_EmployeeBadges_Users_AwardedByUserId', N'AwardedByUserId', N'Users');
    IF EXISTS (
        SELECT 1 FROM @Fks e WHERE NOT EXISTS (
            SELECT 1 FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id=f.object_id
            WHERE f.name=e.FkName AND k.parent_object_id=OBJECT_ID(N'dbo.EmployeeBadges',N'U')
                AND k.referenced_object_id=OBJECT_ID(N'dbo.'+e.TargetTable,N'U')
                AND COL_NAME(k.parent_object_id,k.parent_column_id)=e.SourceColumn
                AND COL_NAME(k.referenced_object_id,k.referenced_column_id)=N'Id'
                AND f.delete_referential_action=0 AND f.update_referential_action=0 AND f.is_disabled=0 AND f.is_not_trusted=0
                AND (SELECT COUNT(*) FROM sys.foreign_key_columns x WHERE x.constraint_object_id=f.object_id)=1
        )
    ) OR (SELECT COUNT(*) FROM sys.check_constraints
        WHERE is_disabled=0 AND is_not_trusted=0 AND (
            (parent_object_id=OBJECT_ID(N'dbo.Badges') AND name IN (N'CK_Badges_Name',N'CK_Badges_RewardPoints'))
            OR (parent_object_id=OBJECT_ID(N'dbo.EmployeeBadges') AND name=N'CK_EmployeeBadges_AwardedPoints')
        ))<>3
        THROW 51708, N'FK hoặc CHECK huy hiệu không khớp migration.', 1;

    IF @AlreadyApplied=0 INSERT INTO dbo.__EFMigrationsHistory (MigrationId,ProductVersion) VALUES (@Migration,N'9.0.2');
    COMMIT TRANSACTION;
    SELECT @Migration AS MigrationId, @AlreadyApplied AS AlreadyApplied, DB_NAME() AS DatabaseName;
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
