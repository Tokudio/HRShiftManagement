-- SQL tổng hợp độc lập. Điền đúng instance/database và chạy toàn bộ file sau khi xác minh backup.
-- Hỗ trợ prefix #3 đến #15 của chuỗi 9.0.2 (có hoặc chưa có 20261214014107_AddInternalNewsTables) để đồng bộ đủ 16 migration. Nếu một bước lỗi, rollback cả đợt.
-- Các batch bên dưới lấy từ script từng migration, dùng chung transaction của script tổng hợp.
DECLARE @ExpectedInstance sysname = NULL;
DECLARE @ExpectedDatabase sysname = NULL;
SET NOCOUNT ON;
IF @@TRANCOUNT <> 0
BEGIN
    RAISERROR(N'Mở query mới không có transaction.',16,1);
    RETURN;
END;
IF NULLIF(TRIM(@ExpectedInstance),N'') IS NULL OR NULLIF(TRIM(@ExpectedDatabase),N'') IS NULL
   OR DB_ID()<=4
   OR ISNULL(CONVERT(sysname,SERVERPROPERTY(N'ServerName')),N'') COLLATE Latin1_General_100_CI_AS <> @ExpectedInstance COLLATE Latin1_General_100_CI_AS
   OR DATALENGTH(CONVERT(sysname,SERVERPROPERTY(N'ServerName'))) <> DATALENGTH(@ExpectedInstance)
   OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
   OR DATALENGTH(DB_NAME())<>DATALENGTH(@ExpectedDatabase)
   OR DATABASEPROPERTYEX(DB_NAME(),N'Updateability') <> N'READ_WRITE'
    THROW 51720,N'Đích cập nhật chưa được xác minh.',1;
IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(),N'DATABASE',N'VIEW DEFINITION'),0)<>1
    THROW 51721,N'Cần quyền VIEW DEFINITION.',1;

SET XACT_ABORT ON;
SET IMPLICIT_TRANSACTIONS OFF;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @TeamLock int;
    EXEC @TeamLock=sys.sp_getapplock @Resource=N'HRShiftManagement:AddNotifications',
        @LockMode='Exclusive',@LockOwner='Transaction',@LockTimeout=10000;
    IF COALESCE(@TeamLock,-999) NOT IN (0,1)
        THROW 51722,N'Đang có phiên triển khai khác.',1;

    IF OBJECT_ID(N'dbo.__EFMigrationsHistory',N'U') IS NULL
        THROW 51723,N'Thiếu migration history. Audit baseline trước.',1;

    DECLARE @InternalNewsMigration nvarchar(150) = N'20261214014107_AddInternalNewsTables';
    DECLARE @TeamMigrations TABLE (Step int PRIMARY KEY, Id nvarchar(150) UNIQUE);
    INSERT INTO @TeamMigrations VALUES
        (1, N'20261102064120_InitialAuthentication'),
        (2, N'20261107083846_AddShiftManagement'),
        (3, N'20261117041914_AddEmployeeProfiles'),
        (4, N'20261201064335_AddNotifications'),
        (5, N'20261201133748_AddAttendance'),
        (6, N'20261202021603_AddLeaveRequests'),
        (7, N'20261202090215_AddShiftChangeRequests'),
        (8, N'20261206032034_AddLeaveRequestReview'),
        (9, N'20261214025313_AddEmployeeSalaryRates'),
        (10, N'20261215001219_AddPayrollManagement'),
        (11, N'20261215012725_AddEmployeeAchievements'),
        (12, N'20261221022409_AddEmployeeAdminMessaging'),
        (13, N'20261223143320_AddShiftChangeRequestReview'),
        (14, N'20261225145830_AddMessageAttachments'),
        (15, N'20261225161730_UpdateAttendanceAndPayrollWorkflow');
    DECLARE @HasInternalNews bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory
        WHERE MigrationId = @InternalNewsMigration AND ProductVersion = N'9.0.2'
    ) THEN 1 ELSE 0 END;
    DECLARE @BeforeTotal int = (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory);
    DECLARE @Before int = (
        SELECT COUNT(*) FROM dbo.__EFMigrationsHistory
        WHERE MigrationId <> @InternalNewsMigration
    );
    IF @Before NOT BETWEEN 3 AND 15
       OR EXISTS (SELECT Id FROM @TeamMigrations WHERE Step<=@Before
                 EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion=N'9.0.2')
       OR EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory h
                   WHERE h.ProductVersion<>N'9.0.2'
                      OR (h.MigrationId<>@InternalNewsMigration AND NOT EXISTS
                          (SELECT 1 FROM @TeamMigrations e WHERE e.Step<=@Before AND e.Id=h.MigrationId)))
        THROW 51724,N'Migration history không phải prefix hỗ trợ. Dừng và audit.',1;

    DECLARE @TeamTables TABLE (Name sysname PRIMARY KEY, Introduced int);
    INSERT INTO @TeamTables VALUES
        (N'Users', 1),
        (N'RefreshTokens', 1),
        (N'Shifts', 2),
        (N'ShiftAssignments', 2),
        (N'EmployeeProfiles', 3),
        (N'Notifications', 4),
        (N'Attendances', 5),
        (N'LeaveRequests', 6),
        (N'ShiftChangeRequests', 7),
        (N'EmployeeSalaryRates', 9),
        (N'Payrolls', 10),
        (N'PayrollItems', 10),
        (N'Badges', 11),
        (N'EmployeeBadges', 11),
        (N'Conversations', 12),
        (N'Messages', 12),
        (N'PayrollShiftEntries', 15);
    IF EXISTS (
        SELECT 1 FROM @TeamTables
        WHERE (Introduced<=@Before AND OBJECT_ID(N'dbo.'+Name,N'U') IS NULL)
           OR (Introduced>@Before AND OBJECT_ID(N'dbo.'+Name) IS NOT NULL)
    )
        THROW 51725,N'Bảng hiện có không khớp migration history. Dừng để audit.',1;

    IF @HasInternalNews = 1 AND (
        OBJECT_ID(N'dbo.InternalPosts', N'U') IS NULL
        OR OBJECT_ID(N'dbo.InternalPostLikes', N'U') IS NULL
    )
        THROW 51725,N'Lịch sử đã có AddInternalNewsTables nhưng thiếu bảng InternalPosts hoặc InternalPostLikes.',1;

    -- Nếu DB đã có AddInternalNewsTables nhưng chưa chạy hết #4..#11, tạm tách dòng history trong transaction
    -- để các batch kiểm tra prefix #4..#11 chạy an toàn, sau đó ghi nhận lại ở bước AddInternalNewsTables.
    IF @HasInternalNews = 1 AND @Before < 11
    BEGIN
        DELETE FROM dbo.__EFMigrationsHistory WHERE MigrationId = @InternalNewsMigration;
    END;

    IF @Before>=8 AND (
        SELECT COUNT(*) FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.LeaveRequests',N'U')
            AND c.is_nullable=1 AND c.default_object_id=0 AND c.is_computed=0 AND (
               (c.name=N'RejectionReason' AND TYPE_NAME(c.user_type_id)=N'nvarchar' AND c.max_length=2000)
               OR (c.name=N'ReviewedAtUtc' AND TYPE_NAME(c.user_type_id)=N'datetime2' AND c.scale=7)
               OR (c.name=N'ReviewedByUserId' AND TYPE_NAME(c.user_type_id)=N'uniqueidentifier')
            )
    )<>3
        THROW 51726,N'Leave Review đã ghi history nhưng schema không tương thích.',1;
    IF @Before>=9 AND NOT EXISTS(
        SELECT 1 FROM sys.columns c WHERE c.object_id=OBJECT_ID(N'dbo.EmployeeSalaryRates',N'U')
          AND c.name=N'HourlyRate' AND TYPE_NAME(c.user_type_id)=N'decimal' AND c.precision=18 AND c.scale=2 AND c.is_nullable=0
    )
        THROW 51727,N'EmployeeSalaryRates không tương thích.',1;
    IF @Before>=10 AND (
        ISNULL(COL_LENGTH(N'dbo.PayrollItems',N'EvidenceJson'),0)<>-1
        OR ISNULL(COL_LENGTH(N'dbo.Payrolls',N'PreviewHash'),0)<>64
    )
        THROW 51728,N'Snapshot Payroll không tương thích.',1;

    -- AddNotifications
    IF @Before<4
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;

    -- Khóa theo database để hai phiên chạy cùng script không cùng tạo bảng.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''HRShiftManagement:AddNotifications'',
        @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'',
        @LockTimeout = 10000;

    IF @LockResult < 0
        THROW 51002, N''Không lấy được khóa cho AddNotifications. Hãy kiểm tra phiên chạy SQL khác.'', 1;

    DECLARE @Message nvarchar(2048);
    DECLARE @NotificationMigration nvarchar(150) = N''20261201064335_AddNotifications'';
    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName, ObjectId)
    SELECT name, OBJECT_ID(N''dbo.'' + name, N''U'')
    FROM (VALUES
        (N''__EFMigrationsHistory''), (N''Users''), (N''RefreshTokens''), (N''Shifts''),
        (N''ShiftAssignments''), (N''EmployeeProfiles''), (N''Notifications'')
    ) AS expected(name);

    SELECT TOP (1) @Message = CONCAT(N''Thiếu bảng dbo.'', TableName, N'' trong schema nền.'')
    FROM @Tables
    WHERE ObjectId IS NULL AND TableName <> N''Notifications''
    ORDER BY TableName;
    IF @Message IS NOT NULL
        THROW 51003, @Message, 1;

    DECLARE @NotificationId int = (SELECT ObjectId FROM @Tables WHERE TableName = N''Notifications'');
    IF EXISTS (SELECT 1 FROM sys.objects WHERE name = N''Notifications''
        AND (schema_id <> SCHEMA_ID(N''dbo'') OR type <> N''U''))
        THROW 51004, N''Phát hiện đối tượng Notifications khác bảng dbo.Notifications. Cần đối chiếu schema.'', 1;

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
        (N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''CreatedAt'', N''datetime2'', 8, 7, 0), (N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''CreatedBy'', N''nvarchar'', -1, 0, 1), (N''UpdatedBy'', N''nvarchar'', -1, 0, 1)
    ) AS c(ColumnName, TypeName, MaxLength, Scale, IsNullable)
    WHERE t.TableName <> N''__EFMigrationsHistory'';

    INSERT INTO @Columns VALUES
        (N''__EFMigrationsHistory'', N''MigrationId'', N''nvarchar'', 300, 0, 0),
        (N''__EFMigrationsHistory'', N''ProductVersion'', N''nvarchar'', 64, 0, 0),
        (N''Users'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''Users'', N''Email'', N''nvarchar'', 512, 0, 0),
        (N''Users'', N''PasswordHash'', N''nvarchar'', -1, 0, 0),
        (N''Users'', N''Role'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''Status'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''PhoneNumber'', N''nvarchar'', 40, 0, 1),
        (N''Users'', N''LastLoginAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''TokenHash'', N''nvarchar'', 256, 0, 0),
        (N''RefreshTokens'', N''ExpiryDate'', N''datetime2'', 8, 7, 0),
        (N''RefreshTokens'', N''IsRevoked'', N''bit'', 1, 0, 0),
        (N''RefreshTokens'', N''RevokedAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Shifts'', N''Name'', N''nvarchar'', 200, 0, 0),
        (N''Shifts'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''MinEmployees'', N''int'', 4, 0, 0),
        (N''Shifts'', N''MaxEmployees'', N''int'', 4, 0, 0),
        (N''ShiftAssignments'', N''ShiftId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''EmployeeId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''UserId'', N''uniqueidentifier'', 16, 0, 1),
        (N''EmployeeProfiles'', N''EmployeeCode'', N''nvarchar'', 48, 0, 0),
        (N''EmployeeProfiles'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''EmployeeProfiles'', N''PhoneNumber'', N''nvarchar'', 40, 0, 0),
        (N''EmployeeProfiles'', N''DateOfBirth'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''Position'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Department'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Email'', N''nvarchar'', 512, 0, 1),
        (N''EmployeeProfiles'', N''Address'', N''nvarchar'', 600, 0, 1),
        (N''EmployeeProfiles'', N''JoinedOn'', N''date'', 3, 0, 1),
        (N''EmployeeProfiles'', N''Notes'', N''nvarchar'', 4000, 0, 1),
        (N''EmployeeProfiles'', N''Status'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Notifications'', N''Title'', N''nvarchar'', 300, 0, 0),
        (N''Notifications'', N''Message'', N''nvarchar'', 2000, 0, 0),
        (N''Notifications'', N''Type'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''Notifications'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''Notifications'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''IsRead'', N''bit'', 1, 0, 0),
        (N''Notifications'', N''ReadAt'', N''datetime2'', 8, 7, 1);

    SELECT TOP (1) @Message = CONCAT(N''Cột dbo.'', e.TableName, N''.'', e.ColumnName,
        N'' bị thiếu hoặc không khớp kiểu, độ dài, nullability hoặc DEFAULT của EF Core.'')
    FROM @Columns AS e
    JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
    LEFT JOIN sys.columns AS c ON c.object_id = t.ObjectId AND c.name = e.ColumnName
    LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
    CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
        LOWER(COALESCE(d.definition, N'''')), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
        AS defaults(Expression)
    WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName
        OR c.max_length <> e.MaxLength OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable
        OR c.is_identity = 1 OR c.is_computed = 1 OR c.generated_always_type <> 0
        OR (e.ColumnName IN (N''IsRevoked'', N''IsRead'') AND defaults.Expression NOT IN (N''0'', N''convertbit,0'', N''cast0asbit''))
        OR (e.ColumnName NOT IN (N''IsRevoked'', N''IsRead'') AND c.default_object_id <> 0)
    ORDER BY e.TableName, e.ColumnName;
    IF @Message IS NOT NULL
        THROW 51005, @Message, 1;

    SELECT TOP (1) @Message = CONCAT(N''Cột ngoài thiết kế tại dbo.'', t.TableName, N''.'', c.name, N''.'')
    FROM @Tables AS t
    JOIN sys.columns AS c ON c.object_id = t.ObjectId
    WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
    ORDER BY t.TableName, c.column_id;
    IF @Message IS NOT NULL
        THROW 51006, @Message, 1;

    -- Kiểm tra các ID nền sau khi đã xác minh cột trong bảng lịch sử.
    DECLARE @History TABLE (MigrationId nvarchar(150) NOT NULL);
    INSERT INTO @History
        EXEC sys.sp_executesql N''SELECT MigrationId FROM dbo.__EFMigrationsHistory;'';
    DECLARE @MissingHistory nvarchar(400) = CONCAT(
        CASE WHEN NOT EXISTS (SELECT 1 FROM @History WHERE MigrationId = N''20261102064120_InitialAuthentication'')
            THEN N''InitialAuthentication; '' END,
        CASE WHEN NOT EXISTS (SELECT 1 FROM @History WHERE MigrationId = N''20261107083846_AddShiftManagement'')
            THEN N''AddShiftManagement; '' END,
        CASE WHEN NOT EXISTS (SELECT 1 FROM @History WHERE MigrationId = N''20261117041914_AddEmployeeProfiles'')
            THEN N''AddEmployeeProfiles; '' END
    );
    IF @MissingHistory <> N''''
    BEGIN
        SET @Message = CONCAT(N''Các bảng nền đã tồn tại nhưng lịch sử EF Core thiếu: '', @MissingHistory,
            N'' Dừng và báo nhóm để đối chiếu schema và duyệt phương án xử lý riêng.'');
        THROW 51007, @Message, 1;
    END;

    DECLARE @HasNotificationHistory bit = CASE WHEN EXISTS (
        SELECT 1 FROM @History WHERE MigrationId = @NotificationMigration
    ) THEN 1 ELSE 0 END;
    IF @NotificationId IS NULL AND @HasNotificationHistory = 1
        THROW 51008, N''Lịch sử ghi đã áp dụng AddNotifications nhưng thiếu bảng dbo.Notifications.'', 1;

    DECLARE @Indexes TABLE (
        TableName sysname NOT NULL, IndexName sysname PRIMARY KEY, IsPrimaryKey bit NOT NULL,
        IsUnique bit NOT NULL, FilterExpression nvarchar(100) NOT NULL
    );
    INSERT INTO @Indexes
    SELECT TableName, CONCAT(N''PK_'', TableName), 1, 1, N'''' FROM @Tables;
    INSERT INTO @Indexes VALUES
        (N''Users'', N''IX_Users_Email'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_TokenHash'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_UserId'', 0, 0, N''''),
        (N''Shifts'', N''IX_Shifts_Name'', 0, 1, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_EmployeeId'', 0, 0, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_ShiftId_WorkDate'', 0, 0, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_EmployeeCode'', 0, 1, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_UserId'', 0, 1, N''UserIdISNOTNULL''),
        (N''Notifications'', N''IX_Notifications_UserId_CreatedAt_Id'', 0, 0, N''''),
        (N''Notifications'', N''IX_Notifications_UserId_Unread'', 0, 0, N''IsRead=0'');

    DECLARE @IndexKeys TABLE (
        IndexName sysname NOT NULL, KeyOrder tinyint NOT NULL, ColumnName sysname NOT NULL,
        IsDescending bit NOT NULL, PRIMARY KEY (IndexName, KeyOrder)
    );
    INSERT INTO @IndexKeys
    SELECT IndexName, 1, CASE WHEN TableName = N''__EFMigrationsHistory'' THEN N''MigrationId'' ELSE N''Id'' END, 0
    FROM @Indexes WHERE IsPrimaryKey = 1;
    INSERT INTO @IndexKeys VALUES
        (N''IX_Users_Email'', 1, N''Email'', 0),
        (N''IX_RefreshTokens_TokenHash'', 1, N''TokenHash'', 0),
        (N''IX_RefreshTokens_UserId'', 1, N''UserId'', 0),
        (N''IX_Shifts_Name'', 1, N''Name'', 0),
        (N''IX_ShiftAssignments_EmployeeId'', 1, N''EmployeeId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 1, N''ShiftId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 2, N''WorkDate'', 0),
        (N''IX_EmployeeProfiles_EmployeeCode'', 1, N''EmployeeCode'', 0),
        (N''IX_EmployeeProfiles_UserId'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 2, N''CreatedAt'', 1),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 3, N''Id'', 1),
        (N''IX_Notifications_UserId_Unread'', 1, N''UserId'', 0);

    SELECT TOP (1) @Message = CONCAT(N''PK hoặc index thiếu hay khác thiết kế tại dbo.'',
        e.TableName, N''.'', e.IndexName, N''.'')
    FROM @Indexes AS e
    JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
    LEFT JOIN sys.indexes AS i ON i.object_id = t.ObjectId AND i.name = e.IndexName
    CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
        COALESCE(i.filter_definition, N''''), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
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
        OR i.is_unique_constraint = 1 OR i.has_filter <> CASE WHEN e.FilterExpression = N'''' THEN 0 ELSE 1 END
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
        (N''RefreshTokens'', N''FK_RefreshTokens_Users_UserId'', N''UserId'', N''Users'', 1),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Shifts_ShiftId'', N''ShiftId'', N''Shifts'', 0),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Users_EmployeeId'', N''EmployeeId'', N''Users'', 0),
        (N''EmployeeProfiles'', N''FK_EmployeeProfiles_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Notifications'', N''FK_Notifications_Users_UserId'', N''UserId'', N''Users'', 0);

    SELECT TOP (1) @Message = CONCAT(N''FK thiếu hay khác thiết kế tại dbo.'', e.TableName, N''.'', e.ForeignKeyName, N''.'')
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
            WHERE fc.constraint_object_id = f.object_id AND source.name = e.ColumnName AND referenced.name = N''Id''
        )
    ORDER BY e.TableName, e.ForeignKeyName;
    IF @Message IS NOT NULL
        THROW 51010, @Message, 1;

    -- Để SQL Server chuẩn hóa CHECK như khi tạo bảng thật. Bảng tạm chỉ tồn tại trong batch con.
    DECLARE @ShiftEmployeesCheck nvarchar(max);
    DECLARE @ShiftTimeCheck nvarchar(max);
    DECLARE @NotificationTypeCheck nvarchar(max);
    DECLARE @NotificationReadCheck nvarchar(max);
    EXEC sys.sp_executesql N''
        CREATE TABLE #HRShiftManagementCheckTemplate (
            [MinEmployees] int NOT NULL, [MaxEmployees] int NOT NULL,
            [StartTime] time(0) NOT NULL, [EndTime] time(0) NOT NULL,
            [Type] nvarchar(30) NOT NULL, [IsRead] bit NOT NULL, [ReadAt] datetime2 NULL,
            CHECK ([MinEmployees] >= 1 AND [MaxEmployees] >= [MinEmployees]),
            CHECK ([StartTime] <> [EndTime]),
            CHECK ([Type] IN (''''ShiftAssigned'''', ''''ShiftUpdated'''')),
            CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL))
        );
        SELECT
            @ShiftEmployees = MAX(CASE WHEN CHARINDEX(N''''[MinEmployees]'''', definition) > 0 THEN definition END),
            @ShiftTime = MAX(CASE WHEN CHARINDEX(N''''[StartTime]'''', definition) > 0 THEN definition END),
            @NotificationType = MAX(CASE WHEN CHARINDEX(N''''[Type]'''', definition) > 0 THEN definition END),
            @NotificationRead = MAX(CASE WHEN CHARINDEX(N''''[IsRead]'''', definition) > 0 THEN definition END)
        FROM tempdb.sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N''''tempdb..#HRShiftManagementCheckTemplate'''');'',
        N''@ShiftEmployees nvarchar(max) OUTPUT, @ShiftTime nvarchar(max) OUTPUT,
          @NotificationType nvarchar(max) OUTPUT, @NotificationRead nvarchar(max) OUTPUT'',
        @ShiftEmployees = @ShiftEmployeesCheck OUTPUT, @ShiftTime = @ShiftTimeCheck OUTPUT,
        @NotificationType = @NotificationTypeCheck OUTPUT, @NotificationRead = @NotificationReadCheck OUTPUT;

    SELECT TOP (1) @Message = CONCAT(N''CHECK constraint thiếu hay khác thiết kế tại dbo.'',
        e.TableName, N''.'', e.ConstraintName, N''.'')
    FROM (VALUES
        (N''Shifts'', N''CK_Shifts_Employees'', @ShiftEmployeesCheck),
        (N''Shifts'', N''CK_Shifts_Time'', @ShiftTimeCheck),
        (N''Notifications'', N''CK_Notifications_Type'', @NotificationTypeCheck),
        (N''Notifications'', N''CK_Notifications_ReadState'', @NotificationReadCheck)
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
            THROW 51012, N''dbo.Notifications có cấu trúc ngoài thiết kế. Cần review trước khi tiếp tục.'', 1;

        IF @HasNotificationHistory = 0
            THROW 51013, N''dbo.Notifications đã tồn tại nhưng không có bản ghi AddNotifications. Cần đối chiếu lịch sử riêng.'', 1;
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
            CONSTRAINT [CK_Notifications_Type] CHECK ([Type] IN (''ShiftAssigned'', ''ShiftUpdated'')),
            CONSTRAINT [FK_Notifications_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id]) ON DELETE NO ACTION
        );

        CREATE INDEX [IX_Notifications_UserId_CreatedAt_Id]
        ON [dbo].[Notifications] ([UserId], [CreatedAt] DESC, [Id] DESC);

        CREATE INDEX [IX_Notifications_UserId_Unread]
        ON [dbo].[Notifications] ([UserId]) WHERE [IsRead] = 0;

        -- Ghi nhận migration vừa được áp dụng trong cùng transaction với DDL.
        EXEC sys.sp_executesql
            N''INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@MigrationId, N''''9.0.2'''');'',
            N''@MigrationId nvarchar(150)'', @MigrationId = @NotificationMigration;
    END;

    COMMIT TRANSACTION;

    SELECT DB_NAME() AS DatabaseName, @NotificationMigration AS MigrationId,
        CASE WHEN @HasNotificationHistory = 1 THEN N''Schema và lịch sử đã khớp.''
             ELSE N''Đã áp dụng AddNotifications.'' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddAttendance
    IF @Before<5
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;

    -- Dùng cùng khóa theo database với ReconcileMigrationHistory và AddNotifications.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''HRShiftManagement:AddNotifications'',
        @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51203, N''Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.'', 1;

    DECLARE @MigrationId nvarchar(150) = N''20261201133748_AddAttendance'';
    DECLARE @ProductVersion nvarchar(32) = N''9.0.2'';
    DECLARE @ExpectedHistory TABLE (MigrationId nvarchar(150) PRIMARY KEY);
    INSERT INTO @ExpectedHistory VALUES
        (N''20261102064120_InitialAuthentication''),
        (N''20261107083846_AddShiftManagement''),
        (N''20261117041914_AddEmployeeProfiles''),
        (N''20261201064335_AddNotifications'');

    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName) VALUES
        (N''__EFMigrationsHistory''), (N''Users''), (N''RefreshTokens''), (N''Shifts''),
        (N''ShiftAssignments''), (N''EmployeeProfiles''), (N''Notifications''), (N''Attendances'');

    IF EXISTS (
        SELECT 1 FROM sys.objects
        WHERE name = N''Attendances'' AND (schema_id <> SCHEMA_ID(N''dbo'') OR type <> N''U'')
    )
        THROW 51204, N''Tên Attendances đã được dùng cho đối tượng khác ngoài bảng dbo.Attendances.'', 1;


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
        (N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''CreatedAt'', N''datetime2'', 8, 7, 0), (N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''CreatedBy'', N''nvarchar'', -1, 0, 1), (N''UpdatedBy'', N''nvarchar'', -1, 0, 1)
    ) AS c(ColumnName, TypeName, MaxLength, Scale, IsNullable)
    WHERE t.TableName NOT IN (N''__EFMigrationsHistory'', N''Attendances'');

    INSERT INTO @Columns VALUES
        (N''__EFMigrationsHistory'', N''MigrationId'', N''nvarchar'', 300, 0, 0),
        (N''__EFMigrationsHistory'', N''ProductVersion'', N''nvarchar'', 64, 0, 0),
        (N''Users'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''Users'', N''Email'', N''nvarchar'', 512, 0, 0),
        (N''Users'', N''PasswordHash'', N''nvarchar'', -1, 0, 0),
        (N''Users'', N''Role'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''Status'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''PhoneNumber'', N''nvarchar'', 40, 0, 1),
        (N''Users'', N''LastLoginAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''TokenHash'', N''nvarchar'', 256, 0, 0),
        (N''RefreshTokens'', N''ExpiryDate'', N''datetime2'', 8, 7, 0),
        (N''RefreshTokens'', N''IsRevoked'', N''bit'', 1, 0, 0),
        (N''RefreshTokens'', N''RevokedAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Shifts'', N''Name'', N''nvarchar'', 200, 0, 0),
        (N''Shifts'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''MinEmployees'', N''int'', 4, 0, 0),
        (N''Shifts'', N''MaxEmployees'', N''int'', 4, 0, 0),
        (N''ShiftAssignments'', N''ShiftId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''EmployeeId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''UserId'', N''uniqueidentifier'', 16, 0, 1),
        (N''EmployeeProfiles'', N''EmployeeCode'', N''nvarchar'', 48, 0, 0),
        (N''EmployeeProfiles'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''EmployeeProfiles'', N''PhoneNumber'', N''nvarchar'', 40, 0, 0),
        (N''EmployeeProfiles'', N''DateOfBirth'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''Position'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Department'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Email'', N''nvarchar'', 512, 0, 1),
        (N''EmployeeProfiles'', N''Address'', N''nvarchar'', 600, 0, 1),
        (N''EmployeeProfiles'', N''JoinedOn'', N''date'', 3, 0, 1),
        (N''EmployeeProfiles'', N''Notes'', N''nvarchar'', 4000, 0, 1),
        (N''EmployeeProfiles'', N''Status'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Notifications'', N''Title'', N''nvarchar'', 300, 0, 0),
        (N''Notifications'', N''Message'', N''nvarchar'', 2000, 0, 0),
        (N''Notifications'', N''Type'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''Notifications'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''Notifications'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''IsRead'', N''bit'', 1, 0, 0),
        (N''Notifications'', N''ReadAt'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''OriginalShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''ShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 1),
        (N''Attendances'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''Attendances'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''Attendances'', N''ScheduledStartUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''ScheduledEndUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''CheckedInAtUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''CheckedOutAtUtc'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''ActualWorkingMinutes'', N''int'', 4, 0, 1),
        (N''Attendances'', N''CreatedAt'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''CreatedBy'', N''nvarchar'', 72, 0, 1),
        (N''Attendances'', N''UpdatedBy'', N''nvarchar'', 72, 0, 1);

    DECLARE @Indexes TABLE (
        TableName sysname NOT NULL, IndexName sysname PRIMARY KEY, IsPrimaryKey bit NOT NULL,
        IsUnique bit NOT NULL, FilterExpression nvarchar(100) NOT NULL
    );
    INSERT INTO @Indexes
    SELECT TableName, CONCAT(N''PK_'', TableName), 1, 1, N'''' FROM @Tables;
    INSERT INTO @Indexes VALUES
        (N''Users'', N''IX_Users_Email'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_TokenHash'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_UserId'', 0, 0, N''''),
        (N''Shifts'', N''IX_Shifts_Name'', 0, 1, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_EmployeeId'', 0, 0, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_ShiftId_WorkDate'', 0, 0, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_EmployeeCode'', 0, 1, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_UserId'', 0, 1, N''UserIdISNOTNULL''),
        (N''Notifications'', N''IX_Notifications_UserId_CreatedAt_Id'', 0, 0, N''''),
        (N''Notifications'', N''IX_Notifications_UserId_Unread'', 0, 0, N''IsRead=0''),
        (N''Attendances'', N''IX_Attendances_OriginalShiftAssignmentId'', 0, 1, N''''),
        (N''Attendances'', N''IX_Attendances_ShiftAssignmentId'', 0, 0, N''''),
        (N''Attendances'', N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 0, 0, N''''),
        (N''Attendances'', N''IX_Attendances_UserId_Open'', 0, 1, N''CheckedOutAtUtcISNULL'');

    DECLARE @IndexKeys TABLE (
        IndexName sysname NOT NULL, KeyOrder tinyint NOT NULL, ColumnName sysname NOT NULL,
        IsDescending bit NOT NULL, PRIMARY KEY (IndexName, KeyOrder)
    );
    INSERT INTO @IndexKeys
    SELECT IndexName, 1, CASE WHEN TableName = N''__EFMigrationsHistory'' THEN N''MigrationId'' ELSE N''Id'' END, 0
    FROM @Indexes WHERE IsPrimaryKey = 1;
    INSERT INTO @IndexKeys VALUES
        (N''IX_Users_Email'', 1, N''Email'', 0),
        (N''IX_RefreshTokens_TokenHash'', 1, N''TokenHash'', 0),
        (N''IX_RefreshTokens_UserId'', 1, N''UserId'', 0),
        (N''IX_Shifts_Name'', 1, N''Name'', 0),
        (N''IX_ShiftAssignments_EmployeeId'', 1, N''EmployeeId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 1, N''ShiftId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 2, N''WorkDate'', 0),
        (N''IX_EmployeeProfiles_EmployeeCode'', 1, N''EmployeeCode'', 0),
        (N''IX_EmployeeProfiles_UserId'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 2, N''CreatedAt'', 1),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 3, N''Id'', 1),
        (N''IX_Notifications_UserId_Unread'', 1, N''UserId'', 0),
        (N''IX_Attendances_OriginalShiftAssignmentId'', 1, N''OriginalShiftAssignmentId'', 0),
        (N''IX_Attendances_ShiftAssignmentId'', 1, N''ShiftAssignmentId'', 0),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 1, N''UserId'', 0),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 2, N''CheckedInAtUtc'', 1),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 3, N''Id'', 1),
        (N''IX_Attendances_UserId_Open'', 1, N''UserId'', 0);

    DECLARE @ForeignKeys TABLE (
        TableName sysname, ForeignKeyName sysname, ColumnName sysname, TargetTable sysname, DeleteAction tinyint
    );
    INSERT INTO @ForeignKeys VALUES
        (N''RefreshTokens'', N''FK_RefreshTokens_Users_UserId'', N''UserId'', N''Users'', 1),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Shifts_ShiftId'', N''ShiftId'', N''Shifts'', 0),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Users_EmployeeId'', N''EmployeeId'', N''Users'', 0),
        (N''EmployeeProfiles'', N''FK_EmployeeProfiles_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Notifications'', N''FK_Notifications_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Attendances'', N''FK_Attendances_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Attendances'', N''FK_Attendances_ShiftAssignments_ShiftAssignmentId'', N''ShiftAssignmentId'', N''ShiftAssignments'', 2);

    -- SQL Server chuẩn hóa biểu thức CHECK trong bảng tạm của batch con trước khi so sánh.
    -- Giữ nguyên dấu ngoặc có ý nghĩa trong biểu thức, đặc biệt với cặp trạng thái Check-out.
    DECLARE @Checks TABLE (ConstraintName sysname PRIMARY KEY, Definition nvarchar(max) NOT NULL);
    INSERT INTO @Checks (ConstraintName, Definition)
    EXEC sys.sp_executesql N''
        CREATE TABLE #HRShiftManagementAttendanceCheckTemplate (
            [MinEmployees] int NOT NULL, [MaxEmployees] int NOT NULL,
            [StartTime] time(0) NOT NULL, [EndTime] time(0) NOT NULL,
            [Type] nvarchar(30) NOT NULL, [IsRead] bit NOT NULL, [ReadAt] datetime2 NULL,
            [ScheduledStartUtc] datetime2 NOT NULL, [ScheduledEndUtc] datetime2 NOT NULL,
            [CheckedInAtUtc] datetime2 NOT NULL, [CheckedOutAtUtc] datetime2 NULL, [ActualWorkingMinutes] int NULL,
            [ShiftAssignmentId] uniqueidentifier NULL, [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
            CHECK ([MinEmployees] >= 1 AND [MaxEmployees] >= [MinEmployees]),
            CHECK ([StartTime] <> [EndTime]),
            CHECK ([Type] IN (''''ShiftAssigned'''', ''''ShiftUpdated'''')),
            CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL)),
            CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
            CHECK ([CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]),
            CHECK ([ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0),
            CHECK (([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR
                   ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)),
            CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId])
        );
        SELECT CASE
            WHEN CHARINDEX(N''''[MinEmployees]'''', definition) > 0 THEN N''''CK_Shifts_Employees''''
            WHEN CHARINDEX(N''''[StartTime]'''', definition) > 0 THEN N''''CK_Shifts_Time''''
            WHEN CHARINDEX(N''''[Type]'''', definition) > 0 THEN N''''CK_Notifications_Type''''
            WHEN CHARINDEX(N''''[IsRead]'''', definition) > 0 THEN N''''CK_Notifications_ReadState''''
            WHEN CHARINDEX(N''''[ScheduledEndUtc]'''', definition) > 0 THEN N''''CK_Attendances_ScheduledTime''''
            WHEN CHARINDEX(N''''[CheckedInAtUtc]'''', definition) > 0 THEN N''''CK_Attendances_CheckedOutAt''''
            WHEN CHARINDEX(N''''[CheckedOutAtUtc]'''', definition) > 0 THEN N''''CK_Attendances_CheckOutState''''
            WHEN CHARINDEX(N''''[ActualWorkingMinutes]'''', definition) > 0 THEN N''''CK_Attendances_ActualWorkingMinutes''''
            WHEN CHARINDEX(N''''[OriginalShiftAssignmentId]'''', definition) > 0 THEN N''''CK_Attendances_ShiftAssignment''''
        END, definition
        FROM tempdb.sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N''''tempdb..#HRShiftManagementAttendanceCheckTemplate'''');'';

    DECLARE @ExpectedChecks TABLE (ConstraintName sysname PRIMARY KEY, TableName sysname NOT NULL);
    INSERT INTO @ExpectedChecks VALUES
        (N''CK_Shifts_Employees'', N''Shifts''),
        (N''CK_Shifts_Time'', N''Shifts''),
        (N''CK_Notifications_Type'', N''Notifications''),
        (N''CK_Notifications_ReadState'', N''Notifications''),
        (N''CK_Attendances_ScheduledTime'', N''Attendances''),
        (N''CK_Attendances_CheckedOutAt'', N''Attendances''),
        (N''CK_Attendances_CheckOutState'', N''Attendances''),
        (N''CK_Attendances_ActualWorkingMinutes'', N''Attendances''),
        (N''CK_Attendances_ShiftAssignment'', N''Attendances'');

    IF (SELECT COUNT(*) FROM @Checks) <> (SELECT COUNT(*) FROM @ExpectedChecks)
        THROW 51205, N''Không lấy được đầy đủ định nghĩa chuẩn cho CHECK constraints.'', 1;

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
        UPDATE @Tables SET ObjectId = OBJECT_ID(N''dbo.'' + QUOTENAME(TableName), N''U'');

        SELECT TOP (1) @Message = CONCAT(N''Thiếu bảng nền dbo.'', TableName, N''.'')
        FROM @Tables
        WHERE ObjectId IS NULL AND TableName <> N''Attendances''
        ORDER BY TableName;
        IF @Message IS NOT NULL
            THROW 51206, @Message, 1;

        -- Khóa bảng lịch sử đến cuối transaction để tránh ghi đồng thời ngoài bộ script.
        DELETE FROM @History;
        INSERT INTO @History (MigrationId, ProductVersion)
        EXEC sys.sp_executesql N''
            SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory WITH (TABLOCKX, HOLDLOCK);'';

        SELECT TOP (1) @Message = CONCAT(N''Migration ngoài baseline của script: '', h.MigrationId, N''.'')
        FROM @History AS h
        WHERE h.MigrationId <> @MigrationId COLLATE Latin1_General_100_BIN2
            AND NOT EXISTS (SELECT 1 FROM @ExpectedHistory AS e WHERE e.MigrationId COLLATE Latin1_General_100_BIN2 = h.MigrationId)
        ORDER BY h.MigrationId;
        IF @Message IS NOT NULL
            THROW 51207, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''Thiếu migration nền '', e.MigrationId, N''. Đối chiếu theo database/updateSQL.txt.'')
        FROM @ExpectedHistory AS e
        WHERE NOT EXISTS (SELECT 1 FROM @History AS h WHERE h.MigrationId = e.MigrationId COLLATE Latin1_General_100_BIN2)
        ORDER BY e.MigrationId;
        IF @Message IS NOT NULL
            THROW 51208, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''ProductVersion không khớp cho '', MigrationId, N'': '', ProductVersion,
            N''. Kỳ vọng '', @ProductVersion, N''.'')
        FROM @History
        WHERE ProductVersion <> @ProductVersion COLLATE Latin1_General_100_BIN2
        ORDER BY MigrationId;
        IF @Message IS NOT NULL
            THROW 51209, @Message, 1;

        SELECT @AttendanceId = ObjectId FROM @Tables WHERE TableName = N''Attendances'';
        SET @HasAttendanceHistory = CASE WHEN EXISTS (
            SELECT 1 FROM @History WHERE MigrationId = @MigrationId COLLATE Latin1_General_100_BIN2
        ) THEN 1 ELSE 0 END;

        IF @AttendanceId IS NOT NULL AND @HasAttendanceHistory = 0
            THROW 51210, N''dbo.Attendances đã tồn tại nhưng thiếu AddAttendance trong lịch sử. Cần audit riêng.'', 1;
        IF @AttendanceId IS NULL AND @HasAttendanceHistory = 1
            THROW 51211, N''Lịch sử đã có AddAttendance nhưng thiếu bảng dbo.Attendances. Cần audit riêng.'', 1;


        SELECT TOP (1) @Message = CONCAT(N''Cột dbo.'', e.TableName, N''.'', e.ColumnName,
            N'' bị thiếu hoặc không khớp kiểu, độ dài, nullability hoặc DEFAULT của EF Core.'')
        FROM @Columns AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.columns AS c ON c.object_id = t.ObjectId AND c.name = e.ColumnName
        LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            LOWER(COALESCE(d.definition, N'''')), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
            AS defaults(Expression)
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName
            OR c.max_length <> e.MaxLength OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable
            OR c.is_identity = 1 OR c.is_computed = 1 OR c.generated_always_type <> 0
            OR c.is_hidden = 1 OR c.is_sparse = 1 OR c.is_rowguidcol = 1 OR c.is_filestream = 1 OR c.rule_object_id <> 0
            OR (e.ColumnName IN (N''IsRevoked'', N''IsRead'') AND defaults.Expression NOT IN (N''0'', N''convertbit,0'', N''cast0asbit''))
            OR (e.ColumnName NOT IN (N''IsRevoked'', N''IsRead'') AND c.default_object_id <> 0)
        ORDER BY e.TableName, e.ColumnName;
        IF @Message IS NOT NULL
            THROW 51212, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''Cột ngoài thiết kế tại dbo.'', t.TableName, N''.'', c.name, N''.'')
        FROM @Tables AS t
        JOIN sys.columns AS c ON c.object_id = t.ObjectId
        WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
        ORDER BY t.TableName, c.column_id;
        IF @Message IS NOT NULL
            THROW 51213, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''PK hoặc index thiếu hay khác thiết kế tại dbo.'',
            e.TableName, N''.'', e.IndexName, N''.'')
        FROM @Indexes AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.indexes AS i ON i.object_id = t.ObjectId AND i.name = e.IndexName
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            COALESCE(i.filter_definition, N''''), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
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
            OR i.is_unique_constraint = 1 OR i.has_filter <> CASE WHEN e.FilterExpression = N'''' THEN 0 ELSE 1 END
            OR UPPER(filter.Expression) <> UPPER(e.FilterExpression)
            OR indexKeys.TotalKeys <> indexKeys.MatchingKeys
            OR indexKeys.MatchingKeys <> (SELECT COUNT(*) FROM @IndexKeys AS k WHERE k.IndexName = e.IndexName)
        ORDER BY e.TableName, e.IndexName;
        IF @Message IS NOT NULL
            THROW 51214, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''FK thiếu hay khác thiết kế tại dbo.'', e.TableName, N''.'', e.ForeignKeyName, N''.'')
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
                WHERE fc.constraint_object_id = f.object_id AND source.name = e.ColumnName AND referenced.name = N''Id''
            )
        ORDER BY e.TableName, e.ForeignKeyName;
        IF @Message IS NOT NULL
            THROW 51215, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''CHECK constraint thiếu hay khác thiết kế tại dbo.'', t.TableName, N''.'', e.ConstraintName, N''.'')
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

        SELECT TOP (1) @Message = CONCAT(N''dbo.'', t.TableName, N'' có thêm index, FK, CHECK, trigger hoặc loại bảng ngoài thiết kế.'')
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
            THROW 51218, N''Không tìm thấy schema Attendances sau khi triển khai. Transaction sẽ rollback.'', 1;

        SELECT TOP (1) @Message = CONCAT(N''Tên đối tượng dbo.'', o.name, N'' đã được dùng. Cần audit trước khi triển khai.'')
        FROM sys.objects AS o
        WHERE o.schema_id = SCHEMA_ID(N''dbo'') AND (
            o.name = N''PK_Attendances''
            OR EXISTS (SELECT 1 FROM @ForeignKeys AS f WHERE f.TableName = N''Attendances'' AND f.ForeignKeyName = o.name)
            OR EXISTS (SELECT 1 FROM @ExpectedChecks AS e WHERE e.TableName = N''Attendances'' AND e.ConstraintName = o.name)
        )
        ORDER BY o.name;
        IF @Message IS NOT NULL
            THROW 51219, @Message, 1;

        -- DDL và lịch sử lấy từ migrations script AddNotifications -> AddAttendance.
        -- Bỏ GO và chỉ định dbo để chạy trong cùng transaction với bước xác minh.
        EXEC sys.sp_executesql N''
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
            VALUES (N''''20261201133748_AddAttendance'''', N''''9.0.2'''');'';
        SET @Applied = 1;
    END;

    COMMIT TRANSACTION;

    SELECT @ActualInstance AS InstanceName, DB_NAME() AS DatabaseName,
        @MigrationId AS MigrationId, @ProductVersion AS ProductVersion,
        CASE WHEN @Applied = 1 THEN N''Đã triển khai và xác minh AddAttendance.''
             ELSE N''AddAttendance đã đồng bộ. Đã xác minh schema và migration history.'' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddLeaveRequests
    IF @Before<6
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;

    -- Dùng cùng khóa triển khai với ReconcileMigrationHistory, AddNotifications và AddAttendance.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''HRShiftManagement:AddNotifications'',
        @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'',
        @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51303, N''Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.'', 1;

    DECLARE @MigrationId nvarchar(150) = N''20261202021603_AddLeaveRequests'';
    DECLARE @ProductVersion nvarchar(32) = N''9.0.2'';
    DECLARE @ExpectedHistory TABLE (MigrationId nvarchar(150) PRIMARY KEY);
    INSERT INTO @ExpectedHistory VALUES
        (N''20261102064120_InitialAuthentication''),
        (N''20261107083846_AddShiftManagement''),
        (N''20261117041914_AddEmployeeProfiles''),
        (N''20261201064335_AddNotifications''),
        (N''20261201133748_AddAttendance'');

    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName) VALUES
        (N''__EFMigrationsHistory''), (N''Users''), (N''RefreshTokens''), (N''Shifts''),
        (N''ShiftAssignments''), (N''EmployeeProfiles''), (N''Notifications''), (N''Attendances''), (N''LeaveRequests'');

    IF EXISTS (
        SELECT 1 FROM sys.objects
        WHERE name = N''LeaveRequests'' AND (schema_id <> SCHEMA_ID(N''dbo'') OR type <> N''U'')
    )
        THROW 51304, N''Tên LeaveRequests đã được dùng cho đối tượng khác ngoài bảng dbo.LeaveRequests.'', 1;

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
        (N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''CreatedAt'', N''datetime2'', 8, 7, 0), (N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''CreatedBy'', N''nvarchar'', -1, 0, 1), (N''UpdatedBy'', N''nvarchar'', -1, 0, 1)
    ) AS c(ColumnName, TypeName, MaxLength, Scale, IsNullable)
    WHERE t.TableName NOT IN (N''__EFMigrationsHistory'', N''Attendances'', N''LeaveRequests'');

    INSERT INTO @Columns VALUES
        (N''__EFMigrationsHistory'', N''MigrationId'', N''nvarchar'', 300, 0, 0),
        (N''__EFMigrationsHistory'', N''ProductVersion'', N''nvarchar'', 64, 0, 0),
        (N''Users'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''Users'', N''Email'', N''nvarchar'', 512, 0, 0),
        (N''Users'', N''PasswordHash'', N''nvarchar'', -1, 0, 0),
        (N''Users'', N''Role'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''Status'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''PhoneNumber'', N''nvarchar'', 40, 0, 1),
        (N''Users'', N''LastLoginAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''TokenHash'', N''nvarchar'', 256, 0, 0),
        (N''RefreshTokens'', N''ExpiryDate'', N''datetime2'', 8, 7, 0),
        (N''RefreshTokens'', N''IsRevoked'', N''bit'', 1, 0, 0),
        (N''RefreshTokens'', N''RevokedAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Shifts'', N''Name'', N''nvarchar'', 200, 0, 0),
        (N''Shifts'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''MinEmployees'', N''int'', 4, 0, 0),
        (N''Shifts'', N''MaxEmployees'', N''int'', 4, 0, 0),
        (N''ShiftAssignments'', N''ShiftId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''EmployeeId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''UserId'', N''uniqueidentifier'', 16, 0, 1),
        (N''EmployeeProfiles'', N''EmployeeCode'', N''nvarchar'', 48, 0, 0),
        (N''EmployeeProfiles'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''EmployeeProfiles'', N''PhoneNumber'', N''nvarchar'', 40, 0, 0),
        (N''EmployeeProfiles'', N''DateOfBirth'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''Position'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Department'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Email'', N''nvarchar'', 512, 0, 1),
        (N''EmployeeProfiles'', N''Address'', N''nvarchar'', 600, 0, 1),
        (N''EmployeeProfiles'', N''JoinedOn'', N''date'', 3, 0, 1),
        (N''EmployeeProfiles'', N''Notes'', N''nvarchar'', 4000, 0, 1),
        (N''EmployeeProfiles'', N''Status'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Notifications'', N''Title'', N''nvarchar'', 300, 0, 0),
        (N''Notifications'', N''Message'', N''nvarchar'', 2000, 0, 0),
        (N''Notifications'', N''Type'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''Notifications'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''Notifications'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''IsRead'', N''bit'', 1, 0, 0),
        (N''Notifications'', N''ReadAt'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''OriginalShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''ShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 1),
        (N''Attendances'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''Attendances'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''Attendances'', N''ScheduledStartUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''ScheduledEndUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''CheckedInAtUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''CheckedOutAtUtc'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''ActualWorkingMinutes'', N''int'', 4, 0, 1),
        (N''Attendances'', N''CreatedAt'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''CreatedBy'', N''nvarchar'', 72, 0, 1),
        (N''Attendances'', N''UpdatedBy'', N''nvarchar'', 72, 0, 1),
        (N''LeaveRequests'', N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''LeaveRequests'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''LeaveRequests'', N''StartTimeUtc'', N''datetime2'', 8, 7, 0),
        (N''LeaveRequests'', N''EndTimeUtc'', N''datetime2'', 8, 7, 0),
        (N''LeaveRequests'', N''Reason'', N''nvarchar'', 2000, 0, 0),
        (N''LeaveRequests'', N''Status'', N''nvarchar'', 32, 0, 0),
        (N''LeaveRequests'', N''CreatedAt'', N''datetime2'', 8, 7, 0),
        (N''LeaveRequests'', N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''LeaveRequests'', N''CreatedBy'', N''nvarchar'', 72, 0, 1),
        (N''LeaveRequests'', N''UpdatedBy'', N''nvarchar'', 72, 0, 1);

    DECLARE @Indexes TABLE (
        TableName sysname NOT NULL, IndexName sysname PRIMARY KEY, IsPrimaryKey bit NOT NULL,
        IsUnique bit NOT NULL, FilterExpression nvarchar(100) NOT NULL
    );
    INSERT INTO @Indexes
    SELECT TableName, CONCAT(N''PK_'', TableName), 1, 1, N'''' FROM @Tables;
    INSERT INTO @Indexes VALUES
        (N''Users'', N''IX_Users_Email'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_TokenHash'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_UserId'', 0, 0, N''''),
        (N''Shifts'', N''IX_Shifts_Name'', 0, 1, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_EmployeeId'', 0, 0, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_ShiftId_WorkDate'', 0, 0, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_EmployeeCode'', 0, 1, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_UserId'', 0, 1, N''UserIdISNOTNULL''),
        (N''Notifications'', N''IX_Notifications_UserId_CreatedAt_Id'', 0, 0, N''''),
        (N''Notifications'', N''IX_Notifications_UserId_Unread'', 0, 0, N''IsRead=0''),
        (N''Attendances'', N''IX_Attendances_OriginalShiftAssignmentId'', 0, 1, N''''),
        (N''Attendances'', N''IX_Attendances_ShiftAssignmentId'', 0, 0, N''''),
        (N''Attendances'', N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 0, 0, N''''),
        (N''Attendances'', N''IX_Attendances_UserId_Open'', 0, 1, N''CheckedOutAtUtcISNULL''),
        (N''LeaveRequests'', N''IX_LeaveRequests_UserId_CreatedAt_Id'', 0, 0, N''''),
        (N''LeaveRequests'', N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 0, 0, N'''');

    DECLARE @IndexKeys TABLE (
        IndexName sysname NOT NULL, KeyOrder tinyint NOT NULL, ColumnName sysname NOT NULL,
        IsDescending bit NOT NULL, IsIncluded bit NOT NULL DEFAULT 0,
        PRIMARY KEY (IndexName, KeyOrder, ColumnName)
    );
    INSERT INTO @IndexKeys (IndexName, KeyOrder, ColumnName, IsDescending)
    SELECT IndexName, 1, CASE WHEN TableName = N''__EFMigrationsHistory'' THEN N''MigrationId'' ELSE N''Id'' END, 0
    FROM @Indexes WHERE IsPrimaryKey = 1;
    INSERT INTO @IndexKeys (IndexName, KeyOrder, ColumnName, IsDescending) VALUES
        (N''IX_Users_Email'', 1, N''Email'', 0),
        (N''IX_RefreshTokens_TokenHash'', 1, N''TokenHash'', 0),
        (N''IX_RefreshTokens_UserId'', 1, N''UserId'', 0),
        (N''IX_Shifts_Name'', 1, N''Name'', 0),
        (N''IX_ShiftAssignments_EmployeeId'', 1, N''EmployeeId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 1, N''ShiftId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 2, N''WorkDate'', 0),
        (N''IX_EmployeeProfiles_EmployeeCode'', 1, N''EmployeeCode'', 0),
        (N''IX_EmployeeProfiles_UserId'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 2, N''CreatedAt'', 1),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 3, N''Id'', 1),
        (N''IX_Notifications_UserId_Unread'', 1, N''UserId'', 0),
        (N''IX_Attendances_OriginalShiftAssignmentId'', 1, N''OriginalShiftAssignmentId'', 0),
        (N''IX_Attendances_ShiftAssignmentId'', 1, N''ShiftAssignmentId'', 0),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 1, N''UserId'', 0),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 2, N''CheckedInAtUtc'', 1),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 3, N''Id'', 1),
        (N''IX_Attendances_UserId_Open'', 1, N''UserId'', 0),
        (N''IX_LeaveRequests_UserId_CreatedAt_Id'', 1, N''UserId'', 0),
        (N''IX_LeaveRequests_UserId_CreatedAt_Id'', 2, N''CreatedAt'', 1),
        (N''IX_LeaveRequests_UserId_CreatedAt_Id'', 3, N''Id'', 1),
        (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 1, N''UserId'', 0),
        (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 2, N''Status'', 0),
        (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 3, N''StartTimeUtc'', 0);
    INSERT INTO @IndexKeys VALUES (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 0, N''EndTimeUtc'', 0, 1);

    DECLARE @ForeignKeys TABLE (
        TableName sysname, ForeignKeyName sysname, ColumnName sysname, TargetTable sysname, DeleteAction tinyint
    );
    INSERT INTO @ForeignKeys VALUES
        (N''RefreshTokens'', N''FK_RefreshTokens_Users_UserId'', N''UserId'', N''Users'', 1),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Shifts_ShiftId'', N''ShiftId'', N''Shifts'', 0),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Users_EmployeeId'', N''EmployeeId'', N''Users'', 0),
        (N''EmployeeProfiles'', N''FK_EmployeeProfiles_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Notifications'', N''FK_Notifications_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Attendances'', N''FK_Attendances_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Attendances'', N''FK_Attendances_ShiftAssignments_ShiftAssignmentId'', N''ShiftAssignmentId'', N''ShiftAssignments'', 2),
        (N''LeaveRequests'', N''FK_LeaveRequests_Users_UserId'', N''UserId'', N''Users'', 0);

    -- Dùng SQL Server chuẩn hóa CHECK và DEFAULT trong bảng tạm của batch con.
    -- So sánh nguyên văn metadata để giữ dấu ngoặc có ý nghĩa và chữ hoa của Status.
    DECLARE @Definitions TABLE (ConstraintName sysname PRIMARY KEY, Definition nvarchar(max) NOT NULL);
    INSERT INTO @Definitions (ConstraintName, Definition)
    EXEC sys.sp_executesql N''
        CREATE TABLE #HRShiftManagementLeaveRequestConstraintTemplate (
            [MinEmployees] int NOT NULL, [MaxEmployees] int NOT NULL,
            [StartTime] time(0) NOT NULL, [EndTime] time(0) NOT NULL,
            [Type] nvarchar(30) NOT NULL, [IsRead] bit NOT NULL, [ReadAt] datetime2 NULL,
            [ScheduledStartUtc] datetime2 NOT NULL, [ScheduledEndUtc] datetime2 NOT NULL,
            [CheckedInAtUtc] datetime2 NOT NULL, [CheckedOutAtUtc] datetime2 NULL, [ActualWorkingMinutes] int NULL,
            [ShiftAssignmentId] uniqueidentifier NULL, [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
            [StartTimeUtc] datetime2(7) NOT NULL, [EndTimeUtc] datetime2(7) NOT NULL,
            [Status] nvarchar(16) COLLATE DATABASE_DEFAULT NOT NULL DEFAULT N''''Pending'''',
            CHECK ([MinEmployees] >= 1 AND [MaxEmployees] >= [MinEmployees]),
            CHECK ([StartTime] <> [EndTime]),
            CHECK ([Type] IN (''''ShiftAssigned'''', ''''ShiftUpdated'''')),
            CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL)),
            CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
            CHECK ([CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]),
            CHECK ([ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0),
            CHECK (([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR
                   ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)),
            CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]),
            CHECK (([Status] COLLATE Latin1_General_100_BIN2 = N''''Pending'''' AND DATALENGTH([Status]) = 14) OR ([Status] COLLATE Latin1_General_100_BIN2 IN (N''''Approved'''', N''''Rejected'''') AND DATALENGTH([Status]) = 16)),
            CHECK ([EndTimeUtc] > [StartTimeUtc])
        );
        SELECT CASE
            WHEN CHARINDEX(N''''[MinEmployees]'''', definition) > 0 THEN N''''CK_Shifts_Employees''''
            WHEN CHARINDEX(N''''[StartTime]'''', definition) > 0 THEN N''''CK_Shifts_Time''''
            WHEN CHARINDEX(N''''[Type]'''', definition) > 0 THEN N''''CK_Notifications_Type''''
            WHEN CHARINDEX(N''''[IsRead]'''', definition) > 0 THEN N''''CK_Notifications_ReadState''''
            WHEN CHARINDEX(N''''[ScheduledEndUtc]'''', definition) > 0 THEN N''''CK_Attendances_ScheduledTime''''
            WHEN CHARINDEX(N''''[CheckedInAtUtc]'''', definition) > 0 THEN N''''CK_Attendances_CheckedOutAt''''
            WHEN CHARINDEX(N''''[CheckedOutAtUtc]'''', definition) > 0 THEN N''''CK_Attendances_CheckOutState''''
            WHEN CHARINDEX(N''''[ActualWorkingMinutes]'''', definition) > 0 THEN N''''CK_Attendances_ActualWorkingMinutes''''
            WHEN CHARINDEX(N''''[OriginalShiftAssignmentId]'''', definition) > 0 THEN N''''CK_Attendances_ShiftAssignment''''
            WHEN CHARINDEX(N''''[Status]'''', definition) > 0 THEN N''''CK_LeaveRequests_Status''''
            WHEN CHARINDEX(N''''[EndTimeUtc]'''', definition) > 0 THEN N''''CK_LeaveRequests_TimeRange''''
        END, definition
        FROM tempdb.sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N''''tempdb..#HRShiftManagementLeaveRequestConstraintTemplate'''')
        UNION ALL
        SELECT N''''DEFAULT_LeaveRequests_Status'''', definition FROM tempdb.sys.default_constraints
        WHERE parent_object_id = OBJECT_ID(N''''tempdb..#HRShiftManagementLeaveRequestConstraintTemplate'''');'';

    DECLARE @ExpectedChecks TABLE (ConstraintName sysname PRIMARY KEY, TableName sysname NOT NULL);
    INSERT INTO @ExpectedChecks VALUES
        (N''CK_Shifts_Employees'', N''Shifts''),
        (N''CK_Shifts_Time'', N''Shifts''),
        (N''CK_Notifications_Type'', N''Notifications''),
        (N''CK_Notifications_ReadState'', N''Notifications''),
        (N''CK_Attendances_ScheduledTime'', N''Attendances''),
        (N''CK_Attendances_CheckedOutAt'', N''Attendances''),
        (N''CK_Attendances_CheckOutState'', N''Attendances''),
        (N''CK_Attendances_ActualWorkingMinutes'', N''Attendances''),
        (N''CK_Attendances_ShiftAssignment'', N''Attendances''),
        (N''CK_LeaveRequests_Status'', N''LeaveRequests''),
        (N''CK_LeaveRequests_TimeRange'', N''LeaveRequests'');

    DECLARE @ExpectedStatusDefault nvarchar(max) =
        (SELECT Definition FROM @Definitions WHERE ConstraintName = N''DEFAULT_LeaveRequests_Status'');
    IF @ExpectedStatusDefault IS NULL OR (SELECT COUNT(*) FROM @Definitions) <> (SELECT COUNT(*) + 1 FROM @ExpectedChecks)
        THROW 51305, N''Không lấy được đầy đủ định nghĩa chuẩn cho CHECK và DEFAULT.'', 1;

    DECLARE @History TABLE (
        MigrationId nvarchar(150) COLLATE Latin1_General_100_BIN2 PRIMARY KEY,
        ProductVersion nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL
    );
    DECLARE @LeaveRequestId int;
    DECLARE @HasLeaveRequestHistory bit;
    DECLARE @Applied bit = 0;

    -- Một quy trình xác minh dùng chung cho baseline, sau triển khai và khi chạy lại.
    WHILE 1 = 1
    BEGIN
        SET @Message = NULL;
        UPDATE @Tables SET ObjectId = OBJECT_ID(N''dbo.'' + QUOTENAME(TableName), N''U'');

        SELECT TOP (1) @Message = CONCAT(N''Thiếu bảng nền dbo.'', TableName, N''.'')
        FROM @Tables
        WHERE ObjectId IS NULL AND TableName <> N''LeaveRequests''
        ORDER BY TableName;
        IF @Message IS NOT NULL
            THROW 51306, @Message, 1;

        -- Khóa bảng lịch sử đến cuối transaction để tránh ghi đồng thời ngoài bộ script.
        DELETE FROM @History;
        INSERT INTO @History (MigrationId, ProductVersion)
        EXEC sys.sp_executesql N''
            SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory WITH (TABLOCKX, HOLDLOCK);'';

        SELECT TOP (1) @Message = CONCAT(N''Migration ngoài baseline của script: '', h.MigrationId, N''.'')
        FROM @History AS h
        WHERE (h.MigrationId <> @MigrationId COLLATE Latin1_General_100_BIN2 OR DATALENGTH(h.MigrationId) <> DATALENGTH(@MigrationId))
            AND NOT EXISTS (
                SELECT 1 FROM @ExpectedHistory AS e
                WHERE e.MigrationId COLLATE Latin1_General_100_BIN2 = h.MigrationId
                    AND DATALENGTH(e.MigrationId) = DATALENGTH(h.MigrationId)
            )
        ORDER BY h.MigrationId;
        IF @Message IS NOT NULL
            THROW 51307, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''Thiếu migration nền '', e.MigrationId, N''. Đối chiếu theo database/updateSQL.txt.'')
        FROM @ExpectedHistory AS e
        WHERE NOT EXISTS (SELECT 1 FROM @History AS h WHERE h.MigrationId = e.MigrationId COLLATE Latin1_General_100_BIN2)
        ORDER BY e.MigrationId;
        IF @Message IS NOT NULL
            THROW 51308, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''ProductVersion không khớp cho '', MigrationId, N'': '', ProductVersion,
            N''. Kỳ vọng '', @ProductVersion, N''.'')
        FROM @History
        WHERE ProductVersion <> @ProductVersion COLLATE Latin1_General_100_BIN2
            OR DATALENGTH(ProductVersion) <> DATALENGTH(@ProductVersion)
        ORDER BY MigrationId;
        IF @Message IS NOT NULL
            THROW 51309, @Message, 1;

        SELECT @LeaveRequestId = ObjectId FROM @Tables WHERE TableName = N''LeaveRequests'';
        SET @HasLeaveRequestHistory = CASE WHEN EXISTS (
            SELECT 1 FROM @History WHERE MigrationId = @MigrationId COLLATE Latin1_General_100_BIN2
        ) THEN 1 ELSE 0 END;

        IF @LeaveRequestId IS NOT NULL AND @HasLeaveRequestHistory = 0
            THROW 51310, N''dbo.LeaveRequests đã tồn tại nhưng thiếu AddLeaveRequests trong lịch sử. Cần audit riêng.'', 1;
        IF @LeaveRequestId IS NULL AND @HasLeaveRequestHistory = 1
            THROW 51311, N''Lịch sử đã có AddLeaveRequests nhưng thiếu bảng dbo.LeaveRequests. Cần audit riêng.'', 1;


        SELECT TOP (1) @Message = CONCAT(N''Cột dbo.'', e.TableName, N''.'', e.ColumnName,
            N'' bị thiếu hoặc không khớp kiểu, độ dài, nullability hoặc DEFAULT của EF Core.'')
        FROM @Columns AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.columns AS c ON c.object_id = t.ObjectId AND c.name = e.ColumnName
        LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            LOWER(COALESCE(d.definition, N'''')), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
            AS defaults(Expression)
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName
            OR c.max_length <> e.MaxLength OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable
            OR c.precision <> CASE e.TypeName
                WHEN N''datetime2'' THEN 27 WHEN N''date'' THEN 10 WHEN N''time'' THEN 8
                WHEN N''int'' THEN 10 WHEN N''bit'' THEN 1 ELSE 0 END
            OR c.is_identity = 1 OR c.is_computed = 1 OR c.generated_always_type <> 0
            OR c.is_hidden = 1 OR c.is_sparse = 1 OR c.is_rowguidcol = 1 OR c.is_filestream = 1 OR c.rule_object_id <> 0
            OR c.is_masked = 1 OR c.encryption_type IS NOT NULL
            OR (e.TypeName = N''nvarchar'' AND COALESCE(c.collation_name, N'''') <> @DatabaseCollation)
            OR (e.ColumnName IN (N''IsRevoked'', N''IsRead'') AND defaults.Expression NOT IN (N''0'', N''convertbit,0'', N''cast0asbit''))
            OR (e.TableName = N''LeaveRequests'' AND e.ColumnName = N''Status''
                AND (d.object_id IS NULL
                     OR d.definition COLLATE Latin1_General_100_BIN2 <> @ExpectedStatusDefault COLLATE Latin1_General_100_BIN2
                     OR DATALENGTH(d.definition) <> DATALENGTH(@ExpectedStatusDefault)))
            OR (e.ColumnName NOT IN (N''IsRevoked'', N''IsRead'')
                AND NOT (e.TableName = N''LeaveRequests'' AND e.ColumnName = N''Status'') AND c.default_object_id <> 0)
        ORDER BY e.TableName, e.ColumnName;
        IF @Message IS NOT NULL
            THROW 51312, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''Cột ngoài thiết kế tại dbo.'', t.TableName, N''.'', c.name, N''.'')
        FROM @Tables AS t
        JOIN sys.columns AS c ON c.object_id = t.ObjectId
        WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
        ORDER BY t.TableName, c.column_id;
        IF @Message IS NOT NULL
            THROW 51313, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''PK hoặc index thiếu hay khác thiết kế tại dbo.'',
            e.TableName, N''.'', e.IndexName, N''.'')
        FROM @Indexes AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.indexes AS i ON i.object_id = t.ObjectId AND i.name = e.IndexName
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            COALESCE(i.filter_definition, N''''), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
            AS filter(Expression)
        OUTER APPLY (
            SELECT COUNT(*) AS TotalKeys, COUNT(k.ColumnName) AS MatchingKeys
            FROM sys.index_columns AS ic
            JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            LEFT JOIN @IndexKeys AS k ON k.IndexName = e.IndexName AND k.KeyOrder = ic.key_ordinal
                AND k.ColumnName = c.name AND k.IsDescending = ic.is_descending_key AND k.IsIncluded = ic.is_included_column
            WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id
        ) AS indexKeys
        WHERE i.index_id IS NULL OR i.is_primary_key <> e.IsPrimaryKey OR i.is_unique <> e.IsUnique
            OR i.type <> CASE WHEN e.IsPrimaryKey = 1 THEN 1 ELSE 2 END
            OR i.is_disabled = 1 OR i.is_hypothetical = 1 OR i.ignore_dup_key = 1
            OR (e.IsPrimaryKey = 1 AND NOT EXISTS (
                SELECT 1 FROM sys.key_constraints AS pk WHERE pk.parent_object_id = t.ObjectId
                    AND pk.type = N''PK'' AND pk.name = e.IndexName AND pk.unique_index_id = i.index_id
            ))
            OR i.is_unique_constraint = 1 OR i.has_filter <> CASE WHEN e.FilterExpression = N'''' THEN 0 ELSE 1 END
            OR UPPER(filter.Expression) <> UPPER(e.FilterExpression)
            OR indexKeys.TotalKeys <> indexKeys.MatchingKeys
            OR indexKeys.MatchingKeys <> (SELECT COUNT(*) FROM @IndexKeys AS k WHERE k.IndexName = e.IndexName)
        ORDER BY e.TableName, e.IndexName;
        IF @Message IS NOT NULL
            THROW 51314, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''FK thiếu hay khác thiết kế tại dbo.'', e.TableName, N''.'', e.ForeignKeyName, N''.'')
        FROM @ForeignKeys AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        JOIN @Tables AS target ON target.TableName = e.TargetTable
        LEFT JOIN sys.foreign_keys AS f ON f.parent_object_id = t.ObjectId AND f.name = e.ForeignKeyName
        WHERE f.object_id IS NULL OR f.referenced_object_id <> target.ObjectId
            OR NOT EXISTS (
                SELECT 1 FROM sys.indexes AS targetPk WHERE targetPk.object_id = target.ObjectId
                    AND targetPk.index_id = f.key_index_id AND targetPk.is_primary_key = 1
            )
            OR f.delete_referential_action <> e.DeleteAction OR f.update_referential_action <> 0
            OR f.is_disabled = 1 OR f.is_not_trusted = 1 OR f.is_not_for_replication = 1
            OR (SELECT COUNT(*) FROM sys.foreign_key_columns WHERE constraint_object_id = f.object_id) <> 1
            OR NOT EXISTS (
                SELECT 1 FROM sys.foreign_key_columns AS fc
                JOIN sys.columns AS source ON source.object_id = fc.parent_object_id AND source.column_id = fc.parent_column_id
                JOIN sys.columns AS referenced ON referenced.object_id = fc.referenced_object_id AND referenced.column_id = fc.referenced_column_id
                WHERE fc.constraint_object_id = f.object_id AND source.name = e.ColumnName AND referenced.name = N''Id''
            )
        ORDER BY e.TableName, e.ForeignKeyName;
        IF @Message IS NOT NULL
            THROW 51315, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''CHECK constraint thiếu hay khác thiết kế tại dbo.'', t.TableName, N''.'', e.ConstraintName, N''.'')
        FROM @ExpectedChecks AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN @Definitions AS definition ON definition.ConstraintName = e.ConstraintName
        LEFT JOIN sys.check_constraints AS c ON c.parent_object_id = t.ObjectId AND c.name = e.ConstraintName
        WHERE c.object_id IS NULL OR definition.Definition IS NULL
            OR c.definition COLLATE Latin1_General_100_BIN2 <> definition.Definition COLLATE Latin1_General_100_BIN2
            OR c.is_disabled = 1 OR c.is_not_trusted = 1 OR c.is_not_for_replication = 1
        ORDER BY t.TableName, e.ConstraintName;
        IF @Message IS NOT NULL
            THROW 51316, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''dbo.'', t.TableName, N'' có thêm index, FK, CHECK, trigger hoặc loại bảng ngoài thiết kế.'')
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
            THROW 51317, @Message, 1;

        IF @LeaveRequestId IS NOT NULL
            BREAK;
        IF @Applied = 1
            THROW 51318, N''Không tìm thấy schema LeaveRequests sau khi triển khai. Transaction sẽ rollback.'', 1;

        SELECT TOP (1) @Message = CONCAT(N''Tên đối tượng dbo.'', o.name, N'' đã được dùng. Cần audit trước khi triển khai.'')
        FROM sys.objects AS o
        WHERE o.schema_id = SCHEMA_ID(N''dbo'') AND (
            o.name = N''PK_LeaveRequests''
            OR EXISTS (SELECT 1 FROM @ForeignKeys AS f WHERE f.TableName = N''LeaveRequests'' AND f.ForeignKeyName = o.name)
            OR EXISTS (SELECT 1 FROM @ExpectedChecks AS e WHERE e.TableName = N''LeaveRequests'' AND e.ConstraintName = o.name)
        )
        ORDER BY o.name;
        IF @Message IS NOT NULL
            THROW 51319, @Message, 1;

        -- SQL do EF Core sinh cho AddAttendance -> AddLeaveRequests.
        -- Chỉ định dbo cho Users và lịch sử. DDL dùng chung transaction với bước xác minh.
        EXEC sys.sp_executesql N''
            CREATE TABLE [dbo].[LeaveRequests] (
                [Id] uniqueidentifier NOT NULL,
                [UserId] uniqueidentifier NOT NULL,
                [StartTimeUtc] datetime2(7) NOT NULL,
                [EndTimeUtc] datetime2(7) NOT NULL,
                [Reason] nvarchar(1000) NOT NULL,
                [Status] nvarchar(16) NOT NULL DEFAULT N''''Pending'''',
                [CreatedAt] datetime2 NOT NULL,
                [UpdatedAt] datetime2 NULL,
                [CreatedBy] nvarchar(36) NULL,
                [UpdatedBy] nvarchar(36) NULL,
                CONSTRAINT [PK_LeaveRequests] PRIMARY KEY ([Id]),
                CONSTRAINT [CK_LeaveRequests_Status] CHECK (([Status] COLLATE Latin1_General_100_BIN2 = N''''Pending'''' AND DATALENGTH([Status]) = 14) OR ([Status] COLLATE Latin1_General_100_BIN2 IN (N''''Approved'''', N''''Rejected'''') AND DATALENGTH([Status]) = 16)),
                CONSTRAINT [CK_LeaveRequests_TimeRange] CHECK ([EndTimeUtc] > [StartTimeUtc]),
                CONSTRAINT [FK_LeaveRequests_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
            );

            CREATE INDEX [IX_LeaveRequests_UserId_CreatedAt_Id] ON [dbo].[LeaveRequests] ([UserId], [CreatedAt] DESC, [Id] DESC);

            CREATE INDEX [IX_LeaveRequests_UserId_Status_StartTimeUtc] ON [dbo].[LeaveRequests] ([UserId], [Status], [StartTimeUtc]) INCLUDE ([EndTimeUtc]);

            INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
            VALUES (N''''20261202021603_AddLeaveRequests'''', N''''9.0.2'''');'';
        SET @Applied = 1;
    END;

    COMMIT TRANSACTION;

    SELECT @ActualInstance AS InstanceName, DB_NAME() AS DatabaseName,
        @MigrationId AS MigrationId, @ProductVersion AS ProductVersion,
        CASE WHEN @Applied = 1 THEN N''Đã triển khai và xác minh AddLeaveRequests.''
             ELSE N''AddLeaveRequests đã đồng bộ. Đã xác minh schema và migration history.'' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddShiftChangeRequests
    IF @Before<7
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;

    -- Dùng cùng khóa triển khai với ReconcileMigrationHistory, AddNotifications, AddAttendance và AddLeaveRequests.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''HRShiftManagement:AddNotifications'',
        @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'',
        @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51403, N''Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.'', 1;

    DECLARE @MigrationId nvarchar(150) = N''20261202090215_AddShiftChangeRequests'';
    DECLARE @ProductVersion nvarchar(32) = N''9.0.2'';
    DECLARE @ExpectedHistory TABLE (MigrationId nvarchar(150) PRIMARY KEY);
    INSERT INTO @ExpectedHistory VALUES
        (N''20261102064120_InitialAuthentication''),
        (N''20261107083846_AddShiftManagement''),
        (N''20261117041914_AddEmployeeProfiles''),
        (N''20261201064335_AddNotifications''),
        (N''20261201133748_AddAttendance''),
        (N''20261202021603_AddLeaveRequests'');

    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName) VALUES
        (N''__EFMigrationsHistory''), (N''Users''), (N''RefreshTokens''), (N''Shifts''),
        (N''ShiftAssignments''), (N''EmployeeProfiles''), (N''Notifications''), (N''Attendances''), (N''LeaveRequests''), (N''ShiftChangeRequests'');

    IF EXISTS (
        SELECT 1 FROM sys.objects
        WHERE name = N''ShiftChangeRequests'' AND (schema_id <> SCHEMA_ID(N''dbo'') OR type <> N''U'')
    )
        THROW 51404, N''Tên ShiftChangeRequests đã được dùng cho đối tượng khác ngoài bảng dbo.ShiftChangeRequests.'', 1;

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
        (N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''CreatedAt'', N''datetime2'', 8, 7, 0), (N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''CreatedBy'', N''nvarchar'', -1, 0, 1), (N''UpdatedBy'', N''nvarchar'', -1, 0, 1)
    ) AS c(ColumnName, TypeName, MaxLength, Scale, IsNullable)
    WHERE t.TableName NOT IN (N''__EFMigrationsHistory'', N''Attendances'', N''LeaveRequests'', N''ShiftChangeRequests'');

    INSERT INTO @Columns VALUES
        (N''__EFMigrationsHistory'', N''MigrationId'', N''nvarchar'', 300, 0, 0),
        (N''__EFMigrationsHistory'', N''ProductVersion'', N''nvarchar'', 64, 0, 0),
        (N''Users'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''Users'', N''Email'', N''nvarchar'', 512, 0, 0),
        (N''Users'', N''PasswordHash'', N''nvarchar'', -1, 0, 0),
        (N''Users'', N''Role'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''Status'', N''nvarchar'', 100, 0, 0),
        (N''Users'', N''PhoneNumber'', N''nvarchar'', 40, 0, 1),
        (N''Users'', N''LastLoginAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''TokenHash'', N''nvarchar'', 256, 0, 0),
        (N''RefreshTokens'', N''ExpiryDate'', N''datetime2'', 8, 7, 0),
        (N''RefreshTokens'', N''IsRevoked'', N''bit'', 1, 0, 0),
        (N''RefreshTokens'', N''RevokedAt'', N''datetime2'', 8, 7, 1),
        (N''RefreshTokens'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Shifts'', N''Name'', N''nvarchar'', 200, 0, 0),
        (N''Shifts'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Shifts'', N''MinEmployees'', N''int'', 4, 0, 0),
        (N''Shifts'', N''MaxEmployees'', N''int'', 4, 0, 0),
        (N''ShiftAssignments'', N''ShiftId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''EmployeeId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftAssignments'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''UserId'', N''uniqueidentifier'', 16, 0, 1),
        (N''EmployeeProfiles'', N''EmployeeCode'', N''nvarchar'', 48, 0, 0),
        (N''EmployeeProfiles'', N''FullName'', N''nvarchar'', 400, 0, 0),
        (N''EmployeeProfiles'', N''PhoneNumber'', N''nvarchar'', 40, 0, 0),
        (N''EmployeeProfiles'', N''DateOfBirth'', N''date'', 3, 0, 0),
        (N''EmployeeProfiles'', N''Position'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Department'', N''nvarchar'', 200, 0, 0),
        (N''EmployeeProfiles'', N''Email'', N''nvarchar'', 512, 0, 1),
        (N''EmployeeProfiles'', N''Address'', N''nvarchar'', 600, 0, 1),
        (N''EmployeeProfiles'', N''JoinedOn'', N''date'', 3, 0, 1),
        (N''EmployeeProfiles'', N''Notes'', N''nvarchar'', 4000, 0, 1),
        (N''EmployeeProfiles'', N''Status'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Notifications'', N''Title'', N''nvarchar'', 300, 0, 0),
        (N''Notifications'', N''Message'', N''nvarchar'', 2000, 0, 0),
        (N''Notifications'', N''Type'', N''nvarchar'', 60, 0, 0),
        (N''Notifications'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''Notifications'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''Notifications'', N''StartTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''EndTime'', N''time'', 3, 0, 0),
        (N''Notifications'', N''IsRead'', N''bit'', 1, 0, 0),
        (N''Notifications'', N''ReadAt'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''OriginalShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 0),
        (N''Attendances'', N''ShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 1),
        (N''Attendances'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''Attendances'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''Attendances'', N''ScheduledStartUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''ScheduledEndUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''CheckedInAtUtc'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''CheckedOutAtUtc'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''ActualWorkingMinutes'', N''int'', 4, 0, 1),
        (N''Attendances'', N''CreatedAt'', N''datetime2'', 8, 7, 0),
        (N''Attendances'', N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''Attendances'', N''CreatedBy'', N''nvarchar'', 72, 0, 1),
        (N''Attendances'', N''UpdatedBy'', N''nvarchar'', 72, 0, 1),
        (N''LeaveRequests'', N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''LeaveRequests'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''LeaveRequests'', N''StartTimeUtc'', N''datetime2'', 8, 7, 0),
        (N''LeaveRequests'', N''EndTimeUtc'', N''datetime2'', 8, 7, 0),
        (N''LeaveRequests'', N''Reason'', N''nvarchar'', 2000, 0, 0),
        (N''LeaveRequests'', N''Status'', N''nvarchar'', 32, 0, 0),
        (N''LeaveRequests'', N''CreatedAt'', N''datetime2'', 8, 7, 0),
        (N''LeaveRequests'', N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''LeaveRequests'', N''CreatedBy'', N''nvarchar'', 72, 0, 1),
        (N''LeaveRequests'', N''UpdatedBy'', N''nvarchar'', 72, 0, 1),
        (N''ShiftChangeRequests'', N''Id'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftChangeRequests'', N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftChangeRequests'', N''OriginalShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 0),
        (N''ShiftChangeRequests'', N''ShiftAssignmentId'', N''uniqueidentifier'', 16, 0, 1),
        (N''ShiftChangeRequests'', N''WorkDate'', N''date'', 3, 0, 0),
        (N''ShiftChangeRequests'', N''ShiftName'', N''nvarchar'', 200, 0, 0),
        (N''ShiftChangeRequests'', N''ScheduledStartUtc'', N''datetime2'', 8, 7, 0),
        (N''ShiftChangeRequests'', N''ScheduledEndUtc'', N''datetime2'', 8, 7, 0),
        (N''ShiftChangeRequests'', N''Reason'', N''nvarchar'', 2000, 0, 0),
        (N''ShiftChangeRequests'', N''Status'', N''nvarchar'', 32, 0, 0),
        (N''ShiftChangeRequests'', N''CreatedAt'', N''datetime2'', 8, 7, 0),
        (N''ShiftChangeRequests'', N''UpdatedAt'', N''datetime2'', 8, 7, 1),
        (N''ShiftChangeRequests'', N''CreatedBy'', N''nvarchar'', 72, 0, 1),
        (N''ShiftChangeRequests'', N''UpdatedBy'', N''nvarchar'', 72, 0, 1);

    DECLARE @Indexes TABLE (
        TableName sysname NOT NULL, IndexName sysname PRIMARY KEY, IsPrimaryKey bit NOT NULL,
        IsUnique bit NOT NULL, FilterExpression nvarchar(100) NOT NULL
    );
    INSERT INTO @Indexes
    SELECT TableName, CONCAT(N''PK_'', TableName), 1, 1, N'''' FROM @Tables;
    INSERT INTO @Indexes VALUES
        (N''Users'', N''IX_Users_Email'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_TokenHash'', 0, 1, N''''),
        (N''RefreshTokens'', N''IX_RefreshTokens_UserId'', 0, 0, N''''),
        (N''Shifts'', N''IX_Shifts_Name'', 0, 1, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_EmployeeId'', 0, 0, N''''),
        (N''ShiftAssignments'', N''IX_ShiftAssignments_ShiftId_WorkDate'', 0, 0, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_EmployeeCode'', 0, 1, N''''),
        (N''EmployeeProfiles'', N''IX_EmployeeProfiles_UserId'', 0, 1, N''UserIdISNOTNULL''),
        (N''Notifications'', N''IX_Notifications_UserId_CreatedAt_Id'', 0, 0, N''''),
        (N''Notifications'', N''IX_Notifications_UserId_Unread'', 0, 0, N''IsRead=0''),
        (N''Attendances'', N''IX_Attendances_OriginalShiftAssignmentId'', 0, 1, N''''),
        (N''Attendances'', N''IX_Attendances_ShiftAssignmentId'', 0, 0, N''''),
        (N''Attendances'', N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 0, 0, N''''),
        (N''Attendances'', N''IX_Attendances_UserId_Open'', 0, 1, N''CheckedOutAtUtcISNULL''),
        (N''LeaveRequests'', N''IX_LeaveRequests_UserId_CreatedAt_Id'', 0, 0, N''''),
        (N''LeaveRequests'', N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 0, 0, N''''),
        (N''ShiftChangeRequests'', N''IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active'', 0, 1, N''ShiftChangeRequestActiveFilter''),
        (N''ShiftChangeRequests'', N''IX_ShiftChangeRequests_ShiftAssignmentId'', 0, 0, N''''),
        (N''ShiftChangeRequests'', N''IX_ShiftChangeRequests_UserId_CreatedAt_Id'', 0, 0, N'''');

    DECLARE @IndexKeys TABLE (
        IndexName sysname NOT NULL, KeyOrder tinyint NOT NULL, ColumnName sysname NOT NULL,
        IsDescending bit NOT NULL, IsIncluded bit NOT NULL DEFAULT 0,
        PRIMARY KEY (IndexName, KeyOrder, ColumnName)
    );
    INSERT INTO @IndexKeys (IndexName, KeyOrder, ColumnName, IsDescending)
    SELECT IndexName, 1, CASE WHEN TableName = N''__EFMigrationsHistory'' THEN N''MigrationId'' ELSE N''Id'' END, 0
    FROM @Indexes WHERE IsPrimaryKey = 1;
    INSERT INTO @IndexKeys (IndexName, KeyOrder, ColumnName, IsDescending) VALUES
        (N''IX_Users_Email'', 1, N''Email'', 0),
        (N''IX_RefreshTokens_TokenHash'', 1, N''TokenHash'', 0),
        (N''IX_RefreshTokens_UserId'', 1, N''UserId'', 0),
        (N''IX_Shifts_Name'', 1, N''Name'', 0),
        (N''IX_ShiftAssignments_EmployeeId'', 1, N''EmployeeId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 1, N''ShiftId'', 0),
        (N''IX_ShiftAssignments_ShiftId_WorkDate'', 2, N''WorkDate'', 0),
        (N''IX_EmployeeProfiles_EmployeeCode'', 1, N''EmployeeCode'', 0),
        (N''IX_EmployeeProfiles_UserId'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 1, N''UserId'', 0),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 2, N''CreatedAt'', 1),
        (N''IX_Notifications_UserId_CreatedAt_Id'', 3, N''Id'', 1),
        (N''IX_Notifications_UserId_Unread'', 1, N''UserId'', 0),
        (N''IX_Attendances_OriginalShiftAssignmentId'', 1, N''OriginalShiftAssignmentId'', 0),
        (N''IX_Attendances_ShiftAssignmentId'', 1, N''ShiftAssignmentId'', 0),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 1, N''UserId'', 0),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 2, N''CheckedInAtUtc'', 1),
        (N''IX_Attendances_UserId_CheckedInAtUtc_Id'', 3, N''Id'', 1),
        (N''IX_Attendances_UserId_Open'', 1, N''UserId'', 0),
        (N''IX_LeaveRequests_UserId_CreatedAt_Id'', 1, N''UserId'', 0),
        (N''IX_LeaveRequests_UserId_CreatedAt_Id'', 2, N''CreatedAt'', 1),
        (N''IX_LeaveRequests_UserId_CreatedAt_Id'', 3, N''Id'', 1),
        (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 1, N''UserId'', 0),
        (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 2, N''Status'', 0),
        (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 3, N''StartTimeUtc'', 0),
        (N''IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active'', 1, N''OriginalShiftAssignmentId'', 0),
        (N''IX_ShiftChangeRequests_ShiftAssignmentId'', 1, N''ShiftAssignmentId'', 0),
        (N''IX_ShiftChangeRequests_UserId_CreatedAt_Id'', 1, N''UserId'', 0),
        (N''IX_ShiftChangeRequests_UserId_CreatedAt_Id'', 2, N''CreatedAt'', 1),
        (N''IX_ShiftChangeRequests_UserId_CreatedAt_Id'', 3, N''Id'', 1);
    INSERT INTO @IndexKeys VALUES (N''IX_LeaveRequests_UserId_Status_StartTimeUtc'', 0, N''EndTimeUtc'', 0, 1);

    DECLARE @ForeignKeys TABLE (
        TableName sysname, ForeignKeyName sysname, ColumnName sysname, TargetTable sysname, DeleteAction tinyint
    );
    INSERT INTO @ForeignKeys VALUES
        (N''RefreshTokens'', N''FK_RefreshTokens_Users_UserId'', N''UserId'', N''Users'', 1),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Shifts_ShiftId'', N''ShiftId'', N''Shifts'', 0),
        (N''ShiftAssignments'', N''FK_ShiftAssignments_Users_EmployeeId'', N''EmployeeId'', N''Users'', 0),
        (N''EmployeeProfiles'', N''FK_EmployeeProfiles_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Notifications'', N''FK_Notifications_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Attendances'', N''FK_Attendances_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''Attendances'', N''FK_Attendances_ShiftAssignments_ShiftAssignmentId'', N''ShiftAssignmentId'', N''ShiftAssignments'', 2),
        (N''LeaveRequests'', N''FK_LeaveRequests_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''ShiftChangeRequests'', N''FK_ShiftChangeRequests_Users_UserId'', N''UserId'', N''Users'', 0),
        (N''ShiftChangeRequests'', N''FK_ShiftChangeRequests_ShiftAssignments_ShiftAssignmentId'', N''ShiftAssignmentId'', N''ShiftAssignments'', 2);

    -- Dùng SQL Server chuẩn hóa CHECK, DEFAULT và filter trong bảng tạm của batch con.
    -- So sánh nguyên văn metadata để giữ dấu ngoặc có ý nghĩa và chữ hoa của Status.
    DECLARE @Definitions TABLE (ConstraintName sysname PRIMARY KEY, Definition nvarchar(max) NOT NULL);
    INSERT INTO @Definitions (ConstraintName, Definition)
    EXEC sys.sp_executesql N''
        CREATE TABLE #HRShiftManagementShiftChangeTemplate (
            [MinEmployees] int NOT NULL, [MaxEmployees] int NOT NULL,
            [StartTime] time(0) NOT NULL, [EndTime] time(0) NOT NULL,
            [Type] nvarchar(30) NOT NULL, [IsRead] bit NOT NULL, [ReadAt] datetime2 NULL,
            [ScheduledStartUtc] datetime2 NOT NULL, [ScheduledEndUtc] datetime2 NOT NULL,
            [CheckedInAtUtc] datetime2 NOT NULL, [CheckedOutAtUtc] datetime2 NULL, [ActualWorkingMinutes] int NULL,
            [ShiftAssignmentId] uniqueidentifier NULL, [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
            [StartTimeUtc] datetime2(7) NOT NULL, [EndTimeUtc] datetime2(7) NOT NULL,
            [Status] nvarchar(16) COLLATE DATABASE_DEFAULT NOT NULL DEFAULT N''''Pending'''',
            CHECK ([MinEmployees] >= 1 AND [MaxEmployees] >= [MinEmployees]),
            CHECK ([StartTime] <> [EndTime]),
            CHECK ([Type] IN (''''ShiftAssigned'''', ''''ShiftUpdated'''')),
            CHECK (([IsRead] = 0 AND [ReadAt] IS NULL) OR ([IsRead] = 1 AND [ReadAt] IS NOT NULL)),
            CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
            CHECK ([CheckedOutAtUtc] IS NULL OR [CheckedOutAtUtc] >= [CheckedInAtUtc]),
            CHECK ([ActualWorkingMinutes] IS NULL OR [ActualWorkingMinutes] >= 0),
            CHECK (([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR
                   ([CheckedOutAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL)),
            CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]),
            CHECK (([Status] COLLATE Latin1_General_100_BIN2 = N''''Pending'''' AND DATALENGTH([Status]) = 14) OR ([Status] COLLATE Latin1_General_100_BIN2 IN (N''''Approved'''', N''''Rejected'''') AND DATALENGTH([Status]) = 16)),
            CHECK ([EndTimeUtc] > [StartTimeUtc])
        );
        CREATE UNIQUE INDEX [IX_ShiftChangeRequestActiveFilter]
        ON #HRShiftManagementShiftChangeTemplate ([OriginalShiftAssignmentId])
        WHERE [Status] IN (N''''Pending'''', N''''Approved'''');

        SELECT CASE
            WHEN CHARINDEX(N''''[MinEmployees]'''', definition) > 0 THEN N''''CK_Shifts_Employees''''
            WHEN CHARINDEX(N''''[StartTime]'''', definition) > 0 THEN N''''CK_Shifts_Time''''
            WHEN CHARINDEX(N''''[Type]'''', definition) > 0 THEN N''''CK_Notifications_Type''''
            WHEN CHARINDEX(N''''[IsRead]'''', definition) > 0 THEN N''''CK_Notifications_ReadState''''
            WHEN CHARINDEX(N''''[ScheduledEndUtc]'''', definition) > 0 THEN N''''CK_Attendances_ScheduledTime''''
            WHEN CHARINDEX(N''''[CheckedInAtUtc]'''', definition) > 0 THEN N''''CK_Attendances_CheckedOutAt''''
            WHEN CHARINDEX(N''''[CheckedOutAtUtc]'''', definition) > 0 THEN N''''CK_Attendances_CheckOutState''''
            WHEN CHARINDEX(N''''[ActualWorkingMinutes]'''', definition) > 0 THEN N''''CK_Attendances_ActualWorkingMinutes''''
            WHEN CHARINDEX(N''''[OriginalShiftAssignmentId]'''', definition) > 0 THEN N''''CK_Attendances_ShiftAssignment''''
            WHEN CHARINDEX(N''''[Status]'''', definition) > 0 THEN N''''CK_LeaveRequests_Status''''
            WHEN CHARINDEX(N''''[EndTimeUtc]'''', definition) > 0 THEN N''''CK_LeaveRequests_TimeRange''''
        END, definition
        FROM tempdb.sys.check_constraints
        WHERE parent_object_id = OBJECT_ID(N''''tempdb..#HRShiftManagementShiftChangeTemplate'''')
        UNION ALL
        SELECT N''''DEFAULT_LeaveRequests_Status'''', definition FROM tempdb.sys.default_constraints
        WHERE parent_object_id = OBJECT_ID(N''''tempdb..#HRShiftManagementShiftChangeTemplate'''')
        UNION ALL
        SELECT N''''ShiftChangeRequestActiveFilter'''', filter_definition FROM tempdb.sys.indexes
        WHERE object_id = OBJECT_ID(N''''tempdb..#HRShiftManagementShiftChangeTemplate'''')
            AND name = N''''IX_ShiftChangeRequestActiveFilter'''';'';

    DECLARE @ExpectedChecks TABLE (
        ConstraintName sysname PRIMARY KEY, TableName sysname NOT NULL, TemplateName sysname NULL
    );
    INSERT INTO @ExpectedChecks (ConstraintName, TableName) VALUES
        (N''CK_Shifts_Employees'', N''Shifts''),
        (N''CK_Shifts_Time'', N''Shifts''),
        (N''CK_Notifications_Type'', N''Notifications''),
        (N''CK_Notifications_ReadState'', N''Notifications''),
        (N''CK_Attendances_ScheduledTime'', N''Attendances''),
        (N''CK_Attendances_CheckedOutAt'', N''Attendances''),
        (N''CK_Attendances_CheckOutState'', N''Attendances''),
        (N''CK_Attendances_ActualWorkingMinutes'', N''Attendances''),
        (N''CK_Attendances_ShiftAssignment'', N''Attendances''),
        (N''CK_LeaveRequests_Status'', N''LeaveRequests''),
        (N''CK_LeaveRequests_TimeRange'', N''LeaveRequests'');
    INSERT INTO @ExpectedChecks VALUES
        (N''CK_ShiftChangeRequests_ScheduledTime'', N''ShiftChangeRequests'', N''CK_Attendances_ScheduledTime''),
        (N''CK_ShiftChangeRequests_ShiftAssignment'', N''ShiftChangeRequests'', N''CK_Attendances_ShiftAssignment''),
        (N''CK_ShiftChangeRequests_Status'', N''ShiftChangeRequests'', N''CK_LeaveRequests_Status'');

    DECLARE @ExpectedStatusDefault nvarchar(max) =
        (SELECT Definition FROM @Definitions WHERE ConstraintName = N''DEFAULT_LeaveRequests_Status'');
    DECLARE @ExpectedActiveFilter nvarchar(max) =
        (SELECT Definition FROM @Definitions WHERE ConstraintName = N''ShiftChangeRequestActiveFilter'');
    IF @ExpectedStatusDefault IS NULL OR @ExpectedActiveFilter IS NULL
        OR (SELECT COUNT(*) FROM @Definitions) <> (SELECT COUNT(*) + 2 FROM @ExpectedChecks WHERE TemplateName IS NULL)
        THROW 51405, N''Không lấy được đầy đủ định nghĩa chuẩn cho CHECK, DEFAULT và filtered index.'', 1;

    DECLARE @History TABLE (
        MigrationId nvarchar(150) COLLATE Latin1_General_100_BIN2 PRIMARY KEY,
        ProductVersion nvarchar(32) COLLATE Latin1_General_100_BIN2 NOT NULL
    );
    DECLARE @ShiftChangeRequestId int;
    DECLARE @HasShiftChangeRequestHistory bit;
    DECLARE @Applied bit = 0;

    -- Một quy trình xác minh dùng chung cho baseline, sau triển khai và khi chạy lại.
    WHILE 1 = 1
    BEGIN
        SET @Message = NULL;
        UPDATE @Tables SET ObjectId = OBJECT_ID(N''dbo.'' + QUOTENAME(TableName), N''U'');

        SELECT TOP (1) @Message = CONCAT(N''Thiếu bảng nền dbo.'', TableName, N''.'')
        FROM @Tables
        WHERE ObjectId IS NULL AND TableName <> N''ShiftChangeRequests''
        ORDER BY TableName;
        IF @Message IS NOT NULL
            THROW 51406, @Message, 1;

        -- Khóa bảng lịch sử đến cuối transaction để tránh ghi đồng thời ngoài bộ script.
        DELETE FROM @History;
        INSERT INTO @History (MigrationId, ProductVersion)
        EXEC sys.sp_executesql N''
            SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory WITH (TABLOCKX, HOLDLOCK);'';

        SELECT TOP (1) @Message = CONCAT(N''Migration ngoài baseline của script: '', h.MigrationId, N''.'')
        FROM @History AS h
        WHERE (h.MigrationId <> @MigrationId COLLATE Latin1_General_100_BIN2 OR DATALENGTH(h.MigrationId) <> DATALENGTH(@MigrationId))
            AND NOT EXISTS (
                SELECT 1 FROM @ExpectedHistory AS e
                WHERE e.MigrationId COLLATE Latin1_General_100_BIN2 = h.MigrationId
                    AND DATALENGTH(e.MigrationId) = DATALENGTH(h.MigrationId)
            )
        ORDER BY h.MigrationId;
        IF @Message IS NOT NULL
            THROW 51407, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''Thiếu migration nền '', e.MigrationId, N''. Đối chiếu theo database/updateSQL.txt.'')
        FROM @ExpectedHistory AS e
        WHERE NOT EXISTS (SELECT 1 FROM @History AS h WHERE h.MigrationId = e.MigrationId COLLATE Latin1_General_100_BIN2)
        ORDER BY e.MigrationId;
        IF @Message IS NOT NULL
            THROW 51408, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''ProductVersion không khớp cho '', MigrationId, N'': '', ProductVersion,
            N''. Kỳ vọng '', @ProductVersion, N''.'')
        FROM @History
        WHERE ProductVersion <> @ProductVersion COLLATE Latin1_General_100_BIN2
            OR DATALENGTH(ProductVersion) <> DATALENGTH(@ProductVersion)
        ORDER BY MigrationId;
        IF @Message IS NOT NULL
            THROW 51409, @Message, 1;

        SELECT @ShiftChangeRequestId = ObjectId FROM @Tables WHERE TableName = N''ShiftChangeRequests'';
        SET @HasShiftChangeRequestHistory = CASE WHEN EXISTS (
            SELECT 1 FROM @History WHERE MigrationId = @MigrationId COLLATE Latin1_General_100_BIN2
        ) THEN 1 ELSE 0 END;

        IF @ShiftChangeRequestId IS NOT NULL AND @HasShiftChangeRequestHistory = 0
            THROW 51410, N''dbo.ShiftChangeRequests đã tồn tại nhưng thiếu AddShiftChangeRequests trong lịch sử. Cần audit riêng.'', 1;
        IF @ShiftChangeRequestId IS NULL AND @HasShiftChangeRequestHistory = 1
            THROW 51411, N''Lịch sử đã có AddShiftChangeRequests nhưng thiếu bảng dbo.ShiftChangeRequests. Cần audit riêng.'', 1;


        SELECT TOP (1) @Message = CONCAT(N''Cột dbo.'', e.TableName, N''.'', e.ColumnName,
            N'' bị thiếu hoặc không khớp kiểu, độ dài, nullability hoặc DEFAULT của EF Core.'')
        FROM @Columns AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.columns AS c ON c.object_id = t.ObjectId AND c.name = e.ColumnName
        LEFT JOIN sys.default_constraints AS d ON d.object_id = c.default_object_id
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            LOWER(COALESCE(d.definition, N'''')), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
            AS defaults(Expression)
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName
            OR c.max_length <> e.MaxLength OR c.scale <> e.Scale OR c.is_nullable <> e.IsNullable
            OR c.precision <> CASE e.TypeName
                WHEN N''datetime2'' THEN 27 WHEN N''date'' THEN 10 WHEN N''time'' THEN 8
                WHEN N''int'' THEN 10 WHEN N''bit'' THEN 1 ELSE 0 END
            OR c.is_identity = 1 OR c.is_computed = 1 OR c.generated_always_type <> 0
            OR c.is_hidden = 1 OR c.is_sparse = 1 OR c.is_rowguidcol = 1 OR c.is_filestream = 1 OR c.rule_object_id <> 0
            OR c.is_masked = 1 OR c.encryption_type IS NOT NULL
            OR (e.TypeName = N''nvarchar'' AND COALESCE(c.collation_name, N'''') <> @DatabaseCollation)
            OR (e.ColumnName IN (N''IsRevoked'', N''IsRead'') AND defaults.Expression NOT IN (N''0'', N''convertbit,0'', N''cast0asbit''))
            OR (e.TableName IN (N''LeaveRequests'', N''ShiftChangeRequests'') AND e.ColumnName = N''Status''
                AND (d.object_id IS NULL
                     OR d.definition COLLATE Latin1_General_100_BIN2 <> @ExpectedStatusDefault COLLATE Latin1_General_100_BIN2
                     OR DATALENGTH(d.definition) <> DATALENGTH(@ExpectedStatusDefault)))
            OR (e.ColumnName NOT IN (N''IsRevoked'', N''IsRead'')
                AND NOT (e.TableName IN (N''LeaveRequests'', N''ShiftChangeRequests'') AND e.ColumnName = N''Status'') AND c.default_object_id <> 0)
        ORDER BY e.TableName, e.ColumnName;
        IF @Message IS NOT NULL
            THROW 51412, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''Cột ngoài thiết kế tại dbo.'', t.TableName, N''.'', c.name, N''.'')
        FROM @Tables AS t
        JOIN sys.columns AS c ON c.object_id = t.ObjectId
        WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
        ORDER BY t.TableName, c.column_id;
        IF @Message IS NOT NULL
            THROW 51413, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''PK hoặc index thiếu hay khác thiết kế tại dbo.'',
            e.TableName, N''.'', e.IndexName, N''.'')
        FROM @Indexes AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN sys.indexes AS i ON i.object_id = t.ObjectId AND i.name = e.IndexName
        CROSS APPLY (VALUES (REPLACE(REPLACE(REPLACE(REPLACE(REPLACE(
            COALESCE(i.filter_definition, N''''), N'' '', N''''), N''['', N''''), N'']'', N''''), N''('', N''''), N'')'', N'''')))
            AS filter(Expression)
        OUTER APPLY (
            SELECT COUNT(*) AS TotalKeys, COUNT(k.ColumnName) AS MatchingKeys
            FROM sys.index_columns AS ic
            JOIN sys.columns AS c ON c.object_id = ic.object_id AND c.column_id = ic.column_id
            LEFT JOIN @IndexKeys AS k ON k.IndexName = e.IndexName AND k.KeyOrder = ic.key_ordinal
                AND k.ColumnName = c.name AND k.IsDescending = ic.is_descending_key AND k.IsIncluded = ic.is_included_column
            WHERE ic.object_id = i.object_id AND ic.index_id = i.index_id
        ) AS indexKeys
        WHERE i.index_id IS NULL OR i.is_primary_key <> e.IsPrimaryKey OR i.is_unique <> e.IsUnique
            OR i.type <> CASE WHEN e.IsPrimaryKey = 1 THEN 1 ELSE 2 END
            OR i.is_disabled = 1 OR i.is_hypothetical = 1 OR i.ignore_dup_key = 1
            OR (e.IsPrimaryKey = 1 AND NOT EXISTS (
                SELECT 1 FROM sys.key_constraints AS pk WHERE pk.parent_object_id = t.ObjectId
                    AND pk.type = N''PK'' AND pk.name = e.IndexName AND pk.unique_index_id = i.index_id
            ))
            OR i.is_unique_constraint = 1 OR i.has_filter <> CASE WHEN e.FilterExpression = N'''' THEN 0 ELSE 1 END
            OR (e.FilterExpression = N''ShiftChangeRequestActiveFilter''
                AND (i.filter_definition IS NULL
                     OR i.filter_definition COLLATE Latin1_General_100_BIN2 <> @ExpectedActiveFilter COLLATE Latin1_General_100_BIN2
                     OR DATALENGTH(i.filter_definition) <> DATALENGTH(@ExpectedActiveFilter)))
            OR (e.FilterExpression <> N''ShiftChangeRequestActiveFilter'' AND UPPER(filter.Expression) <> UPPER(e.FilterExpression))
            OR indexKeys.TotalKeys <> indexKeys.MatchingKeys
            OR indexKeys.MatchingKeys <> (SELECT COUNT(*) FROM @IndexKeys AS k WHERE k.IndexName = e.IndexName)
        ORDER BY e.TableName, e.IndexName;
        IF @Message IS NOT NULL
            THROW 51414, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''FK thiếu hay khác thiết kế tại dbo.'', e.TableName, N''.'', e.ForeignKeyName, N''.'')
        FROM @ForeignKeys AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        JOIN @Tables AS target ON target.TableName = e.TargetTable
        LEFT JOIN sys.foreign_keys AS f ON f.parent_object_id = t.ObjectId AND f.name = e.ForeignKeyName
        WHERE f.object_id IS NULL OR f.referenced_object_id <> target.ObjectId
            OR NOT EXISTS (
                SELECT 1 FROM sys.indexes AS targetPk WHERE targetPk.object_id = target.ObjectId
                    AND targetPk.index_id = f.key_index_id AND targetPk.is_primary_key = 1
            )
            OR f.delete_referential_action <> e.DeleteAction OR f.update_referential_action <> 0
            OR f.is_disabled = 1 OR f.is_not_trusted = 1 OR f.is_not_for_replication = 1
            OR (SELECT COUNT(*) FROM sys.foreign_key_columns WHERE constraint_object_id = f.object_id) <> 1
            OR NOT EXISTS (
                SELECT 1 FROM sys.foreign_key_columns AS fc
                JOIN sys.columns AS source ON source.object_id = fc.parent_object_id AND source.column_id = fc.parent_column_id
                JOIN sys.columns AS referenced ON referenced.object_id = fc.referenced_object_id AND referenced.column_id = fc.referenced_column_id
                WHERE fc.constraint_object_id = f.object_id AND source.name = e.ColumnName AND referenced.name = N''Id''
            )
        ORDER BY e.TableName, e.ForeignKeyName;
        IF @Message IS NOT NULL
            THROW 51415, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''CHECK constraint thiếu hay khác thiết kế tại dbo.'', t.TableName, N''.'', e.ConstraintName, N''.'')
        FROM @ExpectedChecks AS e
        JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
        LEFT JOIN @Definitions AS definition ON definition.ConstraintName = COALESCE(e.TemplateName, e.ConstraintName)
        LEFT JOIN sys.check_constraints AS c ON c.parent_object_id = t.ObjectId AND c.name = e.ConstraintName
        WHERE c.object_id IS NULL OR definition.Definition IS NULL
            OR c.definition COLLATE Latin1_General_100_BIN2 <> definition.Definition COLLATE Latin1_General_100_BIN2
            OR DATALENGTH(c.definition) <> DATALENGTH(definition.Definition)
            OR c.is_disabled = 1 OR c.is_not_trusted = 1 OR c.is_not_for_replication = 1
        ORDER BY t.TableName, e.ConstraintName;
        IF @Message IS NOT NULL
            THROW 51416, @Message, 1;

        SELECT TOP (1) @Message = CONCAT(N''dbo.'', t.TableName, N'' có thêm index, FK, CHECK, trigger hoặc loại bảng ngoài thiết kế.'')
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
            THROW 51417, @Message, 1;

        IF @ShiftChangeRequestId IS NOT NULL
            BREAK;
        IF @Applied = 1
            THROW 51418, N''Không tìm thấy schema ShiftChangeRequests sau khi triển khai. Transaction sẽ rollback.'', 1;

        SELECT TOP (1) @Message = CONCAT(N''Tên đối tượng dbo.'', o.name, N'' đã được dùng. Cần audit trước khi triển khai.'')
        FROM sys.objects AS o
        WHERE o.schema_id = SCHEMA_ID(N''dbo'') AND (
            o.name = N''PK_ShiftChangeRequests''
            OR EXISTS (SELECT 1 FROM @ForeignKeys AS f WHERE f.TableName = N''ShiftChangeRequests'' AND f.ForeignKeyName = o.name)
            OR EXISTS (SELECT 1 FROM @ExpectedChecks AS e WHERE e.TableName = N''ShiftChangeRequests'' AND e.ConstraintName = o.name)
        )
        ORDER BY o.name;
        IF @Message IS NOT NULL
            THROW 51419, @Message, 1;

        -- SQL do EF Core sinh cho AddLeaveRequests -> AddShiftChangeRequests.
        -- Chỉ định dbo cho hai bảng tham chiếu và lịch sử. DDL dùng chung transaction với bước xác minh.
        EXEC sys.sp_executesql N''
            CREATE TABLE [dbo].[ShiftChangeRequests] (
                [Id] uniqueidentifier NOT NULL,
                [UserId] uniqueidentifier NOT NULL,
                [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
                [ShiftAssignmentId] uniqueidentifier NULL,
                [WorkDate] date NOT NULL,
                [ShiftName] nvarchar(100) NOT NULL,
                [ScheduledStartUtc] datetime2(7) NOT NULL,
                [ScheduledEndUtc] datetime2(7) NOT NULL,
                [Reason] nvarchar(1000) NOT NULL,
                [Status] nvarchar(16) NOT NULL DEFAULT N''''Pending'''',
                [CreatedAt] datetime2 NOT NULL,
                [UpdatedAt] datetime2 NULL,
                [CreatedBy] nvarchar(36) NULL,
                [UpdatedBy] nvarchar(36) NULL,
                CONSTRAINT [PK_ShiftChangeRequests] PRIMARY KEY ([Id]),
                CONSTRAINT [CK_ShiftChangeRequests_ScheduledTime] CHECK ([ScheduledEndUtc] > [ScheduledStartUtc]),
                CONSTRAINT [CK_ShiftChangeRequests_ShiftAssignment] CHECK ([ShiftAssignmentId] IS NULL OR [ShiftAssignmentId] = [OriginalShiftAssignmentId]),
                CONSTRAINT [CK_ShiftChangeRequests_Status] CHECK (([Status] COLLATE Latin1_General_100_BIN2 = N''''Pending'''' AND DATALENGTH([Status]) = 14) OR ([Status] COLLATE Latin1_General_100_BIN2 IN (N''''Approved'''', N''''Rejected'''') AND DATALENGTH([Status]) = 16)),
                CONSTRAINT [FK_ShiftChangeRequests_ShiftAssignments_ShiftAssignmentId] FOREIGN KEY ([ShiftAssignmentId]) REFERENCES [dbo].[ShiftAssignments] ([Id]) ON DELETE SET NULL,
                CONSTRAINT [FK_ShiftChangeRequests_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
            );

            CREATE UNIQUE INDEX [IX_ShiftChangeRequests_OriginalShiftAssignmentId_Active] ON [dbo].[ShiftChangeRequests] ([OriginalShiftAssignmentId]) WHERE [Status] IN (N''''Pending'''', N''''Approved'''');

            CREATE INDEX [IX_ShiftChangeRequests_ShiftAssignmentId] ON [dbo].[ShiftChangeRequests] ([ShiftAssignmentId]);

            CREATE INDEX [IX_ShiftChangeRequests_UserId_CreatedAt_Id] ON [dbo].[ShiftChangeRequests] ([UserId], [CreatedAt] DESC, [Id] DESC);

            INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
            VALUES (N''''20261202090215_AddShiftChangeRequests'''', N''''9.0.2'''');'';
        SET @Applied = 1;
    END;

    COMMIT TRANSACTION;

    SELECT @ActualInstance AS InstanceName, DB_NAME() AS DatabaseName,
        @MigrationId AS MigrationId, @ProductVersion AS ProductVersion,
        CASE WHEN @Applied = 1 THEN N''Đã triển khai và xác minh AddShiftChangeRequests.''
             ELSE N''AddShiftChangeRequests đã đồng bộ. Đã xác minh schema và migration history.'' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddLeaveRequestReview
    IF @Before<8
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''HRShiftManagement:AddNotifications'', @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'', @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51483, N''Không lấy được khóa triển khai database.'', 1;

    DECLARE @LeaveObjectId int = OBJECT_ID(N''dbo.LeaveRequests'', N''U'');
    IF @LeaveObjectId IS NULL OR OBJECT_ID(N''dbo.__EFMigrationsHistory'', N''U'') IS NULL
        THROW 51484, N''Thiếu dbo.LeaveRequests hoặc migration history.'', 1;

    DECLARE @MigrationId nvarchar(150) = N''20261206032034_AddLeaveRequestReview'';
    DECLARE @RequiredHistory TABLE (Id nvarchar(150) PRIMARY KEY);
    INSERT INTO @RequiredHistory VALUES
        (N''20261102064120_InitialAuthentication''),
        (N''20261107083846_AddShiftManagement''),
        (N''20261117041914_AddEmployeeProfiles''),
        (N''20261201064335_AddNotifications''),
        (N''20261201133748_AddAttendance''),
        (N''20261202021603_AddLeaveRequests''),
        (N''20261202090215_AddShiftChangeRequests'');

    IF EXISTS (
        SELECT Id FROM @RequiredHistory
        EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion = N''9.0.2''
    ) OR EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory h
        WHERE h.ProductVersion <> N''9.0.2''
           OR (h.MigrationId <> @MigrationId AND NOT EXISTS (SELECT 1 FROM @RequiredHistory r WHERE r.Id = h.MigrationId))
    ) OR OBJECT_ID(N''dbo.EmployeeSalaryRates'') IS NOT NULL OR OBJECT_ID(N''dbo.Payrolls'') IS NOT NULL
      OR OBJECT_ID(N''dbo.PayrollItems'') IS NOT NULL
        THROW 51485, N''Baseline nằm ngoài trạng thái hỗ trợ. Dừng để đối chiếu schema và history.'', 1;

    DECLARE @AlreadyApplied bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @MigrationId
    ) THEN 1 ELSE 0 END;
    DECLARE @Expected TABLE (ColumnName sysname, TypeName sysname, ByteLength smallint, ExpectedScale tinyint);
    INSERT INTO @Expected VALUES
        (N''RejectionReason'', N''nvarchar'', 2000, 0),
        (N''ReviewedAtUtc'', N''datetime2'', 8, 7),
        (N''ReviewedByUserId'', N''uniqueidentifier'', 16, 0);

    -- Kiểm tra các cột đã có trước khi bổ sung cột còn thiếu.
    IF EXISTS (
        SELECT 1 FROM @Expected e JOIN sys.columns c ON c.object_id = @LeaveObjectId AND c.name = e.ColumnName
        WHERE TYPE_NAME(c.user_type_id) <> e.TypeName OR c.max_length <> e.ByteLength OR c.scale <> e.ExpectedScale
           OR c.is_nullable <> 1 OR c.default_object_id <> 0 OR c.rule_object_id <> 0 OR c.is_computed <> 0
           OR c.is_identity <> 0 OR c.is_sparse <> 0 OR c.is_hidden <> 0 OR c.encryption_type IS NOT NULL
           OR (e.TypeName = N''nvarchar'' AND c.collation_name <> CONVERT(sysname, DATABASEPROPERTYEX(DB_NAME(), N''Collation'')))
    ) OR EXISTS (
        SELECT 1 FROM @Expected e JOIN sys.columns c ON c.object_id = @LeaveObjectId AND c.name = e.ColumnName
        WHERE EXISTS (SELECT 1 FROM sys.index_columns k WHERE k.object_id = c.object_id AND k.column_id = c.column_id)
           OR EXISTS (SELECT 1 FROM sys.foreign_key_columns k WHERE (k.parent_object_id = c.object_id AND k.parent_column_id = c.column_id)
                        OR (k.referenced_object_id = c.object_id AND k.referenced_column_id = c.column_id))
           OR EXISTS (SELECT 1 FROM sys.check_constraints k WHERE k.parent_object_id = c.object_id
                        AND (k.parent_column_id = c.column_id OR CHARINDEX(e.ColumnName, k.definition) > 0))
    )
        THROW 51486, N''Cột review hiện có khác định nghĩa migration. Dừng để audit.'', 1;

    DECLARE @ExistingColumns int = (
        SELECT COUNT(*) FROM sys.columns c WHERE c.object_id = @LeaveObjectId AND EXISTS (SELECT 1 FROM @Expected e WHERE e.ColumnName = c.name)
    );

    IF @AlreadyApplied = 1 AND @ExistingColumns <> 3
        THROW 51487, N''History đã có nhưng thiếu cột review. Dừng để audit.'', 1;

    IF @AlreadyApplied = 0
    BEGIN
        IF COL_LENGTH(N''dbo.LeaveRequests'', N''RejectionReason'') IS NULL
            ALTER TABLE dbo.LeaveRequests ADD RejectionReason nvarchar(1000) NULL;
        IF COL_LENGTH(N''dbo.LeaveRequests'', N''ReviewedAtUtc'') IS NULL
            ALTER TABLE dbo.LeaveRequests ADD ReviewedAtUtc datetime2(7) NULL;
        IF COL_LENGTH(N''dbo.LeaveRequests'', N''ReviewedByUserId'') IS NULL
            ALTER TABLE dbo.LeaveRequests ADD ReviewedByUserId uniqueidentifier NULL;

        IF EXISTS (
            SELECT 1 FROM @Expected e LEFT JOIN sys.columns c ON c.object_id = @LeaveObjectId AND c.name = e.ColumnName
            WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName OR c.max_length <> e.ByteLength
                OR c.scale <> e.ExpectedScale OR c.is_nullable <> 1 OR c.default_object_id <> 0
        )
            THROW 51488, N''Các cột review chưa khớp sau khi cập nhật.'', 1;

        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
        VALUES (@MigrationId, N''9.0.2'');
    END;

    IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory WHERE MigrationId = @MigrationId AND ProductVersion = N''9.0.2'') <> 1
        THROW 51489, N''Không xác minh được migration history sau cập nhật.'', 1;

    COMMIT TRANSACTION;
    SELECT @MigrationId AS MigrationId, @ExistingColumns AS ColumnsBefore, @AlreadyApplied AS AlreadyApplied;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddEmployeeSalaryRates
    IF @Before<9
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;

    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''HRShiftManagement:AddNotifications'',
        @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'',
        @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51503, N''Không lấy được khóa triển khai database. Hãy kiểm tra phiên chạy SQL khác.'', 1;

    DECLARE @MigrationId nvarchar(150) = N''20261214025313_AddEmployeeSalaryRates'';
    DECLARE @PrereqMigrationId nvarchar(150) = N''20261206032034_AddLeaveRequestReview'';
    DECLARE @ProductVersion nvarchar(32) = N''9.0.2'';

    IF OBJECT_ID(N''dbo.__EFMigrationsHistory'', N''U'') IS NULL
        THROW 51504, N''Thiếu bảng dbo.__EFMigrationsHistory.'', 1;

    IF OBJECT_ID(N''dbo.Users'', N''U'') IS NULL
        THROW 51505, N''Thiếu bảng nền dbo.Users.'', 1;

    DECLARE @HasTargetHistory bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @MigrationId
    ) THEN 1 ELSE 0 END;
    DECLARE @HasTargetTable bit = CASE WHEN OBJECT_ID(N''dbo.EmployeeSalaryRates'', N''U'') IS NOT NULL THEN 1 ELSE 0 END;

    IF @HasTargetHistory <> @HasTargetTable
        THROW 51506, N''Trạng thái dbo.EmployeeSalaryRates và __EFMigrationsHistory không đồng bộ. Dừng kiểm tra.'', 1;

    DECLARE @Required TABLE (Id nvarchar(150) PRIMARY KEY);
    INSERT INTO @Required VALUES
        (N''20261102064120_InitialAuthentication''),
        (N''20261107083846_AddShiftManagement''),
        (N''20261117041914_AddEmployeeProfiles''),
        (N''20261201064335_AddNotifications''),
        (N''20261201133748_AddAttendance''),
        (N''20261202021603_AddLeaveRequests''),
        (N''20261202090215_AddShiftChangeRequests''),
        (@PrereqMigrationId);
    IF EXISTS (
        SELECT Id FROM @Required
        EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion = @ProductVersion
    ) OR EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory h
        WHERE h.ProductVersion <> @ProductVersion
           OR (h.MigrationId <> @MigrationId AND NOT EXISTS (SELECT 1 FROM @Required r WHERE r.Id = h.MigrationId))
    ) OR OBJECT_ID(N''dbo.Payrolls'') IS NOT NULL OR OBJECT_ID(N''dbo.PayrollItems'') IS NOT NULL
        THROW 51507, N''Migration nền chưa đồng bộ hoặc history nằm ngoài trạng thái hỗ trợ.'', 1;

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

    DECLARE @RateTable int = OBJECT_ID(N''dbo.EmployeeSalaryRates'', N''U'');
    DECLARE @Columns TABLE (Name sysname, TypeName sysname, Bytes smallint, Nullable bit, ExpectedScale tinyint);
    INSERT INTO @Columns VALUES
        (N''Id'', N''uniqueidentifier'', 16, 0, 0), (N''UserId'', N''uniqueidentifier'', 16, 0, 0),
        (N''HourlyRate'', N''decimal'', 9, 0, 2), (N''EffectiveYear'', N''int'', 4, 0, 0),
        (N''EffectiveMonth'', N''int'', 4, 0, 0), (N''CreatedAt'', N''datetime2'', 8, 0, 7),
        (N''UpdatedAt'', N''datetime2'', 8, 1, 7), (N''CreatedBy'', N''nvarchar'', 72, 1, 0),
        (N''UpdatedBy'', N''nvarchar'', 72, 1, 0);
    IF EXISTS (
        SELECT 1 FROM @Columns e LEFT JOIN sys.columns c ON c.object_id = @RateTable AND c.name = e.Name
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName OR c.max_length <> e.Bytes
            OR c.is_nullable <> e.Nullable OR c.scale <> e.ExpectedScale OR c.default_object_id <> 0
            OR c.is_computed <> 0 OR (e.Name = N''HourlyRate'' AND c.precision <> 18)
    ) OR (SELECT COUNT(*) FROM sys.columns WHERE object_id = @RateTable) <> 9
        THROW 51508, N''Các cột EmployeeSalaryRates không khớp migration.'', 1;

    IF NOT EXISTS (
        SELECT 1 FROM sys.indexes i JOIN sys.index_columns k
           ON k.object_id = i.object_id AND k.index_id = i.index_id AND k.key_ordinal = 1
        WHERE i.object_id = @RateTable AND i.name = N''PK_EmployeeSalaryRates''
           AND i.is_primary_key = 1 AND i.is_disabled = 0 AND COL_NAME(k.object_id, k.column_id) = N''Id''
           AND 1 = (SELECT COUNT(*) FROM sys.index_columns x WHERE x.object_id = i.object_id AND x.index_id = i.index_id AND x.key_ordinal > 0)
    ) OR NOT EXISTS (
        SELECT 1 FROM sys.indexes i
        WHERE i.object_id = @RateTable AND i.name = N''IX_EmployeeSalaryRates_UserId_EffectiveYear_EffectiveMonth''
           AND i.is_unique = 1 AND i.is_disabled = 0 AND i.has_filter = 0
           AND 3 = (SELECT COUNT(*) FROM sys.index_columns x WHERE x.object_id = i.object_id AND x.index_id = i.index_id AND x.key_ordinal > 0)
           AND NOT EXISTS (
               SELECT 1 FROM sys.index_columns x WHERE x.object_id = i.object_id AND x.index_id = i.index_id AND x.key_ordinal > 0
                   AND (x.is_descending_key <> 0 OR COL_NAME(x.object_id, x.column_id) <>
                        CASE x.key_ordinal WHEN 1 THEN N''UserId'' WHEN 2 THEN N''EffectiveYear'' ELSE N''EffectiveMonth'' END)
           )
    )
        THROW 51509, N''PK hoặc unique index EmployeeSalaryRates không khớp.'', 1;

    IF NOT EXISTS (
        SELECT 1 FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id = f.object_id
        WHERE f.name = N''FK_EmployeeSalaryRates_Users_UserId'' AND f.parent_object_id = @RateTable
          AND f.referenced_object_id = OBJECT_ID(N''dbo.Users'', N''U'') AND f.is_disabled = 0 AND f.is_not_trusted = 0
          AND f.delete_referential_action = 0 AND f.update_referential_action = 0
          AND COL_NAME(k.parent_object_id, k.parent_column_id) = N''UserId''
          AND COL_NAME(k.referenced_object_id, k.referenced_column_id) = N''Id''
          AND 1 = (SELECT COUNT(*) FROM sys.foreign_key_columns x WHERE x.constraint_object_id = f.object_id)
    ) OR 3 <> (
        SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = @RateTable AND is_disabled = 0
           AND is_not_trusted = 0 AND name IN (N''CK_EmployeeSalaryRates_EffectiveMonth'', N''CK_EmployeeSalaryRates_EffectiveYear'', N''CK_EmployeeSalaryRates_HourlyRate'')
    )
        THROW 51510, N''FK hoặc CHECK của EmployeeSalaryRates không khớp.'', 1;

    IF @HasTargetHistory = 0
        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@MigrationId, @ProductVersion);

    COMMIT TRANSACTION;

    SELECT @MigrationId AS MigrationId, @HasTargetHistory AS AlreadyApplied;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddPayrollManagement
    IF @Before<10
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N''HRShiftManagement:AddNotifications'', @LockMode = N''Exclusive'',
        @LockOwner = N''Transaction'', @LockTimeout = 10000;
    IF COALESCE(@LockResult, -999) NOT IN (0, 1)
        THROW 51603, N''Không lấy được khóa triển khai database.'', 1;

    IF OBJECT_ID(N''dbo.__EFMigrationsHistory'', N''U'') IS NULL
        THROW 51604, N''Thiếu bảng migration history.'', 1;

    DECLARE @ExpectedHistory TABLE (MigrationId nvarchar(150) PRIMARY KEY);
    INSERT INTO @ExpectedHistory VALUES
        (N''20261102064120_InitialAuthentication''),
        (N''20261107083846_AddShiftManagement''),
        (N''20261117041914_AddEmployeeProfiles''),
        (N''20261201064335_AddNotifications''),
        (N''20261201133748_AddAttendance''),
        (N''20261202021603_AddLeaveRequests''),
        (N''20261202090215_AddShiftChangeRequests''),
        (N''20261206032034_AddLeaveRequestReview''),
        (N''20261214025313_AddEmployeeSalaryRates'');

    IF EXISTS (
        SELECT MigrationId FROM @ExpectedHistory
        EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion = N''9.0.2''
    ) OR OBJECT_ID(N''dbo.Users'', N''U'') IS NULL
      OR OBJECT_ID(N''dbo.Attendances'', N''U'') IS NULL
      OR OBJECT_ID(N''dbo.ShiftAssignments'', N''U'') IS NULL
      OR OBJECT_ID(N''dbo.EmployeeProfiles'', N''U'') IS NULL
      OR COL_LENGTH(N''dbo.LeaveRequests'', N''RejectionReason'') <> 2000
      OR COL_LENGTH(N''dbo.LeaveRequests'', N''ReviewedAtUtc'') <> 8
      OR COL_LENGTH(N''dbo.LeaveRequests'', N''ReviewedByUserId'') <> 16
      OR COL_LENGTH(N''dbo.LeaveRequests'', N''RejectionReason'') IS NULL
      OR COL_LENGTH(N''dbo.LeaveRequests'', N''ReviewedAtUtc'') IS NULL
      OR COL_LENGTH(N''dbo.LeaveRequests'', N''ReviewedByUserId'') IS NULL
      OR NOT EXISTS (
        SELECT 1 FROM sys.columns
        WHERE object_id = OBJECT_ID(N''dbo.EmployeeSalaryRates'', N''U'') AND name = N''HourlyRate''
            AND TYPE_NAME(user_type_id) = N''decimal'' AND precision = 18 AND scale = 2 AND is_nullable = 0
    )
        THROW 51605, N''Thiếu migration nền hoặc schema nguồn chưa đồng bộ.'', 1;

    DECLARE @Migration nvarchar(150) = N''20261215001219_AddPayrollManagement'';
    DECLARE @AlreadyApplied bit = CASE WHEN EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @Migration
    ) THEN 1 ELSE 0 END;

    IF EXISTS (
        SELECT 1 FROM dbo.__EFMigrationsHistory h
        WHERE NOT EXISTS (SELECT 1 FROM @ExpectedHistory e WHERE e.MigrationId = h.MigrationId)
          AND (h.MigrationId <> @Migration OR h.ProductVersion <> N''9.0.2'')
    )
        THROW 51606, N''Migration history nằm ngoài baseline hỗ trợ của script.'', 1;

    IF @AlreadyApplied = 0
    BEGIN
        IF OBJECT_ID(N''dbo.Payrolls'') IS NOT NULL OR OBJECT_ID(N''dbo.PayrollItems'') IS NOT NULL
            THROW 51607, N''Payroll đã có object nhưng thiếu migration history. Dừng đối chiếu.'', 1;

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
            CONSTRAINT [CK_Payrolls_Currency] CHECK ([Currency] = ''VND''),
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
        (N''Payrolls'', N''Id'', N''uniqueidentifier'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''Year'', N''int'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''Month'', N''int'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''PeriodStart'', N''date'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''PeriodEndExclusive'', N''date'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''TotalEmployees'', N''int'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''TotalWorkingMinutes'', N''bigint'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''TotalAmount'', N''decimal'', 0, NULL, 18, 0),
        (N''Payrolls'', N''Currency'', N''varchar'', 0, 3, NULL, NULL),
        (N''Payrolls'', N''PreviewHash'', N''varchar'', 0, 64, NULL, NULL),
        (N''Payrolls'', N''CalculationVersion'', N''int'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''ConfirmedAtUtc'', N''datetimeoffset'', 0, NULL, NULL, NULL),
        (N''Payrolls'', N''ConfirmedByUserId'', N''uniqueidentifier'', 0, NULL, NULL, NULL),
        (N''PayrollItems'', N''Id'', N''uniqueidentifier'', 0, NULL, NULL, NULL),
        (N''PayrollItems'', N''PayrollId'', N''uniqueidentifier'', 0, NULL, NULL, NULL),
        (N''PayrollItems'', N''UserId'', N''uniqueidentifier'', 0, NULL, NULL, NULL),
        (N''PayrollItems'', N''EmployeeCodeSnapshot'', N''nvarchar'', 0, 48, NULL, NULL),
        (N''PayrollItems'', N''FullNameSnapshot'', N''nvarchar'', 0, 400, NULL, NULL),
        (N''PayrollItems'', N''SalaryRateId'', N''uniqueidentifier'', 1, NULL, NULL, NULL),
        (N''PayrollItems'', N''HourlyRateSnapshot'', N''decimal'', 1, NULL, 18, 2),
        (N''PayrollItems'', N''EffectiveYearSnapshot'', N''int'', 1, NULL, NULL, NULL),
        (N''PayrollItems'', N''EffectiveMonthSnapshot'', N''int'', 1, NULL, NULL, NULL),
        (N''PayrollItems'', N''TotalWorkingMinutes'', N''bigint'', 0, NULL, NULL, NULL),
        (N''PayrollItems'', N''TotalSalary'', N''decimal'', 0, NULL, 18, 0),
        (N''PayrollItems'', N''AttendanceCount'', N''int'', 0, NULL, NULL, NULL),
        (N''PayrollItems'', N''EvidenceJson'', N''nvarchar'', 0, -1, NULL, NULL);

    IF EXISTS (
        SELECT 1 FROM @ExpectedColumns e
        LEFT JOIN sys.columns c ON c.object_id = OBJECT_ID(N''dbo.'' + e.TableName, N''U'') AND c.name = e.ColumnName
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id) <> e.TypeName OR c.is_nullable <> e.Nullable
            OR (e.ByteLength IS NOT NULL AND c.max_length <> e.ByteLength)
            OR (e.ExpectedPrecision IS NOT NULL AND c.precision <> e.ExpectedPrecision)
            OR (e.ExpectedScale IS NOT NULL AND c.scale <> e.ExpectedScale)
    ) OR (SELECT COUNT(*) FROM sys.columns WHERE object_id IN (OBJECT_ID(N''dbo.Payrolls''), OBJECT_ID(N''dbo.PayrollItems''))) <> 26
        THROW 51608, N''Các cột Payroll không khớp migration.'', 1;

    DECLARE @ExpectedIndexes TABLE (TableName sysname, IndexName sysname, FirstKey sysname, SecondKey sysname NULL, IsUnique bit, Descending bit);
    INSERT INTO @ExpectedIndexes VALUES
        (N''Payrolls'', N''PK_Payrolls'', N''Id'', NULL, 1, 0),
        (N''PayrollItems'', N''PK_PayrollItems'', N''Id'', NULL, 1, 0),
        (N''Payrolls'', N''IX_Payrolls_Year_Month'', N''Year'', N''Month'', 1, 1),
        (N''Payrolls'', N''IX_Payrolls_ConfirmedByUserId'', N''ConfirmedByUserId'', NULL, 0, 0),
        (N''PayrollItems'', N''IX_PayrollItems_PayrollId_UserId'', N''PayrollId'', N''UserId'', 1, 0),
        (N''PayrollItems'', N''IX_PayrollItems_SalaryRateId'', N''SalaryRateId'', NULL, 0, 0),
        (N''PayrollItems'', N''IX_PayrollItems_UserId'', N''UserId'', NULL, 0, 0);

    IF EXISTS (
        SELECT 1 FROM @ExpectedIndexes e
        WHERE NOT EXISTS (
            SELECT 1 FROM sys.indexes i
            WHERE i.object_id = OBJECT_ID(N''dbo.'' + e.TableName) AND i.name = e.IndexName
                AND i.is_unique = e.IsUnique AND i.is_disabled = 0 AND i.has_filter = 0
                AND i.is_primary_key = CASE WHEN LEFT(e.IndexName, 3) = N''PK_'' THEN 1 ELSE 0 END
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
        THROW 51609, N''PK hoặc indexes Payroll không khớp migration.'', 1;

    IF (SELECT COUNT(*) FROM sys.check_constraints
        WHERE is_disabled = 0 AND is_not_trusted = 0 AND (
            (parent_object_id = OBJECT_ID(N''dbo.Payrolls'') AND name IN (N''CK_Payrolls_Currency'', N''CK_Payrolls_Period'', N''CK_Payrolls_Totals'')) OR
            (parent_object_id = OBJECT_ID(N''dbo.PayrollItems'') AND name IN (N''CK_PayrollItems_Rate'', N''CK_PayrollItems_Totals'')))) <> 5
        THROW 51610, N''Thiếu CHECK constraint Payroll hoặc constraint chưa trusted.'', 1;

    DECLARE @ExpectedFks TABLE (SourceTable sysname, SourceColumn sysname, TargetTable sysname, FkName sysname);
    INSERT INTO @ExpectedFks VALUES
        (N''Payrolls'', N''ConfirmedByUserId'', N''Users'', N''FK_Payrolls_Users_ConfirmedByUserId''),
        (N''PayrollItems'', N''UserId'', N''Users'', N''FK_PayrollItems_Users_UserId''),
        (N''PayrollItems'', N''PayrollId'', N''Payrolls'', N''FK_PayrollItems_Payrolls_PayrollId''),
        (N''PayrollItems'', N''SalaryRateId'', N''EmployeeSalaryRates'', N''FK_PayrollItems_EmployeeSalaryRates_SalaryRateId'');

    IF EXISTS (
        SELECT 1 FROM @ExpectedFks e WHERE NOT EXISTS (
            SELECT 1 FROM sys.foreign_keys f JOIN sys.foreign_key_columns c ON c.constraint_object_id = f.object_id
            WHERE f.name = e.FkName AND c.parent_object_id = OBJECT_ID(N''dbo.'' + e.SourceTable)
                AND c.referenced_object_id = OBJECT_ID(N''dbo.'' + e.TargetTable)
                AND COL_NAME(c.parent_object_id, c.parent_column_id) = e.SourceColumn
                AND COL_NAME(c.referenced_object_id, c.referenced_column_id) = N''Id''
                AND f.delete_referential_action = 0 AND f.update_referential_action = 0
                AND f.is_disabled = 0 AND f.is_not_trusted = 0
                AND (SELECT COUNT(*) FROM sys.foreign_key_columns k WHERE k.constraint_object_id = f.object_id) = 1
        )
    )
        THROW 51611, N''FK Payroll không khớp migration.'', 1;

    IF @AlreadyApplied = 0
        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion) VALUES (@Migration, N''9.0.2'');

    COMMIT TRANSACTION;
    SELECT @Migration AS MigrationId, @AlreadyApplied AS AlreadyApplied, DB_NAME() AS DatabaseName;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddEmployeeAchievements
    IF @Before<11
    BEGIN
        EXEC sys.sp_executesql N'
BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE @Lock int;
    EXEC @Lock = sys.sp_getapplock @Resource=N''HRShiftManagement:AddNotifications'',
        @LockMode=''Exclusive'', @LockOwner=''Transaction'', @LockTimeout=10000;
    IF COALESCE(@Lock, -999) NOT IN (0,1)
        THROW 51702, N''Không lấy được khóa triển khai.'', 1;

    IF OBJECT_ID(N''dbo.__EFMigrationsHistory'', N''U'') IS NULL OR OBJECT_ID(N''dbo.Users'', N''U'') IS NULL
       OR OBJECT_ID(N''dbo.Payrolls'', N''U'') IS NULL OR OBJECT_ID(N''dbo.PayrollItems'', N''U'') IS NULL
       OR OBJECT_ID(N''dbo.EmployeeSalaryRates'', N''U'') IS NULL
       OR COL_LENGTH(N''dbo.PayrollItems'', N''EvidenceJson'') <> -1 OR COL_LENGTH(N''dbo.PayrollItems'', N''EvidenceJson'') IS NULL
        THROW 51703, N''Thiếu schema nền Payroll hoặc Users.'', 1;

    DECLARE @Required TABLE (Id nvarchar(150) PRIMARY KEY);
    INSERT INTO @Required VALUES
        (N''20261102064120_InitialAuthentication''),
        (N''20261107083846_AddShiftManagement''),
        (N''20261117041914_AddEmployeeProfiles''),
        (N''20261201064335_AddNotifications''),
        (N''20261201133748_AddAttendance''),
        (N''20261202021603_AddLeaveRequests''),
        (N''20261202090215_AddShiftChangeRequests''),
        (N''20261206032034_AddLeaveRequestReview''),
        (N''20261214025313_AddEmployeeSalaryRates''),
        (N''20261215001219_AddPayrollManagement'');
    DECLARE @Migration nvarchar(150) = N''20261215012725_AddEmployeeAchievements'';
    IF EXISTS (SELECT Id FROM @Required EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion=N''9.0.2'')
       OR EXISTS (
           SELECT 1 FROM dbo.__EFMigrationsHistory h
           WHERE h.ProductVersion<>N''9.0.2'' OR (h.MigrationId<>@Migration AND NOT EXISTS(SELECT 1 FROM @Required r WHERE r.Id=h.MigrationId))
       )
        THROW 51704, N''Migration history nằm ngoài baseline được hỗ trợ.'', 1;

    DECLARE @AlreadyApplied bit = CASE WHEN EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId=@Migration) THEN 1 ELSE 0 END;
    IF @AlreadyApplied=0
    BEGIN
        IF OBJECT_ID(N''dbo.Badges'') IS NOT NULL OR OBJECT_ID(N''dbo.EmployeeBadges'') IS NOT NULL
            THROW 51705, N''Đã có bảng huy hiệu nhưng thiếu history. Dừng audit.'', 1;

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
            CONSTRAINT [CK_Badges_Name] CHECK (TRIM([Name]) <> ''''),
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
        (N''Badges'', N''Id'', N''uniqueidentifier'', 0, NULL, NULL),
        (N''Badges'', N''Name'', N''nvarchar'', 0, 240, NULL),
        (N''Badges'', N''Description'', N''nvarchar'', 0, 2000, NULL),
        (N''Badges'', N''ImagePath'', N''varchar'', 0, 80, NULL),
        (N''Badges'', N''RewardPoints'', N''int'', 0, NULL, NULL),
        (N''Badges'', N''IsActive'', N''bit'', 0, NULL, NULL),
        (N''Badges'', N''CreatedAt'', N''datetime2'', 0, NULL, 7),
        (N''Badges'', N''UpdatedAt'', N''datetime2'', 1, NULL, 7),
        (N''Badges'', N''CreatedBy'', N''nvarchar'', 1, -1, NULL),
        (N''Badges'', N''UpdatedBy'', N''nvarchar'', 1, -1, NULL),
        (N''EmployeeBadges'', N''Id'', N''uniqueidentifier'', 0, NULL, NULL),
        (N''EmployeeBadges'', N''UserId'', N''uniqueidentifier'', 0, NULL, NULL),
        (N''EmployeeBadges'', N''BadgeId'', N''uniqueidentifier'', 0, NULL, NULL),
        (N''EmployeeBadges'', N''BadgeNameSnapshot'', N''nvarchar'', 0, 240, NULL),
        (N''EmployeeBadges'', N''BadgeDescriptionSnapshot'', N''nvarchar'', 0, 2000, NULL),
        (N''EmployeeBadges'', N''BadgeImageSnapshot'', N''varchar'', 0, 80, NULL),
        (N''EmployeeBadges'', N''AwardedPoints'', N''int'', 0, NULL, NULL),
        (N''EmployeeBadges'', N''AwardedAtUtc'', N''datetime2'', 0, NULL, 7),
        (N''EmployeeBadges'', N''AwardedByUserId'', N''uniqueidentifier'', 0, NULL, NULL),
        (N''EmployeeBadges'', N''CreatedAt'', N''datetime2'', 0, NULL, 7),
        (N''EmployeeBadges'', N''UpdatedAt'', N''datetime2'', 1, NULL, 7),
        (N''EmployeeBadges'', N''CreatedBy'', N''nvarchar'', 1, -1, NULL),
        (N''EmployeeBadges'', N''UpdatedBy'', N''nvarchar'', 1, -1, NULL);
    IF EXISTS (
        SELECT 1 FROM @Columns e LEFT JOIN sys.columns c ON c.object_id=OBJECT_ID(N''dbo.''+e.TableName,N''U'') AND c.name=e.ColumnName
        WHERE c.column_id IS NULL OR TYPE_NAME(c.user_type_id)<>e.TypeName OR c.is_nullable<>e.Nullable
           OR (e.Bytes IS NOT NULL AND c.max_length<>e.Bytes) OR (e.ExpectedScale IS NOT NULL AND c.scale<>e.ExpectedScale)
           OR c.default_object_id<>0 OR c.is_computed<>0
    ) OR (SELECT COUNT(*) FROM sys.columns WHERE object_id IN (OBJECT_ID(N''dbo.Badges''),OBJECT_ID(N''dbo.EmployeeBadges''))) <> 23
        THROW 51706, N''Cột huy hiệu không khớp migration.'', 1;

    DECLARE @Indexes TABLE (TableName sysname, IndexName sysname, Keys nvarchar(200), IsUnique bit, IsPk bit);
    INSERT INTO @Indexes VALUES
        (N''Badges'', N''PK_Badges'', N''Id:0'', 1, 1),
        (N''EmployeeBadges'', N''PK_EmployeeBadges'', N''Id:0'', 1, 1),
        (N''EmployeeBadges'', N''IX_EmployeeBadges_BadgeId'', N''BadgeId:0'', 0, 0),
        (N''EmployeeBadges'', N''IX_EmployeeBadges_AwardedByUserId'', N''AwardedByUserId:0'', 0, 0),
        (N''EmployeeBadges'', N''IX_EmployeeBadges_UserId_BadgeId'', N''UserId:0,BadgeId:0'', 1, 0),
        (N''EmployeeBadges'', N''IX_EmployeeBadges_UserId_AwardedAtUtc_Id'', N''UserId:0,AwardedAtUtc:1,Id:1'', 0, 0);
    IF EXISTS (
        SELECT 1 FROM @Indexes e WHERE NOT EXISTS (
          SELECT 1 FROM sys.indexes i
          WHERE i.object_id=OBJECT_ID(N''dbo.''+e.TableName,N''U'') AND i.name=e.IndexName
              AND i.is_unique=e.IsUnique AND i.is_primary_key=e.IsPk AND i.is_disabled=0 AND i.has_filter=0
              AND e.Keys=(
                  SELECT STRING_AGG(CONCAT(COL_NAME(k.object_id,k.column_id),N'':'',k.is_descending_key),N'','')
                      WITHIN GROUP (ORDER BY k.key_ordinal)
                  FROM sys.index_columns k WHERE k.object_id=i.object_id AND k.index_id=i.index_id AND k.key_ordinal>0
              )
        )
    )
        THROW 51707, N''Index hoặc PK huy hiệu không khớp migration.'', 1;

    DECLARE @Fks TABLE (FkName sysname, SourceColumn sysname, TargetTable sysname);
    INSERT INTO @Fks VALUES
        (N''FK_EmployeeBadges_Badges_BadgeId'', N''BadgeId'', N''Badges''),
        (N''FK_EmployeeBadges_Users_UserId'', N''UserId'', N''Users''),
        (N''FK_EmployeeBadges_Users_AwardedByUserId'', N''AwardedByUserId'', N''Users'');
    IF EXISTS (
        SELECT 1 FROM @Fks e WHERE NOT EXISTS (
            SELECT 1 FROM sys.foreign_keys f JOIN sys.foreign_key_columns k ON k.constraint_object_id=f.object_id
            WHERE f.name=e.FkName AND k.parent_object_id=OBJECT_ID(N''dbo.EmployeeBadges'',N''U'')
                AND k.referenced_object_id=OBJECT_ID(N''dbo.''+e.TargetTable,N''U'')
                AND COL_NAME(k.parent_object_id,k.parent_column_id)=e.SourceColumn
                AND COL_NAME(k.referenced_object_id,k.referenced_column_id)=N''Id''
                AND f.delete_referential_action=0 AND f.update_referential_action=0 AND f.is_disabled=0 AND f.is_not_trusted=0
                AND (SELECT COUNT(*) FROM sys.foreign_key_columns x WHERE x.constraint_object_id=f.object_id)=1
        )
    ) OR (SELECT COUNT(*) FROM sys.check_constraints
        WHERE is_disabled=0 AND is_not_trusted=0 AND (
            (parent_object_id=OBJECT_ID(N''dbo.Badges'') AND name IN (N''CK_Badges_Name'',N''CK_Badges_RewardPoints''))
            OR (parent_object_id=OBJECT_ID(N''dbo.EmployeeBadges'') AND name=N''CK_EmployeeBadges_AwardedPoints'')
        ))<>3
        THROW 51708, N''FK hoặc CHECK huy hiệu không khớp migration.'', 1;

    IF @AlreadyApplied=0 INSERT INTO dbo.__EFMigrationsHistory (MigrationId,ProductVersion) VALUES (@Migration,N''9.0.2'');
    COMMIT TRANSACTION;
    SELECT @Migration AS MigrationId, @AlreadyApplied AS AlreadyApplied, DB_NAME() AS DatabaseName;
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;';
    END;

    -- AddEmployeeAdminMessaging (#12)
    IF @Before<12
    BEGIN
        IF OBJECT_ID(N'dbo.Conversations', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Conversations] (
                [Id] uniqueidentifier NOT NULL,
                [EmployeeId] uniqueidentifier NOT NULL,
                [LastMessageAtUtc] datetime2(7) NULL,
                [CreatedAt] datetime2(7) NOT NULL,
                [UpdatedAt] datetime2(7) NULL,
                [CreatedBy] nvarchar(36) NULL,
                [UpdatedBy] nvarchar(36) NULL,
                CONSTRAINT [PK_Conversations] PRIMARY KEY ([Id]),
                CONSTRAINT [FK_Conversations_Users_EmployeeId] FOREIGN KEY ([EmployeeId]) REFERENCES [dbo].[Users] ([Id])
            );
        END;

        IF OBJECT_ID(N'dbo.Messages', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[Messages] (
                [Id] uniqueidentifier NOT NULL,
                [ConversationId] uniqueidentifier NOT NULL,
                [SenderId] uniqueidentifier NOT NULL,
                [Content] nvarchar(max) NOT NULL,
                [SentAtUtc] datetime2(7) NOT NULL,
                [CreatedAt] datetime2(7) NOT NULL,
                [UpdatedAt] datetime2(7) NULL,
                [CreatedBy] nvarchar(36) NULL,
                [UpdatedBy] nvarchar(36) NULL,
                CONSTRAINT [PK_Messages] PRIMARY KEY ([Id]),
                CONSTRAINT [CK_Messages_Content_Length] CHECK (LEN([Content]) <= 5000),
                CONSTRAINT [CK_Messages_Content_NotEmpty] CHECK (LEN(LTRIM(RTRIM([Content]))) > 0),
                CONSTRAINT [FK_Messages_Conversations_ConversationId] FOREIGN KEY ([ConversationId]) REFERENCES [dbo].[Conversations] ([Id]),
                CONSTRAINT [FK_Messages_Users_SenderId] FOREIGN KEY ([SenderId]) REFERENCES [dbo].[Users] ([Id])
            );
        END;

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Conversations', N'U') AND name = N'IX_Conversations_EmployeeId')
            CREATE UNIQUE INDEX [IX_Conversations_EmployeeId]
                ON [dbo].[Conversations] ([EmployeeId]);

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Conversations', N'U') AND name = N'IX_Conversations_LastMessageAtUtc_Id')
            CREATE INDEX [IX_Conversations_LastMessageAtUtc_Id]
                ON [dbo].[Conversations] ([LastMessageAtUtc] DESC, [Id] DESC);

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Messages', N'U') AND name = N'IX_Messages_ConversationId_SentAtUtc_Id')
            CREATE INDEX [IX_Messages_ConversationId_SentAtUtc_Id]
                ON [dbo].[Messages] ([ConversationId], [SentAtUtc], [Id]);

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Messages', N'U') AND name = N'IX_Messages_SenderId')
            CREATE INDEX [IX_Messages_SenderId]
                ON [dbo].[Messages] ([SenderId]);

        IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261221022409_AddEmployeeAdminMessaging')
            INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
            VALUES (N'20261221022409_AddEmployeeAdminMessaging', N'9.0.2');
    END;

    -- AddShiftChangeRequestReview (#13)
    IF @Before<13
    BEGIN
        IF COL_LENGTH(N'dbo.ShiftChangeRequests', N'RejectionReason') IS NULL
            ALTER TABLE [dbo].[ShiftChangeRequests] ADD [RejectionReason] nvarchar(1000) NULL;

        IF COL_LENGTH(N'dbo.ShiftChangeRequests', N'ReviewedAtUtc') IS NULL
            ALTER TABLE [dbo].[ShiftChangeRequests] ADD [ReviewedAtUtc] datetime2(7) NULL;

        IF COL_LENGTH(N'dbo.ShiftChangeRequests', N'ReviewedByUserId') IS NULL
            ALTER TABLE [dbo].[ShiftChangeRequests] ADD [ReviewedByUserId] uniqueidentifier NULL;

        IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261223143320_AddShiftChangeRequestReview')
            INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
            VALUES (N'20261223143320_AddShiftChangeRequestReview', N'9.0.2');
    END;

    -- AddInternalNewsTables (20261214014107_AddInternalNewsTables - US 6.4 Bảng tin nội bộ)
    IF OBJECT_ID(N'dbo.InternalPosts', N'U') IS NULL
    BEGIN
        CREATE TABLE [dbo].[InternalPosts] (
            [Id] uniqueidentifier NOT NULL,
            [Title] nvarchar(200) NOT NULL,
            [Content] nvarchar(max) NOT NULL,
            [ImagePath] nvarchar(500) NULL,
            [AuthorId] uniqueidentifier NOT NULL,
            [CreatedAt] datetime2 NOT NULL,
            [UpdatedAt] datetime2 NULL,
            [CreatedBy] nvarchar(36) NULL,
            [UpdatedBy] nvarchar(36) NULL,
            CONSTRAINT [PK_InternalPosts] PRIMARY KEY ([Id]),
            CONSTRAINT [FK_InternalPosts_Users_AuthorId] FOREIGN KEY ([AuthorId]) REFERENCES [dbo].[Users] ([Id]) ON DELETE NO ACTION
        );
    END;

    IF OBJECT_ID(N'dbo.InternalPostLikes', N'U') IS NULL
    BEGIN
        CREATE TABLE [dbo].[InternalPostLikes] (
            [Id] uniqueidentifier NOT NULL,
            [PostId] uniqueidentifier NOT NULL,
            [UserId] uniqueidentifier NOT NULL,
            [CreatedAt] datetime2 NOT NULL,
            [UpdatedAt] datetime2 NULL,
            [CreatedBy] nvarchar(36) NULL,
            [UpdatedBy] nvarchar(max) NULL,
            CONSTRAINT [PK_InternalPostLikes] PRIMARY KEY ([Id]),
            CONSTRAINT [FK_InternalPostLikes_InternalPosts_PostId] FOREIGN KEY ([PostId]) REFERENCES [dbo].[InternalPosts] ([Id]) ON DELETE CASCADE,
            CONSTRAINT [FK_InternalPostLikes_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id]) ON DELETE NO ACTION
        );
    END;

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.InternalPosts', N'U') AND name = N'IX_InternalPosts_AuthorId')
        CREATE INDEX [IX_InternalPosts_AuthorId]
            ON [dbo].[InternalPosts] ([AuthorId]);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.InternalPosts', N'U') AND name = N'IX_InternalPosts_CreatedAt_Id')
        CREATE INDEX [IX_InternalPosts_CreatedAt_Id]
            ON [dbo].[InternalPosts] ([CreatedAt] DESC, [Id] DESC);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.InternalPostLikes', N'U') AND name = N'IX_InternalPostLikes_PostId_UserId')
        CREATE UNIQUE INDEX [IX_InternalPostLikes_PostId_UserId]
            ON [dbo].[InternalPostLikes] ([PostId], [UserId]);

    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.InternalPostLikes', N'U') AND name = N'IX_InternalPostLikes_UserId')
        CREATE INDEX [IX_InternalPostLikes_UserId]
            ON [dbo].[InternalPostLikes] ([UserId]);

    IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = @InternalNewsMigration)
        INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
        VALUES (@InternalNewsMigration, N'9.0.2');

    -- AddMessageAttachments (#14 - 20261225145830_AddMessageAttachments)
    IF @Before < 14
    BEGIN
        IF COL_LENGTH(N'dbo.Messages', N'OriginalFileName') IS NULL
            ALTER TABLE [dbo].[Messages] ADD [OriginalFileName] nvarchar(255) NULL;

        IF COL_LENGTH(N'dbo.Messages', N'StoredFileName') IS NULL
            ALTER TABLE [dbo].[Messages] ADD [StoredFileName] nvarchar(100) NULL;

        IF COL_LENGTH(N'dbo.Messages', N'ContentType') IS NULL
            ALTER TABLE [dbo].[Messages] ADD [ContentType] nvarchar(150) NULL;

        IF COL_LENGTH(N'dbo.Messages', N'FileSizeBytes') IS NULL
            ALTER TABLE [dbo].[Messages] ADD [FileSizeBytes] bigint NULL;

        IF COL_LENGTH(N'dbo.Messages', N'IsImage') IS NULL
            ALTER TABLE [dbo].[Messages] ADD [IsImage] bit NULL;

        IF EXISTS (
            SELECT 1 FROM sys.check_constraints
            WHERE parent_object_id = OBJECT_ID(N'dbo.Messages', N'U')
              AND name = N'CK_Messages_Content_NotEmpty'
        )
            ALTER TABLE [dbo].[Messages] DROP CONSTRAINT [CK_Messages_Content_NotEmpty];

        ALTER TABLE [dbo].[Messages] WITH CHECK
            ADD CONSTRAINT [CK_Messages_Content_NotEmpty]
            CHECK ((LEN(LTRIM(RTRIM([Content]))) > 0 OR [StoredFileName] IS NOT NULL));

        IF NOT EXISTS (
            SELECT 1 FROM sys.check_constraints
            WHERE parent_object_id = OBJECT_ID(N'dbo.Messages', N'U')
              AND name = N'CK_Messages_Attachment_Integrity'
        )
            ALTER TABLE [dbo].[Messages] WITH CHECK
                ADD CONSTRAINT [CK_Messages_Attachment_Integrity]
                CHECK (([StoredFileName] IS NULL AND [OriginalFileName] IS NULL AND [ContentType] IS NULL AND [FileSizeBytes] IS NULL AND [IsImage] IS NULL) OR ([StoredFileName] IS NOT NULL AND [OriginalFileName] IS NOT NULL AND [ContentType] IS NOT NULL AND [FileSizeBytes] > 0 AND [FileSizeBytes] <= 10485760 AND [IsImage] IS NOT NULL));

        IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261225145830_AddMessageAttachments')
            INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
            VALUES (N'20261225145830_AddMessageAttachments', N'9.0.2');
    END;

    -- UpdateAttendanceAndPayrollWorkflow (#15 - 20261225161730_UpdateAttendanceAndPayrollWorkflow)
    IF @Before < 15
    BEGIN
        IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Payrolls', N'U') AND name = N'IX_Payrolls_Year_Month')
            DROP INDEX [IX_Payrolls_Year_Month] ON [dbo].[Payrolls];

        IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Payrolls', N'U') AND name = N'CK_Payrolls_Period')
            ALTER TABLE [dbo].[Payrolls] DROP CONSTRAINT [CK_Payrolls_Period];

        IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.PayrollItems', N'U') AND name = N'CK_PayrollItems_Rate')
            ALTER TABLE [dbo].[PayrollItems] DROP CONSTRAINT [CK_PayrollItems_Rate];

        IF COL_LENGTH(N'dbo.Payrolls', N'FromDate') IS NULL
            ALTER TABLE [dbo].[Payrolls] ADD [FromDate] date NOT NULL CONSTRAINT [DF_Payrolls_FromDate_Tmp] DEFAULT ('0001-01-01');

        IF COL_LENGTH(N'dbo.Payrolls', N'ToDate') IS NULL
            ALTER TABLE [dbo].[Payrolls] ADD [ToDate] date NOT NULL CONSTRAINT [DF_Payrolls_ToDate_Tmp] DEFAULT ('0001-01-01');

        EXEC sys.sp_executesql N'UPDATE [dbo].[Payrolls] SET [FromDate] = [PeriodStart], [ToDate] = DATEADD(day, -1, [PeriodEndExclusive]) WHERE [FromDate] = ''0001-01-01'';';

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Payrolls', N'U') AND name = N'IX_Payrolls_FromDate_ToDate_ConfirmedAtUtc')
            CREATE INDEX [IX_Payrolls_FromDate_ToDate_ConfirmedAtUtc]
                ON [dbo].[Payrolls] ([FromDate] DESC, [ToDate] DESC, [ConfirmedAtUtc] DESC);

        ALTER TABLE [dbo].[Payrolls] WITH CHECK
            ADD CONSTRAINT [CK_Payrolls_Period]
            CHECK ([Year] BETWEEN 2000 AND 2100 AND [Month] BETWEEN 1 AND 12 AND [FromDate] <= [ToDate] AND [PeriodEndExclusive] > [PeriodStart]);

        ALTER TABLE [dbo].[PayrollItems] WITH CHECK
            ADD CONSTRAINT [CK_PayrollItems_Rate]
            CHECK (([SalaryRateId] IS NULL AND [HourlyRateSnapshot] IS NULL AND [EffectiveYearSnapshot] IS NULL AND [EffectiveMonthSnapshot] IS NULL AND [TotalWorkingMinutes] = 0 AND CAST([TotalSalary] AS decimal(18,0)) = 0) OR ([SalaryRateId] IS NOT NULL AND [HourlyRateSnapshot] IS NOT NULL AND CAST([HourlyRateSnapshot] AS decimal(18,2)) > 0 AND [EffectiveYearSnapshot] IS NOT NULL AND [EffectiveYearSnapshot] BETWEEN 2000 AND 2100 AND [EffectiveMonthSnapshot] IS NOT NULL AND [EffectiveMonthSnapshot] BETWEEN 1 AND 12));

        IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Attendances', N'U') AND name = N'IX_Attendances_UserId_Open')
            DROP INDEX [IX_Attendances_UserId_Open] ON [dbo].[Attendances];

        IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Attendances', N'U') AND name = N'IX_Attendances_UserId_CheckedInAtUtc_Id')
            DROP INDEX [IX_Attendances_UserId_CheckedInAtUtc_Id] ON [dbo].[Attendances];

        IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Attendances', N'U') AND name = N'CK_Attendances_CheckedOutAt')
            ALTER TABLE [dbo].[Attendances] DROP CONSTRAINT [CK_Attendances_CheckedOutAt];

        IF EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Attendances', N'U') AND name = N'CK_Attendances_CheckOutState')
            ALTER TABLE [dbo].[Attendances] DROP CONSTRAINT [CK_Attendances_CheckOutState];

        ALTER TABLE [dbo].[Attendances] ALTER COLUMN [CheckedInAtUtc] datetime2(7) NULL;

        IF COL_LENGTH(N'dbo.Attendances', N'AdjustmentStatus') IS NULL
            ALTER TABLE [dbo].[Attendances] ADD [AdjustmentStatus] nvarchar(32) NOT NULL DEFAULT (N'None');

        IF COL_LENGTH(N'dbo.Attendances', N'IsPaidLeave') IS NULL
            ALTER TABLE [dbo].[Attendances] ADD [IsPaidLeave] bit NOT NULL DEFAULT (CAST(0 AS bit));

        IF COL_LENGTH(N'dbo.Attendances', N'AdjustmentReason') IS NULL
            ALTER TABLE [dbo].[Attendances] ADD [AdjustmentReason] nvarchar(1000) NULL;

        IF COL_LENGTH(N'dbo.Attendances', N'AdjustedByUserId') IS NULL
            ALTER TABLE [dbo].[Attendances] ADD [AdjustedByUserId] uniqueidentifier NULL;

        IF COL_LENGTH(N'dbo.Attendances', N'AdjustedAtUtc') IS NULL
            ALTER TABLE [dbo].[Attendances] ADD [AdjustedAtUtc] datetime2(7) NULL;

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Attendances', N'U') AND name = N'IX_Attendances_UserId_CheckedInAtUtc_Id')
            CREATE INDEX [IX_Attendances_UserId_CheckedInAtUtc_Id]
                ON [dbo].[Attendances] ([UserId], [CheckedInAtUtc] DESC, [Id] DESC);

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Attendances', N'U') AND name = N'IX_Attendances_UserId_Open')
            CREATE UNIQUE INDEX [IX_Attendances_UserId_Open]
                ON [dbo].[Attendances] ([UserId]) WHERE ([CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] IS NULL);

        IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Attendances', N'U') AND name = N'CK_Attendances_AdjustmentStatus')
            ALTER TABLE [dbo].[Attendances] WITH CHECK
                ADD CONSTRAINT [CK_Attendances_AdjustmentStatus]
                CHECK ([AdjustmentStatus] IN ('None', 'ManualAdjusted', 'ExcusedAbsence', 'UnexcusedAbsence', 'Cancelled'));

        ALTER TABLE [dbo].[Attendances] WITH CHECK
            ADD CONSTRAINT [CK_Attendances_CheckedOutAt]
            CHECK ([CheckedOutAtUtc] IS NULL OR ([CheckedInAtUtc] IS NOT NULL AND [CheckedOutAtUtc] >= [CheckedInAtUtc]));

        ALTER TABLE [dbo].[Attendances] WITH CHECK
            ADD CONSTRAINT [CK_Attendances_CheckOutState]
            CHECK (([CheckedOutAtUtc] IS NULL AND [ActualWorkingMinutes] IS NULL) OR ([CheckedOutAtUtc] IS NOT NULL AND [CheckedInAtUtc] IS NOT NULL AND [ActualWorkingMinutes] IS NOT NULL));

        IF OBJECT_ID(N'dbo.PayrollShiftEntries', N'U') IS NULL
        BEGIN
            CREATE TABLE [dbo].[PayrollShiftEntries] (
                [Id] uniqueidentifier NOT NULL,
                [PayrollId] uniqueidentifier NOT NULL,
                [PayrollItemId] uniqueidentifier NOT NULL,
                [UserId] uniqueidentifier NOT NULL,
                [OriginalShiftAssignmentId] uniqueidentifier NOT NULL,
                [AttendanceId] uniqueidentifier NULL,
                [WorkDate] date NOT NULL,
                [ValidWorkingMinutes] int NOT NULL,
                [RoundedHours] decimal(10,2) NOT NULL,
                [HourlyRate] decimal(18,2) NOT NULL,
                [Amount] decimal(18,0) NOT NULL,
                [AttendanceStatus] nvarchar(32) NOT NULL,
                CONSTRAINT [PK_PayrollShiftEntries] PRIMARY KEY ([Id]),
                CONSTRAINT [CK_PayrollShiftEntries_Values] CHECK ([ValidWorkingMinutes] >= 0 AND CAST([RoundedHours] AS decimal(10,2)) >= 0 AND CAST([HourlyRate] AS decimal(18,2)) >= 0 AND CAST([Amount] AS decimal(18,0)) >= 0),
                CONSTRAINT [FK_PayrollShiftEntries_PayrollItems_PayrollItemId] FOREIGN KEY ([PayrollItemId]) REFERENCES [dbo].[PayrollItems] ([Id]),
                CONSTRAINT [FK_PayrollShiftEntries_Payrolls_PayrollId] FOREIGN KEY ([PayrollId]) REFERENCES [dbo].[Payrolls] ([Id]),
                CONSTRAINT [FK_PayrollShiftEntries_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
            );
        END;

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.PayrollShiftEntries', N'U') AND name = N'IX_PayrollShiftEntries_OriginalShiftAssignmentId')
            CREATE UNIQUE INDEX [IX_PayrollShiftEntries_OriginalShiftAssignmentId]
                ON [dbo].[PayrollShiftEntries] ([OriginalShiftAssignmentId]);

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.PayrollShiftEntries', N'U') AND name = N'IX_PayrollShiftEntries_PayrollId_UserId')
            CREATE INDEX [IX_PayrollShiftEntries_PayrollId_UserId]
                ON [dbo].[PayrollShiftEntries] ([PayrollId], [UserId]);

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.PayrollShiftEntries', N'U') AND name = N'IX_PayrollShiftEntries_PayrollItemId')
            CREATE INDEX [IX_PayrollShiftEntries_PayrollItemId]
                ON [dbo].[PayrollShiftEntries] ([PayrollItemId]);

        IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.PayrollShiftEntries', N'U') AND name = N'IX_PayrollShiftEntries_UserId')
            CREATE INDEX [IX_PayrollShiftEntries_UserId]
                ON [dbo].[PayrollShiftEntries] ([UserId]);

        IF NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId = N'20261225161730_UpdateAttendanceAndPayrollWorkflow')
            INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
            VALUES (N'20261225161730_UpdateAttendanceAndPayrollWorkflow', N'9.0.2');
    END;

    IF (SELECT COUNT(*) FROM dbo.__EFMigrationsHistory)<>16
       OR EXISTS (SELECT Id FROM @TeamMigrations EXCEPT SELECT MigrationId FROM dbo.__EFMigrationsHistory WHERE ProductVersion=N'9.0.2')
       OR NOT EXISTS (SELECT 1 FROM dbo.__EFMigrationsHistory WHERE MigrationId=@InternalNewsMigration AND ProductVersion=N'9.0.2')
       OR EXISTS (SELECT 1 FROM @TeamTables WHERE OBJECT_ID(N'dbo.'+Name,N'U') IS NULL)
       OR OBJECT_ID(N'dbo.InternalPosts', N'U') IS NULL
       OR OBJECT_ID(N'dbo.InternalPostLikes', N'U') IS NULL
       OR OBJECT_ID(N'dbo.PayrollShiftEntries', N'U') IS NULL
       OR COL_LENGTH(N'dbo.Payrolls', N'FromDate') IS NULL
       OR COL_LENGTH(N'dbo.Payrolls', N'ToDate') IS NULL
       OR COL_LENGTH(N'dbo.Attendances', N'AdjustmentStatus') IS NULL
       OR COL_LENGTH(N'dbo.Attendances', N'IsPaidLeave') IS NULL
       OR COL_LENGTH(N'dbo.ShiftChangeRequests', N'RejectionReason') IS NULL
       OR COL_LENGTH(N'dbo.ShiftChangeRequests', N'ReviewedAtUtc') IS NULL
       OR COL_LENGTH(N'dbo.ShiftChangeRequests', N'ReviewedByUserId') IS NULL
       OR COL_LENGTH(N'dbo.Messages', N'OriginalFileName') IS NULL
       OR COL_LENGTH(N'dbo.Messages', N'StoredFileName') IS NULL
       OR COL_LENGTH(N'dbo.Messages', N'ContentType') IS NULL
       OR COL_LENGTH(N'dbo.Messages', N'FileSizeBytes') IS NULL
       OR COL_LENGTH(N'dbo.Messages', N'IsImage') IS NULL
       OR NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.Messages', N'U') AND name = N'CK_Messages_Attachment_Integrity' AND is_disabled = 0 AND is_not_trusted = 0)
       OR EXISTS (SELECT 1 FROM sys.foreign_keys WHERE is_disabled=1 OR is_not_trusted=1)
       OR EXISTS (SELECT 1 FROM sys.check_constraints WHERE is_disabled=1 OR is_not_trusted=1)
        THROW 51729,N'Hậu kiểm migration history, schema hoặc constraint thất bại.',1;

    COMMIT TRANSACTION;
    SELECT DB_NAME() AS DatabaseName, @BeforeTotal AS MigrationsBefore, 16 AS MigrationsAfter;
END TRY
BEGIN CATCH
    IF XACT_STATE()<>0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
