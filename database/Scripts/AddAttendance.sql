-- Đích do người triển khai xác nhận trong cửa sổ query trước khi chạy toàn bộ file.
-- Áp dụng trên baseline AddNotifications đã đồng bộ. Xem quy trình backup trong database/updateSQL.txt.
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
    THROW 51200, N'Hãy điền @ExpectedInstance và @ExpectedDatabase đã xác minh trước khi chạy AddAttendance.', 1;

IF @ActualInstance IS NULL OR DB_ID() <= 4
    OR @ActualInstance COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
    OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
BEGIN
    SET @Message = CONCAT(N'Đích không khớp. Kết nối hiện tại: ', @ActualInstance, N' / ', DB_NAME(), N'.');
    THROW 51201, @Message, 1;
END;

IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51202, N'Cần quyền VIEW DEFINITION trên database đích để đối chiếu đầy đủ metadata.', 1;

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

    -- Dùng cùng khóa theo database với ReconcileMigrationHistory và AddNotifications.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51203, N'Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.', 1;

    DECLARE @MigrationId nvarchar(150) = N'20261201133748_AddAttendance';
    DECLARE @ProductVersion nvarchar(32) = N'9.0.2';
    DECLARE @ExpectedHistory TABLE (MigrationId nvarchar(150) PRIMARY KEY);
    INSERT INTO @ExpectedHistory VALUES
        (N'20261102064120_InitialAuthentication'),
        (N'20261107083846_AddShiftManagement'),
        (N'20261117041914_AddEmployeeProfiles'),
        (N'20261201064335_AddNotifications');

    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName) VALUES
        (N'__EFMigrationsHistory'), (N'Users'), (N'RefreshTokens'), (N'Shifts'),
        (N'ShiftAssignments'), (N'EmployeeProfiles'), (N'Notifications'), (N'Attendances');

    IF EXISTS (
        SELECT 1 FROM sys.objects
        WHERE name = N'Attendances' AND (schema_id <> SCHEMA_ID(N'dbo') OR type <> N'U')
    )
        THROW 51204, N'Tên Attendances đã được dùng cho đối tượng khác ngoài bảng dbo.Attendances.', 1;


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
    WHERE t.TableName NOT IN (N'__EFMigrationsHistory', N'Attendances');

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
        (N'Notifications', N'ReadAt', N'datetime2', 8, 7, 1),
        (N'Attendances', N'Id', N'uniqueidentifier', 16, 0, 0),
        (N'Attendances', N'UserId', N'uniqueidentifier', 16, 0, 0),
        (N'Attendances', N'OriginalShiftAssignmentId', N'uniqueidentifier', 16, 0, 0),
        (N'Attendances', N'ShiftAssignmentId', N'uniqueidentifier', 16, 0, 1),
        (N'Attendances', N'WorkDate', N'date', 3, 0, 0),
        (N'Attendances', N'ShiftName', N'nvarchar', 200, 0, 0),
        (N'Attendances', N'ScheduledStartUtc', N'datetime2', 8, 7, 0),
        (N'Attendances', N'ScheduledEndUtc', N'datetime2', 8, 7, 0),
        (N'Attendances', N'CheckedInAtUtc', N'datetime2', 8, 7, 0),
        (N'Attendances', N'CheckedOutAtUtc', N'datetime2', 8, 7, 1),
        (N'Attendances', N'ActualWorkingMinutes', N'int', 4, 0, 1),
        (N'Attendances', N'CreatedAt', N'datetime2', 8, 7, 0),
        (N'Attendances', N'UpdatedAt', N'datetime2', 8, 7, 1),
        (N'Attendances', N'CreatedBy', N'nvarchar', 72, 0, 1),
        (N'Attendances', N'UpdatedBy', N'nvarchar', 72, 0, 1);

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
        (N'Notifications', N'IX_Notifications_UserId_Unread', 0, 0, N'IsRead=0'),
        (N'Attendances', N'IX_Attendances_OriginalShiftAssignmentId', 0, 1, N''),
        (N'Attendances', N'IX_Attendances_ShiftAssignmentId', 0, 0, N''),
        (N'Attendances', N'IX_Attendances_UserId_CheckedInAtUtc_Id', 0, 0, N''),
        (N'Attendances', N'IX_Attendances_UserId_Open', 0, 1, N'CheckedOutAtUtcISNULL');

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
        (N'IX_Notifications_UserId_Unread', 1, N'UserId', 0),
        (N'IX_Attendances_OriginalShiftAssignmentId', 1, N'OriginalShiftAssignmentId', 0),
        (N'IX_Attendances_ShiftAssignmentId', 1, N'ShiftAssignmentId', 0),
        (N'IX_Attendances_UserId_CheckedInAtUtc_Id', 1, N'UserId', 0),
        (N'IX_Attendances_UserId_CheckedInAtUtc_Id', 2, N'CheckedInAtUtc', 1),
        (N'IX_Attendances_UserId_CheckedInAtUtc_Id', 3, N'Id', 1),
        (N'IX_Attendances_UserId_Open', 1, N'UserId', 0);

    DECLARE @ForeignKeys TABLE (
        TableName sysname, ForeignKeyName sysname, ColumnName sysname, TargetTable sysname, DeleteAction tinyint
    );
    INSERT INTO @ForeignKeys VALUES
        (N'RefreshTokens', N'FK_RefreshTokens_Users_UserId', N'UserId', N'Users', 1),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Shifts_ShiftId', N'ShiftId', N'Shifts', 0),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Users_EmployeeId', N'EmployeeId', N'Users', 0),
        (N'EmployeeProfiles', N'FK_EmployeeProfiles_Users_UserId', N'UserId', N'Users', 0),
        (N'Notifications', N'FK_Notifications_Users_UserId', N'UserId', N'Users', 0),
        (N'Attendances', N'FK_Attendances_Users_UserId', N'UserId', N'Users', 0),
        (N'Attendances', N'FK_Attendances_ShiftAssignments_ShiftAssignmentId', N'ShiftAssignmentId', N'ShiftAssignments', 2);

    -- SQL Server chuẩn hóa biểu thức CHECK trong bảng tạm của batch con trước khi so sánh.
    -- Giữ nguyên dấu ngoặc có ý nghĩa trong biểu thức, đặc biệt với cặp trạng thái Check-out.
    DECLARE @Checks TABLE (ConstraintName sysname PRIMARY KEY, Definition nvarchar(max) NOT NULL);
    INSERT INTO @Checks (ConstraintName, Definition)
    EXEC sys.sp_executesql N'
        CREATE TABLE #HRShiftManagementAttendanceCheckTemplate (
            [MinEmployees] int NOT NULL, [MaxEmployees] int NOT NULL,
            [StartTime] time(0) NOT NULL, [EndTime] time(0) NOT NULL,
            [Type] nvarchar(30) NOT NULL, [IsRead] bit NOT NULL, [ReadAt] datetime2 NULL,
            [ScheduledStartUtc] datetime2 NOT NULL, [ScheduledEndUtc] datetime2 NOT NULL,
            [CheckedInAtUtc] datetime2 NOT NULL, [CheckedOutAtUtc] datetime2 NULL, [ActualWorkingMinutes] int NULL,
            [ShiftAssignmentId] uniqueidentifier NULL, [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
            CHECK ([MinEmployees] >= 1 AND [MaxEmployees] >= [MinEmployees]),
            CHECK ([StartTime] <> [EndTime]),
            CHECK ([Type] IN (''ShiftAssigned'', ''ShiftUpdated'')),
            CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL)),
            CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
            CHECK ([CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]),
            CHECK ([ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0),
            CHECK (([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR
                   ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)),
            CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId])
        );
        SELECT CASE
            WHEN CHARINDEX(N''[MinEmployees]'', definition) > 0 THEN N''CK_Shifts_Employees''
            WHEN CHARINDEX(N''[StartTime]'', definition) > 0 THEN N''CK_Shifts_Time''
            WHEN CHARINDEX(N''[Type]'', definition) > 0 THEN N''CK_Notifications_Type''
            WHEN CHARINDEX(N''[IsRead]'', definition) > 0 THEN N''CK_Notifications_ReadState''
            WHEN CHARINDEX(N''[ScheduledEndUtc]'', definition) > 0 THEN N''CK_Attendances_ScheduledTime''
            WHEN CHARINDEX(N''[CheckedInAtUtc]'', definition) > 0 THEN N''CK_Attendances_CheckedOutAt''
            WHEN CHARINDEX(N''[CheckedOutAtUtc]'', definition) > 0 THEN N''CK_Attendances_CheckOutState''
            WHEN CHARINDEX(N''[ActualWorkingMinutes]'', definition) > 0 THEN N''CK_Attendances_ActualWorkingMinutes''
            WHEN CHARINDEX(N''[OriginalShiftAssignmentId]'', definition) > 0 THEN N''CK_Attendances_ShiftAssignment''
        END, definition
        FROM tempdb.sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N''tempdb..#HRShiftManagementAttendanceCheckTemplate'');';

    DECLARE @ExpectedChecks TABLE (ConstraintName sysname PRIMARY KEY, TableName sysname NOT NULL);
    INSERT INTO @ExpectedChecks VALUES
        (N'CK_Shifts_Employees', N'Shifts'),
        (N'CK_Shifts_Time', N'Shifts'),
        (N'CK_Notifications_Type', N'Notifications'),
        (N'CK_Notifications_ReadState', N'Notifications'),
        (N'CK_Attendances_ScheduledTime', N'Attendances'),
        (N'CK_Attendances_CheckedOutAt', N'Attendances'),
        (N'CK_Attendances_CheckOutState', N'Attendances'),
        (N'CK_Attendances_ActualWorkingMinutes', N'Attendances'),
        (N'CK_Attendances_ShiftAssignment', N'Attendances');

    IF (SELECT COUNT(*) FROM @Checks) <> (SELECT COUNT(*) FROM @ExpectedChecks)
        THROW 51205, N'Không lấy được đầy đủ định nghĩa chuẩn cho CHECK constraints.', 1;

    DECLARE @History TABLE (
        MigrationId nvarchar(150) COLLATE Latin1_General_100_BIN2 PRIMARY KEY,
        ProductVersion nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL
    );
    DECLARE @AttendanceId int;
    DECLARE @HasAttendanceHistory bit;
    DECLARE @Applied bit = 0;

    -- Một quy trình xác minh dùng chung cho baseline, sau triển khai và khi chạy lại.
    WHILE 1 = 1
    BEGIN
        SET @Message = NULL;
        UPDATE @Tables SET ObjectId = OBJECT_ID(N'dbo.' + QUOTENAME(TableName), N'U');

        SELECT TOP (1) @Message = CONCAT(N'Thiếu bảng nền dbo.', TableName, N'.')
        FROM @Tables
        WHERE ObjectId IS NULL AND TableName <> N'Attendances'
        ORDER BY TableName;
        IF @Message IS NOT NULL
            THROW 51206, @Message, 1;

        -- Khóa bảng lịch sử đến cuối transaction để tránh ghi đồng thời ngoài bộ script.
        DELETE FROM @History;
        INSERT INTO @History (MigrationId, ProductVersion)
        EXEC sys.sp_executesql N'
            SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory WITH (TABLOCKX, HOLDLOCK);';

        SELECT TOP (1) @Message = CONCAT(N'Migration ngoài baseline của script: ', h.MigrationId, N'.')
        FROM @History AS h
        WHERE h.MigrationId <> @MigrationId COLLATE Latin1_General_100_BIN2
            AND NOT EXISTS (SELECT 1 FROM @ExpectedHistory AS e WHERE e.MigrationId COLLATE Latin1_General_100_BIN2 = h.MigrationId)
        ORDER BY h.MigrationId;
        IF @Message IS NOT NULL
            THROW 51207, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'Thiếu migration nền ', e.MigrationId, N'. Đối chiếu theo database/updateSQL.txt.')
        FROM @ExpectedHistory AS e
        WHERE NOT EXISTS (SELECT 1 FROM @History AS h WHERE h.MigrationId = e.MigrationId COLLATE Latin1_General_100_BIN2)
        ORDER BY e.MigrationId;
        IF @Message IS NOT NULL
            THROW 51208, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'ProductVersion không khớp cho ', MigrationId, N': ', ProductVersion,
            N'. Kỳ vọng ', @ProductVersion, N'.')
        FROM @History
        WHERE ProductVersion <> @ProductVersion COLLATE Latin1_General_100_BIN2
        ORDER BY MigrationId;
        IF @Message IS NOT NULL
            THROW 51209, @Message, 1;

        SELECT @AttendanceId = ObjectId FROM @Tables WHERE TableName = N'Attendances';
        SET @HasAttendanceHistory = CASE WHEN EXISTS (
            SELECT 1 FROM @History WHERE MigrationId = @MigrationId COLLATE Latin1_General_100_BIN2
        ) THEN 1 ELSE 0 END;

        IF @AttendanceId IS NOT NULL AND @HasAttendanceHistory = 0
            THROW 51210, N'dbo.Attendances đã tồn tại nhưng thiếu AddAttendance trong lịch sử. Cần audit riêng.', 1;
        IF @AttendanceId IS NULL AND @HasAttendanceHistory = 1
            THROW 51211, N'Lịch sử đã có AddAttendance nhưng thiếu bảng dbo.Attendances. Cần audit riêng.', 1;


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
            OR c.is_hidden = 1 OR c.is_sparse = 1 OR c.is_rowguidcol = 1 OR c.is_filestream = 1 OR c.rule_object_id <> 0
            OR (e.ColumnName IN (N'IsRevoked', N'IsRead') AND defaults.Expression NOT IN (N'0', N'convertbit,0', N'cast0asbit'))
            OR (e.ColumnName NOT IN (N'IsRevoked', N'IsRead') AND c.default_object_id <> 0)
        ORDER BY e.TableName, e.ColumnName;
        IF @Message IS NOT NULL
            THROW 51212, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'Cột ngoài thiết kế tại dbo.', t.TableName, N'.', c.name, N'.')
        FROM @Tables AS t
        JOIN sys.columns AS c ON c.object_id = t.ObjectId
        WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
        ORDER BY t.TableName, c.column_id;
        IF @Message IS NOT NULL
            THROW 51213, @Message, 1;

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
            THROW 51214, @Message, 1;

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
            THROW 51215, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'CHECK constraint thiếu hay khác thiết kế tại dbo.', t.TableName, N'.', e.ConstraintName, N'.')
        FROM @ExpectedChecks AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN @Checks AS definition ON definition.ConstraintName = e.ConstraintName
        LEFT JOIN sys.check_constraints AS c ON c.parent_object_id = t.ObjectId AND c.name = e.ConstraintName
        WHERE c.object_id IS NULL OR definition.Definition IS NULL
            OR c.definition COLLATE Latin1_General_100_BIN2 <> definition.Definition COLLATE Latin1_General_100_BIN2
            OR c.is_disabled = 1 OR c.is_not_trusted = 1 OR c.is_not_for_replication = 1
        ORDER BY t.TableName, e.ConstraintName;
        IF @Message IS NOT NULL
            THROW 51216, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N'dbo.', t.TableName, N' có thêm index, FK, CHECK, trigger hoặc loại bảng ngoài thiết kế.')
        FROM @Tables AS t
        JOIN sys.tables AS actual ON actual.object_id = t.ObjectId
        WHERE (SELECT COUNT(*) FROM sys.indexes WHERE object_id = t.ObjectId AND index_id > 0)
                <> (SELECT COUNT(*) FROM @Indexes AS e WHERE e.TableName = t.TableName)
            OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = t.ObjectId)
                <> (SELECT COUNT(*) FROM @ForeignKeys AS e WHERE e.TableName = t.TableName)
            OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE referenced_object_id = t.ObjectId)
                <> (SELECT COUNT(*) FROM @ForeignKeys AS e
                    JOIN @Tables AS source ON source.TableName = e.TableName AND source.ObjectId IS NOT NULL
                    WHERE e.TargetTable = t.TableName)
            OR (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = t.ObjectId)
                <> (SELECT COUNT(*) FROM @ExpectedChecks AS e WHERE e.TableName = t.TableName)
            OR EXISTS (SELECT 1 FROM sys.triggers WHERE parent_id = t.ObjectId)
            OR actual.temporal_type <> 0 OR actual.is_memory_optimized = 1 OR actual.is_filetable = 1
            OR actual.is_node = 1 OR actual.is_edge = 1
        ORDER BY t.TableName;
        IF @Message IS NOT NULL
            THROW 51217, @Message, 1;

        IF @AttendanceId IS NOT NULL
            BREAK;
        IF @Applied = 1
            THROW 51218, N'Không tìm thấy schema Attendances sau khi triển khai. Transaction sẽ rollback.', 1;

        SELECT TOP (1) @Message = CONCAT(N'Tên đối tượng dbo.', o.name, N' đã được dùng. Cần audit trước khi triển khai.')
        FROM sys.objects AS o
        WHERE o.schema_id = SCHEMA_ID(N'dbo') AND (
            o.name = N'PK_Attendances'
            OR EXISTS (SELECT 1 FROM @ForeignKeys AS f WHERE f.TableName = N'Attendances' AND f.ForeignKeyName = o.name)
            OR EXISTS (SELECT 1 FROM @ExpectedChecks AS e WHERE e.TableName = N'Attendances' AND e.ConstraintName = o.name)
        )
        ORDER BY o.name;
        IF @Message IS NOT NULL
            THROW 51219, @Message, 1;

        -- DDL và lịch sử lấy từ migrations script AddNotifications -> AddAttendance.
        -- Bỏ GO và chỉ định dbo để chạy trong cùng transaction với bước xác minh.
        EXEC sys.sp_executesql N'
            CREATE TABLE [dbo].[Attendances] (
                [Id] uniqueidentifier NOT NULL,
                [UserId] uniqueidentifier NOT NULL,
                [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
                [ShiftAssignmentId] uniqueidentifier NULL,
                [WorkDate] date NOT NULL,
                [ShiftName] nvarchar(100) NOT NULL,
                [ScheduledStartUtc] datetime2(7) NOT NULL,
                [ScheduledEndUtc] datetime2(7) NOT NULL,
                [CheckedInAtUtc] datetime2(7) NOT NULL,
                [CheckedOutAtUtc] datetime2(7) NULL,
                [ActualWorkingMinutes] int NULL,
                [CreatedAt] datetime2 NOT NULL,
                [UpdatedAt] datetime2 NULL,
                [CreatedBy] nvarchar(36) NULL,
                [UpdatedBy] nvarchar(36) NULL,
                CONSTRAINT [PK_Attendances] PRIMARY KEY ([Id]),
                CONSTRAINT [CK_Attendances_ActualWorkingMinutes] CHECK ([ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0),
                CONSTRAINT [CK_Attendances_CheckedOutAt] CHECK ([CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]),
                CONSTRAINT [CK_Attendances_CheckOutState] CHECK (([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)),
                CONSTRAINT [CK_Attendances_ScheduledTime] CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
                CONSTRAINT [CK_Attendances_ShiftAssignment] CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]),
                CONSTRAINT [FK_Attendances_ShiftAssignments_ShiftAssignmentId] FOREIGN KEY ([ShiftAssignmentId]) REFERENCES [dbo].[ShiftAssignments] ([Id]) ON DELETE SET NULL,
                CONSTRAINT [FK_Attendances_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
            );

            CREATE UNIQUE INDEX [IX_Attendances_OriginalShiftAssignmentId] ON [dbo].[Attendances] ([OriginalShiftAssignmentId]);

            CREATE INDEX [IX_Attendances_ShiftAssignmentId] ON [dbo].[Attendances] ([ShiftAssignmentId]);

            CREATE INDEX [IX_Attendances_UserId_CheckedInAtUtc_Id] ON [dbo].[Attendances] ([UserId], [CheckedInAtUtc] DESC, [Id] DESC);

            CREATE UNIQUE INDEX [IX_Attendances_UserId_Open] ON [dbo].[Attendances] ([UserId]) WHERE [CheckedOutAtUtc] IS NULL;

            INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
            VALUES (N''20261201133748_AddAttendance'', N''9.0.2'');';
        SET @Applied = 1;
    END;

    COMMIT TRANSACTION;

    SELECT @ActualInstance AS InstanceName, DB_NAME() AS DatabaseName,
        @MigrationId AS MigrationId, @ProductVersion AS ProductVersion,
        CASE WHEN @Applied = 1 THEN N'Đã triển khai và xác minh AddAttendance.'
             ELSE N'AddAttendance đã đồng bộ. Đã xác minh schema và migration history.' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
