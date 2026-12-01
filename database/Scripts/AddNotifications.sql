-- Đích: database Development HRShiftManagementDb của từng thành viên.
-- Chạy toàn bộ file trong SSMS sau khi backup và review. Chọn đúng database trong cửa sổ query.
-- Điều kiện: schema và lịch sử của ba EF Core migration trước AddNotifications phải khớp.
-- Nếu bảng Notifications và bản ghi migration đều đã có và cùng hợp lệ, script chỉ xác minh.
SET NOCOUNT ON;

IF @@TRANCOUNT <> 0
BEGIN
    -- RAISERROR giữ nguyên transaction của người gọi, kể cả khi XACT_ABORT đang bật.
    RAISERROR(N'Hãy mở cửa sổ query mới không có transaction đang chạy.', 16, 1);
    RETURN;
END;

IF DB_NAME() <> N'HRShiftManagementDb'
    THROW 51000, N'Hãy chọn database HRShiftManagementDb trên instance Development đã xác minh.', 1;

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

    -- Khóa theo database để hai phiên chạy cùng script không cùng tạo bảng.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;

    IF @LockResult < 0
        THROW 51002, N'Không lấy được khóa cho AddNotifications. Hãy kiểm tra phiên chạy SQL khác.', 1;

    DECLARE @Message nvarchar(2048);
    DECLARE @NotificationMigration nvarchar(150) = N'20261201064335_AddNotifications';
    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName, ObjectId)
    SELECT name, OBJECT_ID(N'dbo.' + name, N'U')
    FROM (VALUES
        (N'__EFMigrationsHistory'), (N'Users'), (N'RefreshTokens'), (N'Shifts'),
        (N'ShiftAssignments'), (N'EmployeeProfiles'), (N'Notifications')
    ) AS expected(name);

    SELECT TOP (1) @Message = CONCAT(N'Thiếu bảng dbo.', TableName, N' trong schema nền.')
    FROM @Tables
    WHERE ObjectId IS NULL AND TableName <> N'Notifications'
    ORDER BY TableName;
    IF @Message IS NOT NULL
        THROW 51003, @Message, 1;

    DECLARE @NotificationId int = (SELECT ObjectId FROM @Tables WHERE TableName = N'Notifications');
    IF EXISTS (SELECT 1 FROM sys.objects WHERE name = N'Notifications'
        AND (schema_id <> SCHEMA_ID(N'dbo') OR type <> N'U'))
        THROW 51004, N'Phát hiện đối tượng Notifications khác bảng dbo.Notifications. Cần đối chiếu schema.', 1;

    -- Độ dài lấy theo byte từ sys.columns. Cột nvarchar dùng hai byte cho mỗi đơn vị độ dài.
    DECLARE @Columns TABLE (
        TableName sysname NOT NULL, ColumnName sysname NOT NULL, TypeName sysname NOT NULL,
        MaxLength smallint NOT NULL, Scale tinyint NOT NULL, IsNullable bit NOT NULL,
        PRIMARY KEY (TableName, ColumnName)
    );
    INSERT INTO @Columns
    SELECT t.TableName, c.ColumnName, c.TypeName, c.MaxLength, c.Scale, c.IsNullable
    FROM @Tables AS t
    CROSS JOIN (VALUES
        (N'Id', N'uniqueidentifier', 16, 0, 0),
        (N'CreatedAt', N'datetime2', 8, 7, 0), (N'UpdatedAt', N'datetime2', 8, 7, 1),
        (N'CreatedBy', N'nvarchar', -1, 0, 1), (N'UpdatedBy', N'nvarchar', -1, 0, 1)
    ) AS c(ColumnName, TypeName, MaxLength, Scale, IsNullable)
    WHERE t.TableName <> N'__EFMigrationsHistory';

    INSERT INTO @Columns VALUES
        (N'__EFMigrationsHistory', N'MigrationId', N'nvarchar', 300, 0, 0),
        (N'__EFMigrationsHistory', N'ProductVersion', N'nvarchar', 64, 0, 0),
        (N'Users', N'FullName', N'nvarchar', 400, 0, 0),
        (N'Users', N'Email', N'nvarchar', 512, 0, 0),
        (N'Users', N'PasswordHash', N'nvarchar', -1, 0, 0),
        (N'Users', N'Role', N'nvarchar', 100, 0, 0),
        (N'Users', N'Status', N'nvarchar', 100, 0, 0),
        (N'Users', N'PhoneNumber', N'nvarchar', 40, 0, 1),
        (N'Users', N'LastLoginAt', N'datetime2', 8, 7, 1),
        (N'RefreshTokens', N'TokenHash', N'nvarchar', 256, 0, 0),
        (N'RefreshTokens', N'ExpiryDate', N'datetime2', 8, 7, 0),
        (N'RefreshTokens', N'IsRevoked', N'bit', 1, 0, 0),
        (N'RefreshTokens', N'RevokedAt', N'datetime2', 8, 7, 1),
        (N'RefreshTokens', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'Shifts', N'Name', N'nvarchar', 200, 0, 0),
        (N'Shifts', N'StartTime', N'time', 3, 0, 0),
        (N'Shifts', N'EndTime', N'time', 3, 0, 0),
        (N'Shifts', N'MinEmployees', N'int', 4, 0, 0),
        (N'Shifts', N'MaxEmployees', N'int', 4, 0, 0),
        (N'ShiftAssignments', N'ShiftId', N'uniqueidentifier', 16, 0, 0),
        (N'ShiftAssignments', N'EmployeeId', N'uniqueidentifier', 16, 0, 0),
        (N'ShiftAssignments', N'WorkDate', N'date', 3, 0, 0),
        (N'EmployeeProfiles', N'UserId', N'uniqueidentifier', 16, 0, 1),
        (N'EmployeeProfiles', N'EmployeeCode', N'nvarchar', 48, 0, 0),
        (N'EmployeeProfiles', N'FullName', N'nvarchar', 400, 0, 0),
        (N'EmployeeProfiles', N'PhoneNumber', N'nvarchar', 40, 0, 0),
        (N'EmployeeProfiles', N'DateOfBirth', N'date', 3, 0, 0),
        (N'EmployeeProfiles', N'Position', N'nvarchar', 200, 0, 0),
        (N'EmployeeProfiles', N'Department', N'nvarchar', 200, 0, 0),
        (N'EmployeeProfiles', N'Email', N'nvarchar', 512, 0, 1),
        (N'EmployeeProfiles', N'Address', N'nvarchar', 600, 0, 1),
        (N'EmployeeProfiles', N'JoinedOn', N'date', 3, 0, 1),
        (N'EmployeeProfiles', N'Notes', N'nvarchar', 4000, 0, 1),
        (N'EmployeeProfiles', N'Status', N'nvarchar', 60, 0, 0),
        (N'Notifications', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'Notifications', N'Title', N'nvarchar', 300, 0, 0),
        (N'Notifications', N'Message', N'nvarchar', 2000, 0, 0),
        (N'Notifications', N'Type', N'nvarchar', 60, 0, 0),
        (N'Notifications', N'ShiftName', N'nvarchar', 200, 0, 0),
        (N'Notifications', N'WorkDate', N'date', 3, 0, 0),
        (N'Notifications', N'StartTime', N'time', 3, 0, 0),
        (N'Notifications', N'EndTime', N'time', 3, 0, 0),
        (N'Notifications', N'IsRead', N'bit', 1, 0, 0),
        (N'Notifications', N'ReadAt', N'datetime2', 8, 7, 1);

    SELECT TOP (1) @Message = CONCAT(N'Cột dbo.', e.TableName, N'.', e.ColumnName,
        N' bị thiếu hoặc không khớp kiểu, độ dài, nullability hoặc DEFAULT của EF Core.')
    FROM @Columns AS e
    JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
    LEFT JOIN sys.columns AS c ON c.object_id = t.ObjectId AND c.name = e.ColumnName
    LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
    CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
        LOWER(COALESCE(d.definition, N'')), N' ', N''), N'[', N''), N']', N''), N'(', N''), N')', N'')))
        AS defaults(Expression)
    WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName
        OR c.max_length <> e.MaxLength OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable
        OR c.is_identity = 1 OR c.is_computed = 1 OR c.generated_always_type <> 0
        OR (e.ColumnName IN (N'IsRevoked', N'IsRead') AND defaults.Expression NOT IN (N'0', N'convertbit,0', N'cast0asbit'))
        OR (e.ColumnName NOT IN (N'IsRevoked', N'IsRead') AND c.default_object_id <> 0)
    ORDER BY e.TableName, e.ColumnName;
    IF @Message IS NOT NULL
        THROW 51005, @Message, 1;

    SELECT TOP (1) @Message = CONCAT(N'Cột ngoài thiết kế tại dbo.', t.TableName, N'.', c.name, N'.')
    FROM @Tables AS t
    JOIN sys.columns AS c ON c.object_id = t.ObjectId
    WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
    ORDER BY t.TableName, c.column_id;
    IF @Message IS NOT NULL
        THROW 51006, @Message, 1;

    -- Kiểm tra các ID nền sau khi đã xác minh cột trong bảng lịch sử.
    DECLARE @History TABLE (MigrationId nvarchar(150) NOT NULL);
    INSERT INTO @History
        EXEC sys.sp_executesql N'SELECT MigrationId FROM dbo.__EFMigrationsHistory;';
    DECLARE @MissingHistory nvarchar(400) = CONCAT(
        CASE WHEN NOT EXISTS (SELECT 1 FROM @History WHERE MigrationId = N'20261102064120_InitialAuthentication')
            THEN N'InitialAuthentication; ' END,
        CASE WHEN NOT EXISTS (SELECT 1 FROM @History WHERE MigrationId = N'20261107083846_AddShiftManagement')
            THEN N'AddShiftManagement; ' END,
        CASE WHEN NOT EXISTS (SELECT 1 FROM @History WHERE MigrationId = N'20261117041914_AddEmployeeProfiles')
            THEN N'AddEmployeeProfiles; ' END
    );
    IF @MissingHistory <> N''
    BEGIN
        SET @Message = CONCAT(N'Các bảng nền đã tồn tại nhưng lịch sử EF Core thiếu: ', @MissingHistory,
            N' Dừng và báo nhóm để đối chiếu schema và duyệt phương án xử lý riêng.');
        THROW 51007, @Message, 1;
    END;

    DECLARE @HasNotificationHistory bit = CASE WHEN EXISTS (
        SELECT 1 FROM @History WHERE MigrationId = @NotificationMigration
    ) THEN 1 ELSE 0 END;
    IF @NotificationId IS NULL AND @HasNotificationHistory = 1
        THROW 51008, N'Lịch sử ghi đã áp dụng AddNotifications nhưng thiếu bảng dbo.Notifications.', 1;

    DECLARE @Indexes TABLE (
        TableName sysname NOT NULL, IndexName sysname PRIMARY KEY, IsPrimaryKey bit NOT NULL,
        IsUnique bit NOT NULL, FilterExpression nvarchar(100) NOT NULL
    );
    INSERT INTO @Indexes
    SELECT TableName, CONCAT(N'PK_', TableName), 1, 1, N'' FROM @Tables;
    INSERT INTO @Indexes VALUES
        (N'Users', N'IX_Users_Email', 0, 1, N''),
        (N'RefreshTokens', N'IX_RefreshTokens_TokenHash', 0, 1, N''),
        (N'RefreshTokens', N'IX_RefreshTokens_UserId', 0, 0, N''),
        (N'Shifts', N'IX_Shifts_Name', 0, 1, N''),
        (N'ShiftAssignments', N'IX_ShiftAssignments_EmployeeId', 0, 0, N''),
        (N'ShiftAssignments', N'IX_ShiftAssignments_ShiftId_WorkDate', 0, 0, N''),
        (N'EmployeeProfiles', N'IX_EmployeeProfiles_EmployeeCode', 0, 1, N''),
        (N'EmployeeProfiles', N'IX_EmployeeProfiles_UserId', 0, 1, N'UserIdISNOTNULL'),
        (N'Notifications', N'IX_Notifications_UserId_CreatedAt_Id', 0, 0, N''),
        (N'Notifications', N'IX_Notifications_UserId_Unread', 0, 0, N'IsRead=0');

    DECLARE @IndexKeys TABLE (
        IndexName sysname NOT NULL, KeyOrder tinyint NOT NULL, ColumnName sysname NOT NULL,
        IsDescending bit NOT NULL, PRIMARY KEY (IndexName, KeyOrder)
    );
    INSERT INTO @IndexKeys
    SELECT IndexName, 1, CASE WHEN TableName = N'__EFMigrationsHistory' THEN N'MigrationId' ELSE N'Id' END, 0
    FROM @Indexes WHERE IsPrimaryKey = 1;
    INSERT INTO @IndexKeys VALUES
        (N'IX_Users_Email', 1, N'Email', 0),
        (N'IX_RefreshTokens_TokenHash', 1, N'TokenHash', 0),
        (N'IX_RefreshTokens_UserId', 1, N'UserId', 0),
        (N'IX_Shifts_Name', 1, N'Name', 0),
        (N'IX_ShiftAssignments_EmployeeId', 1, N'EmployeeId', 0),
        (N'IX_ShiftAssignments_ShiftId_WorkDate', 1, N'ShiftId', 0),
        (N'IX_ShiftAssignments_ShiftId_WorkDate', 2, N'WorkDate', 0),
        (N'IX_EmployeeProfiles_EmployeeCode', 1, N'EmployeeCode', 0),
        (N'IX_EmployeeProfiles_UserId', 1, N'UserId', 0),
        (N'IX_Notifications_UserId_CreatedAt_Id', 1, N'UserId', 0),
        (N'IX_Notifications_UserId_CreatedAt_Id', 2, N'CreatedAt', 1),
        (N'IX_Notifications_UserId_CreatedAt_Id', 3, N'Id', 1),
        (N'IX_Notifications_UserId_Unread', 1, N'UserId', 0);

    SELECT TOP (1) @Message = CONCAT(N'PK hoặc index thiếu hay khác thiết kế tại dbo.',
        e.TableName, N'.', e.IndexName, N'.')
    FROM @Indexes AS e
    JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
    LEFT JOIN sys.indexes AS i ON i.object_id = t.ObjectId AND i.name = e.IndexName
    CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
        COALESCE(i.filter_definition, N''), N' ', N''), N'[', N''), N']', N''), N'(', N''), N')', N'')))
        AS filter(Expression)
    OUTER APPLY (
        SELECT COUNT(*) AS TotalKeys, COUNT(k.ColumnName) AS MatchingKeys
        FROM sys.index_columns AS ic
        JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
        LEFT JOIN @IndexKeys AS k ON k.IndexName = e.IndexName AND k.KeyOrder = ic.key_ordinal
            AND k.ColumnName = c.name AND k.IsDescending = ic.is_descending_key AND ic.is_included_column = 0
        WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id
    ) AS indexKeys
    WHERE i.index_id IS NULL OR i.is_primary_key <> e.IsPrimaryKey OR i.is_unique <> e.IsUnique
        OR i.type <> CASE WHEN e.IsPrimaryKey = 1 THEN 1 ELSE 2 END
        OR i.is_disabled = 1 OR i.is_hypothetical = 1 OR i.ignore_dup_key = 1
        OR i.is_unique_constraint = 1 OR i.has_filter <> CASE WHEN e.FilterExpression = N'' THEN 0 ELSE 1 END
        OR UPPER(filter.Expression) <> UPPER(e.FilterExpression)
        OR indexKeys.TotalKeys <> indexKeys.MatchingKeys
        OR indexKeys.MatchingKeys <> (SELECT COUNT(*) FROM @IndexKeys AS k WHERE k.IndexName = e.IndexName)
    ORDER BY e.TableName, e.IndexName;
    IF @Message IS NOT NULL
        THROW 51009, @Message, 1;

    DECLARE @ForeignKeys TABLE (
        TableName sysname, ForeignKeyName sysname, ColumnName sysname, TargetTable sysname, DeleteAction tinyint
    );
    INSERT INTO @ForeignKeys VALUES
        (N'RefreshTokens', N'FK_RefreshTokens_Users_UserId', N'UserId', N'Users', 1),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Shifts_ShiftId', N'ShiftId', N'Shifts', 0),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Users_EmployeeId', N'EmployeeId', N'Users', 0),
        (N'EmployeeProfiles', N'FK_EmployeeProfiles_Users_UserId', N'UserId', N'Users', 0),
        (N'Notifications', N'FK_Notifications_Users_UserId', N'UserId', N'Users', 0);

    SELECT TOP (1) @Message = CONCAT(N'FK thiếu hay khác thiết kế tại dbo.', e.TableName, N'.', e.ForeignKeyName, N'.')
    FROM @ForeignKeys AS e
    JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
    JOIN @Tables AS target ON target.TableName = e.TargetTable
    LEFT JOIN sys.foreign_keys AS f ON f.parent_object_id = t.ObjectId AND f.name = e.ForeignKeyName
    WHERE f.object_id IS NULL OR f.referenced_object_id <> target.ObjectId
        OR f.delete_referential_action <> e.DeleteAction OR f.update_referential_action <> 0
        OR f.is_disabled = 1 OR f.is_not_trusted = 1 OR f.is_not_for_replication = 1
        OR (SELECT COUNT(*) FROM sys.foreign_key_columns WHERE constraint_object_id = f.object_id) <> 1
        OR NOT EXISTS (
            SELECT 1 FROM sys.foreign_key_columns AS fc
            JOIN sys.columns AS source ON source.object_id = fc.parent_object_id AND source.column_id = fc.parent_column_id
            JOIN sys.columns AS referenced ON referenced.object_id = fc.referenced_object_id AND referenced.column_id = fc.referenced_column_id
            WHERE fc.constraint_object_id = f.object_id AND source.name = e.ColumnName AND referenced.name = N'Id'
        )
    ORDER BY e.TableName, e.ForeignKeyName;
    IF @Message IS NOT NULL
        THROW 51010, @Message, 1;

    -- Để SQL Server chuẩn hóa CHECK như khi tạo bảng thật. Bảng tạm chỉ tồn tại trong batch con.
    DECLARE @ShiftEmployeesCheck nvarchar(max);
    DECLARE @ShiftTimeCheck nvarchar(max);
    DECLARE @NotificationTypeCheck nvarchar(max);
    DECLARE @NotificationReadCheck nvarchar(max);
    EXEC sys.sp_executesql N'
        CREATE TABLE #HRShiftManagementCheckTemplate (
            [MinEmployees] int NOT NULL, [MaxEmployees] int NOT NULL,
            [StartTime] time(0) NOT NULL, [EndTime] time(0) NOT NULL,
            [Type] nvarchar(30) NOT NULL, [IsRead] bit NOT NULL, [ReadAt] datetime2 NULL,
            CHECK ([MinEmployees] >= 1 AND [MaxEmployees] >= [MinEmployees]),
            CHECK ([StartTime] <> [EndTime]),
            CHECK ([Type] IN (''ShiftAssigned'', ''ShiftUpdated'')),
            CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL))
        );
        SELECT
            @ShiftEmployees = MAX(CASE WHEN CHARINDEX(N''[MinEmployees]'', definition) > 0 THEN definition END),
            @ShiftTime = MAX(CASE WHEN CHARINDEX(N''[StartTime]'', definition) > 0 THEN definition END),
            @NotificationType = MAX(CASE WHEN CHARINDEX(N''[Type]'', definition) > 0 THEN definition END),
            @NotificationRead = MAX(CASE WHEN CHARINDEX(N''[IsRead]'', definition) > 0 THEN definition END)
        FROM tempdb.sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N''tempdb..#HRShiftManagementCheckTemplate'');',
        N'@ShiftEmployees nvarchar(max) OUTPUT, @ShiftTime nvarchar(max) OUTPUT,
          @NotificationType nvarchar(max) OUTPUT, @NotificationRead nvarchar(max) OUTPUT',
        @ShiftEmployees = @ShiftEmployeesCheck OUTPUT, @ShiftTime = @ShiftTimeCheck OUTPUT,
        @NotificationType = @NotificationTypeCheck OUTPUT, @NotificationRead = @NotificationReadCheck OUTPUT;

    SELECT TOP (1) @Message = CONCAT(N'CHECK constraint thiếu hay khác thiết kế tại dbo.',
        e.TableName, N'.', e.ConstraintName, N'.')
    FROM (VALUES
        (N'Shifts', N'CK_Shifts_Employees', @ShiftEmployeesCheck),
        (N'Shifts', N'CK_Shifts_Time', @ShiftTimeCheck),
        (N'Notifications', N'CK_Notifications_Type', @NotificationTypeCheck),
        (N'Notifications', N'CK_Notifications_ReadState', @NotificationReadCheck)
    ) AS e(TableName, ConstraintName, Definition)
    JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
    LEFT JOIN sys.check_constraints AS c ON c.parent_object_id = t.ObjectId AND c.name = e.ConstraintName
    WHERE c.object_id IS NULL OR e.Definition IS NULL
        OR c.definition COLLATE Latin1_General_100_BIN2 <> e.Definition COLLATE Latin1_General_100_BIN2
        OR c.is_disabled = 1 OR c.is_not_trusted = 1 OR c.is_not_for_replication = 1
    ORDER BY e.TableName, e.ConstraintName;
    IF @Message IS NOT NULL
        THROW 51011, @Message, 1;

    IF @NotificationId IS NOT NULL
    BEGIN
        IF (SELECT COUNT(*) FROM sys.indexes WHERE object_id = @NotificationId AND index_id > 0) <> 3
            OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = @NotificationId) <> 1
            OR (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = @NotificationId) <> 2
            OR EXISTS (SELECT 1 FROM sys.triggers WHERE parent_id = @NotificationId)
            OR EXISTS (SELECT 1 FROM sys.tables WHERE object_id = @NotificationId
                AND (temporal_type <> 0 OR is_memory_optimized = 1))
            THROW 51012, N'dbo.Notifications có cấu trúc ngoài thiết kế. Cần review trước khi tiếp tục.', 1;

        IF @HasNotificationHistory = 0
            THROW 51013, N'dbo.Notifications đã tồn tại nhưng không có bản ghi AddNotifications. Cần đối chiếu lịch sử riêng.', 1;
    END
    ELSE
    BEGIN
        CREATE TABLE [dbo].[Notifications] (
            [Id] uniqueidentifier NOT NULL,
            [UserId] uniqueidentifier NOT NULL,
            [Title] nvarchar(150) NOT NULL,
            [Message] nvarchar(1000) NOT NULL,
            [Type] nvarchar(30) NOT NULL,
            [ShiftName] nvarchar(100) NOT NULL,
            [WorkDate] date NOT NULL,
            [StartTime] time(0) NOT NULL,
            [EndTime] time(0) NOT NULL,
            [IsRead] bit NOT NULL DEFAULT CAST(0 AS bit),
            [ReadAt] datetime2 NULL,
            [CreatedAt] datetime2 NOT NULL,
            [UpdatedAt] datetime2 NULL,
            [CreatedBy] nvarchar(max) NULL,
            [UpdatedBy] nvarchar(max) NULL,
            CONSTRAINT [PK_Notifications] PRIMARY KEY ([Id]),
            CONSTRAINT [CK_Notifications_ReadState] CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL)),
            CONSTRAINT [CK_Notifications_Type] CHECK ([Type] IN ('ShiftAssigned', 'ShiftUpdated')),
            CONSTRAINT [FK_Notifications_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id]) ON DELETE NO ACTION
        );

        CREATE INDEX [IX_Notifications_UserId_CreatedAt_Id]
        ON [dbo].[Notifications] ([UserId], [CreatedAt] DESC, [Id] DESC);

        CREATE INDEX [IX_Notifications_UserId_Unread]
        ON [dbo].[Notifications] ([UserId]) WHERE [IsRead] = 0;

        -- Ghi nhận migration vừa được áp dụng trong cùng transaction với DDL.
        EXEC sys.sp_executesql
            N'INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@MigrationId, N''9.0.2'');',
            N'@MigrationId nvarchar(150)', @MigrationId = @NotificationMigration;
    END;

    COMMIT TRANSACTION;

    SELECT DB_NAME() AS DatabaseName, @NotificationMigration AS MigrationId,
        CASE WHEN @HasNotificationHistory = 1 THEN N'Schema và lịch sử đã khớp.'
             ELSE N'Đã áp dụng AddNotifications.' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
