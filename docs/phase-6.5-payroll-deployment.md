# Phase 6.5 — Main Database Deployment & Payroll Acceptance

## A. Executive Summary — PASS triển khai, nghiệm thu ứng dụng đang chờ

Ba migration mục tiêu đã được triển khai trên Development sau Full Backup và xác minh. Main có đủ 10 migration. Các service đọc của Payroll đã chạy trên SQL Server thật. Confirm tháng 11/2026 bị chặn bởi dữ liệu nghiệp vụ.

## B. Root Cause of Payroll UI Error — PASS

Backend cấu hình Integrated Security vào `LAPTOP-UI1V2NBG / HRShiftManagementDb`. Trước triển khai, truy vấn chỉ đọc `SELECT TOP (0) Id FROM dbo.Payrolls` trả SQL error 208. Audit xác nhận cả `Payrolls` và `EmployeeSalaryRates` đều thiếu. Windows Application Log có 34 sự kiện từ .NET Runtime khớp mẫu lỗi thiếu một trong hai bảng trong khoảng 12 giờ được đọc. GET Preview khách chưa đăng nhập trả 401, nên mã này chỉ xác minh endpoint được bảo vệ. Thông báo chung trong Angular giữ nguyên.

## C. Main Database Baseline — PASS

SQL Server 2022 `16.0.1000.6`. Main ONLINE, READ_WRITE, MULTI_USER, compatibility level 160. Trước cập nhật có bảy migration phiên bản 9.0.2. Audit lưu thông tin cột, defaults, PK, FK, CHECK và indexes. DBCC CHECKCONSTRAINTS trước triển khai không báo vi phạm. Cửa sổ bảo trì được xác nhận, listener 7075 và các phiên ứng dụng/job ghi đã dừng trước backup.

## D. AddLeaveRequestReview Reconciliation — PASS

Migration chỉ thêm `RejectionReason nvarchar(1000) NULL`, `ReviewedAtUtc datetime2(7) NULL` và `ReviewedByUserId uniqueidentifier NULL`. Cả ba cột hiện có khớp định nghĩa và không có FK, index hoặc CHECK phát sinh từ migration. Main chỉ thêm dòng history #8. Fingerprint của LeaveRequests giữ nguyên.

## E. Salary Rate API Review — PASS

History chiếu `isUsedInConfirmedPayroll` từ quan hệ `PayrollItems.SalaryRateId`. Angular hiện trạng thái đã dùng và khóa nút sửa theo response. Backend vẫn từ chối PUT với HTTP 409. Giới hạn 0,01–100.000.000 VND/giờ có sẵn ở Angular và DTO tiếp tục áp dụng. Domain từ chối số tiền cần hơn hai chữ số thập phân để tránh lưu số đã làm tròn ngoài ý định. Kiểu SQL giữ nguyên decimal(18,2).

## F. Full Backup and Verification — PASS

Thư mục mặc định `C:\Program Files\Microsoft SQL Server\MSSQL16.MSSQLSERVER\MSSQL\Backup`.

Tệp mới `HRShiftManagementDb_Phase65_20261215_080507_7f30769b921149f6b5ac00aad0544f2e.bak`. HEADERONLY ghi thời điểm bắt đầu và kết thúc 08:05:07 ngày 15/12/2026, DatabaseName đúng, BackupType 1, Position 1, IsCopyOnly 1, HasBackupChecksums 1 và IsDamaged 0. RESTORE VERIFYONLY WITH CHECKSUM hoàn tất.

## G. AddEmployeeSalaryRates Deployment — PASS

Đã áp dụng #9. Bảng có PK, FK Users NO ACTION, HourlyRate decimal(18,2), EffectiveYear/Month, ba CHECK và unique index theo UserId, EffectiveYear, EffectiveMonth. Bảng rỗng sau triển khai.

## H. AddPayrollManagement Deployment — PASS

Đã áp dụng #10. Payrolls và PayrollItems có snapshot mã, tên, mức lương nullable, tổng tiền decimal(18,0), PreviewHash, CalculationVersion và EvidenceJson. Unique index chống trùng kỳ và trùng nhân viên trong kỳ đều hiện diện. Hai bảng rỗng sau triển khai.

## I. Migration History Verification — PASS

Đã đối chiếu 10 ID theo thứ tự và ProductVersion 9.0.2, gồm ba ID cuối `20261206032034_AddLeaveRequestReview`, `20261214025313_AddEmployeeSalaryRates` và `20261215001219_AddPayrollManagement`. Kết quả EF Core 9.0.2 không có pending model changes. Cảnh báo design-time 10631 của LeaveRequestConfiguration có sẵn vẫn xuất hiện.

## J. Database Schema Verification — PASS

Các script kiểm tra metadata trước commit. Hậu kiểm có **15 FK** và **22 CHECK** đều enabled, trusted. DBCC CHECKCONSTRAINTS không trả vi phạm. Metadata bảng nền trước và sau khớp toàn bộ.

## K. Data Preservation — PASS

Số hàng và SHA-256 của nội dung từng bảng nền, thứ tự theo Id, khớp trước-sau. Bảng trống giữ nguyên 0 hàng. Số dòng được kiểm tra gồm Users 10, EmployeeProfiles 0, RefreshTokens 160, Shifts 2, ShiftAssignments 5, Attendances 2, LeaveRequests 1, ShiftChangeRequests 1 và Notifications 8. Fingerprint tính trong SQL Server, không xuất bản ghi nghiệp vụ.

## L. Idempotency Verification — PASS

Chạy lại AddPayrollManagement.sql trên đúng baseline #10 trả AlreadyApplied 1. Script xác minh metadata và kết thúc theo nhánh no-op. Các script #8 và #9 có phạm vi áp dụng riêng nên không chạy lại trên baseline #10.

## M. Live Manager API Results — SERVICE PASS, HTTP chờ xác minh

Gọi service đọc đúng của ba endpoint với provider SQL Server, cấu hình đích Main và interceptor chặn SaveChanges.

| Đường đọc | Kết quả SQL Server |
|---|---|
| Salary rates current/history | 3 Employee, 0 đơn giá, cả 3 history đọc được |
| Payroll Preview tháng 11/2026 | 3 Employee, 0 phút, CanConfirm false |
| Payroll history | 0 kết quả |

HTTP với JWT Manager chờ lần kiểm tra sau khi Backend khởi động lại.

## N. Payroll UI Verification — NOT EXECUTED

Đã yêu cầu người dùng khởi động lại Backend, đăng nhập Manager và kiểm tra cả ba tab. Giao diện chạy trên Development thật chưa có bằng chứng trong lần audit này.

## O. Payroll Confirmation Status — BLOCKED BY BUSINESS DATA

Preview tháng 11/2026 trả MissingEmployeeProfile và MissingEmployeeCode. Ba tài khoản Employee chưa có hồ sơ liên kết. Chưa có dữ liệu đơn giá và chưa có kỳ lương đã xác nhận. Không có thao tác Confirm hay tạo dữ liệu Payroll trong đợt triển khai.

## P. Automated Test Results — PASS

Baseline thực tế 392 xUnit và 161 Vitest. Sau cập nhật **394/394 xUnit**, **162/162 Vitest**, tổng **556/556**. Hai API tests xác minh projection đã sử dụng và validation decimal. Một Vitest xác minh nhãn và khóa nút sửa. Release build 0 warning, 0 error. Angular production build PASS, initial 303,30 kB; chỉ còn cảnh báo budget sẵn tại users.scss và manager-leave-requests.scss.

## Q. Eight Acceptance Criteria Traceability

| Tiêu chí | Kết quả xác minh |
|---|---|
| Calculate 1. Tổng hợp giờ chấm công | PASS offline. Service SQL Server trả 0 phút cho kỳ được kiểm tra |
| Calculate 2. Tính theo đơn giá | PASS offline. Dữ liệu đơn giá Main còn trống |
| Calculate 3. Xem kết quả từng nhân viên | PASS offline và mock. Service thật trả ba Employee |
| Calculate 4. Cảnh báo dữ liệu thiếu | PASS ở service SQL Server. Hiển thị UI live chờ kiểm tra |
| Create 1. Xem bảng lương theo kỳ | PASS ở service SQL Server và UI mock |
| Create 2. Mã, họ tên, giờ, mức và tiền | PASS offline. Main thiếu hồ sơ và mã |
| Create 3. Kiểm tra trước Confirm | PASS offline. CanConfirm false trên Main |
| Create 4. Lưu và đọc snapshot | PASS offline. Confirm live BLOCKED BY BUSINESS DATA |

## R. Files Created/Modified

Tạo `database/Scripts/AddLeaveRequestReview.sql` và báo cáo này. Sửa `AddEmployeeSalaryRates.sql` để kiểm tra baseline, schema, khóa và no-op. Cập nhật `database/updateSQL.txt`, `EmployeeSalaryRate.cs`, `SalaryRateService.cs`, `salary-rates.html` và tests trong `SalaryRatesApiTests.cs`, `payroll.spec.ts`.

## S. Team SQL Documentation — PASS

Hướng dẫn baseline từ #3 đến #10, kịch bản cột review thêm thủ công, xác minh đích, backup, prerequisites và không chạy trùng SQL với EF update. Repository không có `UpdateTeamDatabase.sql`. ScriptDom TSql160 kiểm tra cả ba script, 0 lỗi cú pháp. DDL khớp output EF. Ba script không dùng dynamic EXEC. Query fingerprint động dùng tên bảng trong danh sách cố định và đã kiểm tra cú pháp.

## T. Git and Database Safety — PASS

Nhánh Manh HEAD 085b9ae, staging trống, git diff --check đạt. Không tạo SQL Server database mới, không restore, không ghi dữ liệu nghiệp vụ và không chiếm cổng 7075/4200. SQL Main chỉ ghi schema/history trong ba migration đã phê duyệt.

## U. Remaining Risks — DEFERRED

SQL Server concurrency stress, deadlock, fault injection và kiểm thử phá hủy được hoãn. Main cần dữ liệu hồ sơ, đơn giá và kỳ hợp lệ theo quy trình nghiệp vụ trước khi nghiệm thu Confirm thật.

## V. Final Payroll Acceptance

Triển khai SQL Main **PASS**. Nghiệm thu UI và HTTP Manager trên Development đang chờ bằng chứng. Confirm thật **BLOCKED BY BUSINESS DATA**.
