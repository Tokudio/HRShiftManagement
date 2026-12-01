-- Bản dự thảo Phase 1.2. Chỉ chạy thủ công sau khi chủ dự án duyệt và backup đã được xác minh.
-- Đích: HRShiftManagementDb trên instance Development đã audit. Xem database/updateSQL.txt.
-- Chạy toàn bộ file trong query mới. Mỗi thành viên phải audit và duyệt lại đích riêng.
DECLARE @ExpectedServer sysname = NULL; -- Điền ServerName đã audit trong cửa sổ query.
DECLARE @ExpectedDatabase sysname = N'HRShiftManagementDb';

IF @@TRANCOUNT <> 0
BEGIN
    RAISERROR(N'Hãy dùng cửa sổ query mới không có transaction đang chạy.', 16, 1);
    RETURN;
END;

IF NULLIF(LTRIM(RTRIM(@ExpectedServer)), N'') IS NULL
    THROW 51100, N'Chưa điền @ExpectedServer. Hãy xác minh instance trong SSMS.', 1;

IF ISNULL(CONVERT(sysname, SERVERPROPERTY('ServerName')), N'') COLLATE Latin1_General_100_BIN2
        <> @ExpectedServer COLLATE Latin1_General_100_BIN2
    OR DB_NAME() COLLATE Latin1_General_100_BIN2 <> @ExpectedDatabase COLLATE Latin1_General_100_BIN2
    THROW 51100, N'Sai SQL Server instance hoặc database. Dừng và xác minh kết nối trong SSMS.', 1;

IF ISNULL(HAS_PERMS_BY_NAME(DB_NAME(), N'DATABASE', N'VIEW DEFINITION'), 0) <> 1
    THROW 51101, N'Cần quyền VIEW DEFINITION trên database để đối chiếu đầy đủ metadata.', 1;

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
SET IMPLICIT_TRANSACTIONS OFF;

BEGIN TRY
    BEGIN TRANSACTION;

    -- Dùng cùng khóa với AddNotifications để tuần tự hóa hai script Phase 1.
    DECLARE @LockResult int;
    EXEC @LockResult = sys.sp_getapplock
        @Resource = N'HRShiftManagement:AddNotifications',
        @LockMode = N'Exclusive',
        @LockOwner = N'Transaction',
        @LockTimeout = 10000;
    IF @LockResult < 0
        THROW 51102, N'Không lấy được khóa Phase 1. Hãy kiểm tra phiên SQL đang chạy.', 1;

    DECLARE @Message nvarchar(2048);
    DECLARE @DatabaseCollation sysname = CONVERT(sysname, DATABASEPROPERTYEX(DB_NAME(), 'Collation'));
    DECLARE @Tables TABLE (TableName sysname PRIMARY KEY, ObjectId int NULL);
    INSERT INTO @Tables (TableName, ObjectId)
    SELECT name, OBJECT_ID(N'dbo.' + name, N'U')
    FROM (VALUES
        (N'__EFMigrationsHistory'), (N'Users'), (N'RefreshTokens'),
        (N'Shifts'), (N'ShiftAssignments'), (N'EmployeeProfiles')
    ) AS expected(name);

    SELECT TOP (1) @Message = CONCAT(N'Thiếu dbo.', TableName, N' trong baseline trước AddNotifications.')
    FROM @Tables WHERE ObjectId IS NULL ORDER BY TableName;
    IF @Message IS NOT NULL
        THROW 51103, @Message, 1;

    IF EXISTS (
        SELECT 1 FROM sys.tables AS t
        LEFT JOIN @Tables AS e ON e.ObjectId = t.object_id
        WHERE e.ObjectId IS NULL OR t.temporal_type <> 0 OR t.is_memory_optimized = 1
            OR t.is_filetable = 1 OR t.is_node = 1 OR t.is_edge = 1
    ) OR EXISTS (
        SELECT 1 FROM sys.triggers AS tr
        WHERE tr.is_disabled = 0 AND (tr.parent_class = 0 OR tr.parent_id IN (SELECT ObjectId FROM @Tables))
    )
        THROW 51104, N'Có bảng hoặc trigger ngoài baseline đã audit. Cần review riêng.', 1;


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
        (N'EmployeeProfiles', N'Status', N'nvarchar', 60, 0, 0);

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
        OR c.is_rowguidcol = 1 OR c.is_sparse = 1 OR c.is_hidden = 1 OR c.is_filestream = 1
        OR c.is_masked = 1 OR c.encryption_type IS NOT NULL OR c.rule_object_id <> 0
        OR (e.TypeName = N'nvarchar' AND COALESCE(c.collation_name, N'') <> @DatabaseCollation)
        OR (e.ColumnName = N'IsRevoked' AND defaults.Expression NOT IN (N'0', N'convertbit,0', N'cast0asbit'))
        OR (e.ColumnName <> N'IsRevoked' AND c.default_object_id <> 0)
    ORDER BY e.TableName, e.ColumnName;
    IF @Message IS NOT NULL
        THROW 51105, @Message, 1;

    SELECT TOP (1) @Message = CONCAT(N'Cột ngoài thiết kế tại dbo.', t.TableName, N'.', c.name, N'.')
    FROM @Tables AS t
    JOIN sys.columns AS c ON c.object_id = t.ObjectId
    WHERE NOT EXISTS (SELECT 1 FROM @Columns AS e WHERE e.TableName = t.TableName AND e.ColumnName = c.name)
    ORDER BY t.TableName, c.column_id;
    IF @Message IS NOT NULL
        THROW 51106, @Message, 1;


    -- Chỉ chấp nhận hai tên cũ đã audit hoặc tên chính thức trong EF Core.
    DECLARE @ProfileId int = (SELECT ObjectId FROM @Tables WHERE TableName = N'EmployeeProfiles');
    DECLARE @LegacyPk sysname = N'PK__Employee__3214EC070153972C';
    DECLARE @CanonicalPk sysname = N'PK_EmployeeProfiles';
    DECLARE @LegacyFk sysname = N'FK_EmployeeProfiles_Users';
    DECLARE @CanonicalFk sysname = N'FK_EmployeeProfiles_Users_UserId';
    DECLARE @ProfilePkId int, @ProfilePkIndexId int, @ProfileFkId int;
    DECLARE @ProfilePkName sysname, @ProfileFkName sysname;
    SELECT @ProfilePkId = object_id, @ProfilePkName = name, @ProfilePkIndexId = unique_index_id
    FROM sys.key_constraints WHERE parent_object_id = @ProfileId AND type = N'PK';
    SELECT @ProfileFkId = object_id, @ProfileFkName = name
    FROM sys.foreign_keys WHERE parent_object_id = @ProfileId AND name IN (@LegacyFk, @CanonicalFk);
    IF @ProfilePkId IS NULL OR @ProfilePkName COLLATE Latin1_General_100_BIN2 NOT IN (@LegacyPk, @CanonicalPk)
        OR @ProfileFkId IS NULL OR @ProfileFkName COLLATE Latin1_General_100_BIN2 NOT IN (@LegacyFk, @CanonicalFk)
        THROW 51107, N'Tên PK hoặc FK của EmployeeProfiles nằm ngoài trạng thái đã audit.', 1;

    -- Kiểm tra cả namespace của constraint và namespace index trên EmployeeProfiles.
    IF EXISTS (
        SELECT 1 FROM sys.objects WHERE schema_id = SCHEMA_ID(N'dbo')
            AND ((name = @CanonicalPk AND object_id <> @ProfilePkId)
              OR (name = @CanonicalFk AND object_id <> @ProfileFkId))
    ) OR EXISTS (
        SELECT 1 FROM sys.indexes WHERE object_id = @ProfileId
            AND name = @CanonicalPk AND index_id <> @ProfilePkIndexId
    )
        THROW 51108, N'Tên đích PK hoặc FK đã được một đối tượng khác sử dụng.', 1;


    DECLARE @Indexes TABLE (
        TableName sysname NOT NULL, IndexName sysname PRIMARY KEY, IsPrimaryKey bit NOT NULL,
        IsUnique bit NOT NULL, FilterExpression nvarchar(100) NOT NULL
    );
    INSERT INTO @Indexes
    SELECT TableName,
        CASE WHEN TableName = N'EmployeeProfiles' THEN @ProfilePkName ELSE CONCAT(N'PK_', TableName) END,
        1, 1, N''
    FROM @Tables;
    INSERT INTO @Indexes VALUES
        (N'Users', N'IX_Users_Email', 0, 1, N''),
        (N'RefreshTokens', N'IX_RefreshTokens_TokenHash', 0, 1, N''),
        (N'RefreshTokens', N'IX_RefreshTokens_UserId', 0, 0, N''),
        (N'Shifts', N'IX_Shifts_Name', 0, 1, N''),
        (N'ShiftAssignments', N'IX_ShiftAssignments_EmployeeId', 0, 0, N''),
        (N'ShiftAssignments', N'IX_ShiftAssignments_ShiftId_WorkDate', 0, 0, N''),
        (N'EmployeeProfiles', N'IX_EmployeeProfiles_EmployeeCode', 0, 1, N''),
        (N'EmployeeProfiles', N'IX_EmployeeProfiles_UserId', 0, 1, N'UserIdISNOTNULL');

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
        (N'IX_EmployeeProfiles_UserId', 1, N'UserId', 0);

    SELECT TOP (1) @Message = CONCAT(N'PK hoặc index thiếu hay khác thiết kế tại dbo.',
        e.TableName, N'.', e.IndexName, N'.')
    FROM @Indexes AS e
    JOIN @Tables AS t ON t.TableName = e.TableName AND t.ObjectId IS NOT NULL
    LEFT JOIN sys.indexes AS i ON i.object_id = t.ObjectId AND i.name = e.IndexName
    LEFT JOIN sys.filegroups AS fg ON fg.data_space_id = i.data_space_id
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
    WHERE i.index_id IS NULL OR fg.data_space_id IS NULL OR i.is_primary_key <> e.IsPrimaryKey OR i.is_unique <> e.IsUnique
        OR i.type <> CASE WHEN e.IsPrimaryKey = 1 THEN 1 ELSE 2 END
        OR i.is_disabled = 1 OR i.is_hypothetical = 1 OR i.ignore_dup_key = 1
        OR (e.IsPrimaryKey = 1 AND NOT EXISTS (
            SELECT 1 FROM sys.key_constraints AS pk WHERE pk.parent_object_id = t.ObjectId
                AND pk.type = N'PK' AND pk.name = e.IndexName AND pk.unique_index_id = i.index_id
        ))
        OR i.is_unique_constraint = 1 OR i.has_filter <> CASE WHEN e.FilterExpression = N'' THEN 0 ELSE 1 END
        OR UPPER(filter.Expression) <> UPPER(e.FilterExpression)
        OR indexKeys.TotalKeys <> indexKeys.MatchingKeys
        OR indexKeys.MatchingKeys <> (SELECT COUNT(*) FROM @IndexKeys AS k WHERE k.IndexName = e.IndexName)
    ORDER BY e.TableName, e.IndexName;
    IF @Message IS NOT NULL
        THROW 51109, @Message, 1;

    DECLARE @ForeignKeys TABLE (
        TableName sysname, ForeignKeyName sysname, ColumnName sysname, TargetTable sysname, DeleteAction tinyint
    );
    INSERT INTO @ForeignKeys VALUES
        (N'RefreshTokens', N'FK_RefreshTokens_Users_UserId', N'UserId', N'Users', 1),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Shifts_ShiftId', N'ShiftId', N'Shifts', 0),
        (N'ShiftAssignments', N'FK_ShiftAssignments_Users_EmployeeId', N'EmployeeId', N'Users', 0),
        (N'EmployeeProfiles', @ProfileFkName, N'UserId', N'Users', 0);

    SELECT TOP (1) @Message = CONCAT(N'FK thiếu hay khác thiết kế tại dbo.', e.TableName, N'.', e.ForeignKeyName, N'.')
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
            WHERE fc.constraint_object_id = f.object_id AND fc.constraint_column_id = 1 AND source.name = e.ColumnName AND referenced.name = N'Id'
        )
    ORDER BY e.TableName, e.ForeignKeyName;
    IF @Message IS NOT NULL
        THROW 51110, @Message, 1;


    -- Các bảng nền chỉ có các PK, FK, CHECK và index đã khai báo trong migration.
    IF EXISTS (
        SELECT 1 FROM @Tables AS t
        WHERE (SELECT COUNT(*) FROM sys.indexes WHERE object_id = t.ObjectId AND index_id > 0)
                  <> (SELECT COUNT(*) FROM @Indexes WHERE TableName = t.TableName)
            OR (SELECT COUNT(*) FROM sys.foreign_keys WHERE parent_object_id = t.ObjectId)
                  <> (SELECT COUNT(*) FROM @ForeignKeys WHERE TableName = t.TableName)
            OR (SELECT COUNT(*) FROM sys.check_constraints WHERE parent_object_id = t.ObjectId)
                  <> CASE WHEN t.TableName = N'Shifts' THEN 2 ELSE 0 END
    )
        THROW 51111, N'Có FK, CHECK constraint hoặc index ngoài baseline đã audit.', 1;

    -- Hai biểu thức CHECK chuẩn hóa được đối chiếu trực tiếp với metadata SQL Server đã audit.
    IF EXISTS (
        SELECT 1
        FROM (VALUES
            (N'CK_Shifts_Employees', N'([MinEmployees]>=(1)AND[MaxEmployees]>=[MinEmployees])'),
            (N'CK_Shifts_Time', N'([StartTime]<>[EndTime])')
        ) AS e(ConstraintName, Definition)
        LEFT JOIN sys.check_constraints AS c ON c.parent_object_id = OBJECT_ID(N'dbo.Shifts', N'U')
            AND c.name = e.ConstraintName
        WHERE c.object_id IS NULL OR c.is_disabled <> 0 OR c.is_not_trusted <> 0 OR c.is_not_for_replication <> 0
            OR REPLACE(c.definition, N' ', N'') COLLATE Latin1_General_100_BIN2
                <> e.Definition COLLATE Latin1_General_100_BIN2
    )
        THROW 51112, N'CHECK constraint của Shifts thiếu, bị vô hiệu hoặc khác thiết kế.', 1;

    -- ProductVersion lấy từ Designer.cs của ba migration nền.
    DECLARE @InitialId nvarchar(150) = N'20261102064120_InitialAuthentication';
    DECLARE @ShiftId nvarchar(150) = N'20261107083846_AddShiftManagement';
    DECLARE @EmployeeId nvarchar(150) = N'20261117041914_AddEmployeeProfiles';
    DECLARE @Version nvarchar(32) = N'9.0.2';
    DECLARE @History TABLE (MigrationId nvarchar(150) NOT NULL, ProductVersion nvarchar(32) NOT NULL);
    INSERT INTO @History
        EXEC sys.sp_executesql N'SELECT MigrationId, ProductVersion FROM dbo.__EFMigrationsHistory;';

    DECLARE @HasShift bit = CASE WHEN EXISTS (SELECT 1 FROM @History WHERE MigrationId = @ShiftId) THEN 1 ELSE 0 END;
    DECLARE @HasEmployee bit = CASE WHEN EXISTS (SELECT 1 FROM @History WHERE MigrationId = @EmployeeId) THEN 1 ELSE 0 END;
    IF NOT EXISTS (SELECT 1 FROM @History WHERE MigrationId = @InitialId)
        OR EXISTS (SELECT 1 FROM @History
            WHERE MigrationId COLLATE Latin1_General_100_BIN2 NOT IN (@InitialId, @ShiftId, @EmployeeId)
                OR ProductVersion COLLATE Latin1_General_100_BIN2 <> @Version)
        OR (@HasEmployee = 1 AND @HasShift = 0)
        OR (@HasEmployee = 1 AND (@ProfilePkName <> @CanonicalPk OR @ProfileFkName <> @CanonicalFk))
        THROW 51113, N'Lịch sử migration hoặc tên ràng buộc không ở trạng thái baseline đã duyệt.', 1;

    IF (@ProfilePkName = @LegacyPk OR @ProfileFkName = @LegacyFk)
        AND EXISTS (SELECT 1 FROM sys.sql_modules WHERE definition IS NULL
            OR CHARINDEX(@LegacyPk, definition) > 0
            OR CHARINDEX(@LegacyFk, REPLACE(definition, @CanonicalFk, N'')) > 0)
        THROW 51114, N'Có SQL module phụ thuộc tên cũ hoặc không đọc được định nghĩa. Cần review riêng.', 1;

    -- Kiểm tra từng quan hệ trên dữ liệu; UserId NULL của EmployeeProfiles được phép.
    DECLARE @DataIssue bit;
    EXEC sys.sp_executesql N'
        SELECT @Issue = CASE WHEN EXISTS (
            SELECT 1 FROM dbo.RefreshTokens AS d WHERE NOT EXISTS (SELECT 1 FROM dbo.Users AS p WHERE p.Id = d.UserId)
        ) OR EXISTS (
            SELECT 1 FROM dbo.ShiftAssignments AS d
            WHERE NOT EXISTS (SELECT 1 FROM dbo.Users AS p WHERE p.Id = d.EmployeeId)
                OR NOT EXISTS (SELECT 1 FROM dbo.Shifts AS p WHERE p.Id = d.ShiftId)
        ) OR EXISTS (
            SELECT 1 FROM dbo.EmployeeProfiles AS d
            WHERE d.UserId IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.Users AS p WHERE p.Id = d.UserId)
        ) OR EXISTS (
            SELECT 1 FROM dbo.Shifts WHERE MinEmployees < 1 OR MaxEmployees < MinEmployees OR StartTime = EndTime
        ) THEN 1 ELSE 0 END;',
        N'@Issue bit OUTPUT', @Issue = @DataIssue OUTPUT;
    IF ISNULL(@DataIssue, 1) = 1
        THROW 51115, N'Phát hiện dữ liệu vi phạm FK hoặc CHECK của Shifts. Dừng và báo nhóm.', 1;

    -- SQL Server đổi tên cả index gắn với PK. Giữ lại ID đối tượng để kiểm tra sau đổi tên.
    DECLARE @RenameResult int;
    DECLARE @QualifiedName nvarchar(517);
    IF @ProfilePkName = @LegacyPk
    BEGIN
        SET @QualifiedName = N'dbo.' + QUOTENAME(@LegacyPk);
        EXEC @RenameResult = sys.sp_rename @objname = @QualifiedName, @newname = @CanonicalPk, @objtype = N'OBJECT';
        IF ISNULL(@RenameResult, -1) <> 0
            THROW 51116, N'Không đổi được tên PK của EmployeeProfiles.', 1;
    END;
    IF @ProfileFkName = @LegacyFk
    BEGIN
        SET @QualifiedName = N'dbo.' + QUOTENAME(@LegacyFk);
        EXEC @RenameResult = sys.sp_rename @objname = @QualifiedName, @newname = @CanonicalFk, @objtype = N'OBJECT';
        IF ISNULL(@RenameResult, -1) <> 0
            THROW 51117, N'Không đổi được tên FK của EmployeeProfiles.', 1;
    END;

    IF NOT EXISTS (
        SELECT 1 FROM sys.key_constraints AS pk
        JOIN sys.indexes AS i ON i.object_id = pk.parent_object_id AND i.index_id = pk.unique_index_id
        WHERE pk.object_id = @ProfilePkId AND pk.parent_object_id = @ProfileId AND pk.type = N'PK'
            AND pk.name = @CanonicalPk AND i.name = @CanonicalPk AND i.index_id = @ProfilePkIndexId
            AND i.is_unique = 1 AND i.type = 1 AND i.is_disabled = 0
    ) OR NOT EXISTS (
        SELECT 1 FROM sys.foreign_keys WHERE object_id = @ProfileFkId AND parent_object_id = @ProfileId
            AND name = @CanonicalFk AND is_disabled = 0 AND is_not_trusted = 0
            AND referenced_object_id = OBJECT_ID(N'dbo.Users', N'U')
            AND delete_referential_action = 0 AND update_referential_action = 0
    )
        THROW 51118, N'Kiểm tra PK hoặc FK sau đổi tên không đạt.', 1;

    -- Chỉ bổ sung hai dòng thiếu. Kiểm chứng đủ ba dòng đúng ID và phiên bản trước commit.
    DECLARE @HistoryVerified bit;
    DECLARE @ShouldInsert bit = CASE WHEN @HasEmployee = 0 THEN 1 ELSE 0 END;
    EXEC sys.sp_executesql N'
        IF @ShouldInsert = 1
        BEGIN
            INSERT INTO dbo.__EFMigrationsHistory (MigrationId, ProductVersion)
            SELECT missing.MigrationId, @Version FROM (VALUES (@ShiftId), (@EmployeeId)) AS missing(MigrationId)
            WHERE NOT EXISTS (
                SELECT 1 FROM dbo.__EFMigrationsHistory AS existing WHERE existing.MigrationId = missing.MigrationId
            );
        END;
        SELECT @Verified = CASE WHEN COUNT_BIG(*) = 3
            AND COUNT_BIG(CASE WHEN MigrationId COLLATE Latin1_General_100_BIN2 IN (@InitialId, @ShiftId, @EmployeeId)
                AND ProductVersion COLLATE Latin1_General_100_BIN2 = @Version THEN 1 END) = 3
            THEN 1 ELSE 0 END FROM dbo.__EFMigrationsHistory;',
        N'@InitialId nvarchar(150), @ShiftId nvarchar(150), @EmployeeId nvarchar(150),
          @Version nvarchar(32), @ShouldInsert bit, @Verified bit OUTPUT',
        @InitialId = @InitialId, @ShiftId = @ShiftId, @EmployeeId = @EmployeeId,
        @Version = @Version, @ShouldInsert = @ShouldInsert, @Verified = @HistoryVerified OUTPUT;

    IF ISNULL(@HistoryVerified, 0) <> 1
        THROW 51119, N'Kiểm tra lịch sử ba migration nền trước commit không đạt.', 1;

    COMMIT TRANSACTION;

    SELECT CONVERT(sysname, SERVERPROPERTY('ServerName')) AS ServerName, DB_NAME() AS DatabaseName,
        @CanonicalPk AS EmployeeProfilesPrimaryKey, @CanonicalFk AS EmployeeProfilesForeignKey,
        CASE WHEN @HasEmployee = 1 THEN N'Baseline đã khớp, không có thay đổi.'
             ELSE N'Đã đối chiếu và đồng bộ lịch sử baseline.' END AS Result;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0
        ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
