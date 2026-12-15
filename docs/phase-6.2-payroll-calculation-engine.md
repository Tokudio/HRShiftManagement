# Phase 6.2 — Payroll Calculation Engine & Preview Hash

## A. Executive Summary

Backend cung cấp Payroll Preview theo tháng cho Manager, với số phút hợp lệ, đơn giá hiệu lực, số tiền tạm tính, cảnh báo và PreviewHash. Kết quả có thể chứa cả phần tính được và phần cần rà soát.

## B. Current Source Review

`AttendanceService` ghi `ActualWorkingMinutes` bằng chênh lệch UTC lấy phần nguyên theo phút và chấp nhận 0 phút nếu Check-in và Check-out cùng thời điểm. `Attendance` giữ `WorkDate`, mã phân công gốc và snapshot giờ ca sau khi phân công bị gỡ. `ManagerAttendanceService` xác định MissingCheckIn sau giờ kết thúc ca. `ManagerLeaveRequestService` dùng giao khoảng thời gian UTC và có thể gỡ phân công giao với phép đã duyệt. JWT xác minh role và tài khoản đang hoạt động từ database. Các truy vấn Manager hiện chọn phạm vi nhân viên theo `UserRole.Employee`.

## C. Phase 6.1 Dependencies

`EmployeeSalaryRate.HourlyRate` là đơn giá VND/giờ, dùng decimal. Unique index theo `UserId, EffectiveYear, EffectiveMonth` đảm bảo mỗi kỳ hiệu lực chỉ có một mức. Payroll dùng DbSet và các quy tắc kỳ của Phase 6.1. Salary Rate CRUD giữ nguyên.

## D. Phase 6.0 Business Rules & Pending Decisions

Không tìm thấy tài liệu Phase 6.0 trong repository hoặc tài liệu đính kèm có thể xác định là Phase 6.0. Các lựa chọn sau là **PROVISIONAL BUSINESS RULE** cho Preview.

- Làm tròn đến hai chữ số thập phân theo độ chính xác của đơn giá. Làm tròn nửa đơn vị ra xa 0.
- Phép được duyệt miễn cảnh báo vắng mặt khi phủ hết ca. Giá trị tiền nghỉ phép là 0 cho đến khi có chính sách paid leave.
- Với phép một phần, giữ phút đã lưu nếu khoảng làm việc tách biệt với phép. Nếu khoảng làm việc thực tế giao với phép, loại cả bản ghi khỏi phần tính tạm thời để rà soát, vì mô hình hiện tại không lưu phân đoạn công. Cả hai trường hợp đều có blocker.
- Với chồng lấn, loại toàn bộ các bản ghi liên quan khỏi phần tính được. Với ca chưa kết thúc và chưa có Check-in, chờ đến giờ kết thúc mới cảnh báo MissingCheckIn.

## E. Payroll Calculation Formula

`GrossSalary = TotalValidWorkingMinutes × HourlyRate / 60m` cho nhân viên có đơn giá áp dụng trong kỳ. Giờ hiển thị bằng số phút chia 60. Chi tiết ngày công nhận phần chênh lệch giữa hai tổng đã làm tròn liên tiếp để cộng khớp tổng theo nhân viên. Ví dụ 2 phút ở mức 1,50 VND/giờ cho tổng 0,05 VND. Bản ghi không định giá được trả `EstimatedAmount = null`, có blocker phù hợp và không đóng góp vào tổng tiền.

## F. Salary Rate Effective Logic

Tháng của WorkDate quyết định kỳ đơn giá. Query theo tập lấy mức mới nhất của từng nhân viên có kỳ hiệu lực không sau tháng yêu cầu. Mức kỳ trước được tiếp tục áp dụng khi chưa có mức mới. Mức tương lai bị loại. Sửa một mức cũ làm thay đổi Preview của kỳ tương ứng và PreviewHash. Phase này chưa lưu bảng lương lịch sử.

## G. Attendance Input

Chỉ dùng phút đã lưu. Checkout trước Check-in, phút âm hoặc phút vượt thời gian thực tế là dữ liệu không hợp lệ. Checkout thiếu hoặc thiếu phút đều tạo blocker. 0 phút có thể hợp lệ. Attendance giữ lịch sử ngay cả khi link sang ShiftAssignment đã thành null. Preview dùng OriginalShiftAssignmentId, WorkDate và thời gian snapshot trong trường hợp đó. Hai khoảng làm việc chạm mép không chồng lấn.

## H. Overnight Shift Handling

Kỳ là khoảng WorkDate bắt đầu từ ngày đầu tháng đến trước ngày đầu tháng kế tiếp tại `Asia/Ho_Chi_Minh`. Ca 31/12 sang 01/01 vẫn thuộc tháng 12. Service đọc bản ghi ngoài kỳ giao theo UTC để phát hiện chồng lấn, nhưng phút của chúng được tính trong kỳ của chính WorkDate.

## I. Approved Leave Handling

Chỉ lấy Approved. Nhiều khoảng nghỉ tiếp giáp hoặc giao nhau có thể phủ kín ca. Khi Leave Approval đã xóa phân công, Preview vẫn trả khoảng Approved Leave thuộc phạm vi kỳ hoặc ca liên quan. Một ca bị gỡ và không còn snapshot sẽ không thể được dựng lại từ dữ liệu hiện tại. Pending và Rejected không miễn MissingCheckIn. Lý do nghỉ và thông tin người duyệt không xuất hiện trong response.

## J. Locked Employee Handling

Nhân viên Locked vẫn xuất hiện cùng dữ liệu lịch sử hợp lệ. `LockedEmployee` là cảnh báo thông tin. Preview không sinh ngày công nếu thiếu Attendance.

## K. Warning & Blocker Policy

Blocker gồm `MissingCheckIn`, `MissingCheckOut`, `MissingWorkingMinutes`, `MissingSalaryRate`, `OverlappingAttendance`, `PartialLeaveRequiresReview`, `AttendanceDuringApprovedLeave` và `InvalidAttendanceDuration`. Mỗi warning có code, message, EmployeeId, WorkDate và RecordId khi có, danh sách ID liên quan và severity. `CanConfirm` chỉ mô tả rằng kết quả không có blocker theo chính sách Preview.

## L. Payroll DTOs

`PayrollPreviewResponse` trả kỳ, mốc đầu và cuối loại trừ, thời điểm tạo UTC, tổng số nhân viên, phút và tiền đã tính được, cờ blocker, hash và danh sách EmployeePayrollPreview. Mỗi Employee có trạng thái, effective rate, chi tiết ca, các khoảng phép đã duyệt và warnings. Chi tiết ca có timestamp UTC và phân biệt phút đã lưu, phút hợp lệ và số tiền ước tính.

## M. PayrollService Architecture

`PayrollService` đọc các tập dữ liệu bằng `AsNoTracking` trong một transaction Serializable, với số query cố định theo yêu cầu. Nó kết thúc transaction trước khi thực hiện tính toán và hash trong bộ nhớ. `PayrollCalculator` xử lý coverage, anomalies, rounding và canonical snapshot. Luồng Preview không gọi SaveChanges.

## N. Manager Authorization

`PayrollController` dùng JWT và role Manager. Phạm vi theo convention Phase 6.1 gồm người dùng có role Employee, bao gồm Locked. Model hiện tại chưa có quan hệ Manager–Employee để thu hẹp theo nhóm. Employee, Admin và Guest bị từ chối theo JWT/role.

## O. Payroll Preview API

`GET /api/payroll/preview?year=2026&month=12`. Year hợp lệ từ 2000 đến 2100, Month từ 1 đến 12. Thiếu hoặc sai tham số trả HTTP 400. Manager hợp lệ nhận HTTP 200 ngay cả khi kết quả rỗng hoặc có cảnh báo. Response có `Cache-Control: no-store`.

## P. PreviewHash Canonicalization

SHA-256 trên JSON UTF-8 của snapshot phiên bản 1. Thứ tự nhân viên theo EmployeeId, chi tiết theo WorkDate, giờ bắt đầu và ID. Phép theo giờ bắt đầu, giờ kết thúc và ID. Hash chứa identity, period, UTC timestamps, phút công, mức và kỳ đơn giá, phép Approved, trạng thái nhân viên, code cảnh báo và số tiền. Decimal dùng chuỗi G29 invariant, bỏ khác biệt scale. GeneratedAtUtc, tên hiển thị, message cảnh báo và credentials nằm ngoài snapshot. Khi đồng hồ đi qua giờ kết thúc và làm phát sinh MissingCheckIn, kết quả nghiệp vụ thay đổi và hash cũng đổi.

## Q. Unit Tests

18 trường hợp chạy qua PayrollService và calculator với SQLite trong bộ nhớ. Các test bao phủ phút và tiền, làm tròn, carry-forward, mức tương lai, Attendance bất thường, nghỉ toàn phần và một phần, Pending và Rejected, Locked, ca cuối tháng/cuối năm, chồng lấn giữa hai kỳ và hash đổi khi sửa Attendance, đổi rate hoặc duyệt phép.

## R. API Tests

7 trường hợp TestServer với JWT và SQLite trong bộ nhớ. Kiểm tra Manager 200, Guest và Locked Manager 401, Employee và Admin 403, thiếu hoặc sai kỳ 400, kết quả rỗng, phạm vi Employee, blocker và cache header. Interceptor trả lỗi nếu Preview gọi SaveChanges.

## S. Full Backend Regression

`dotnet build HRShiftManagement.sln -c Release` **PASS**, 0 warning và 0 error. `dotnet test HRShiftManagement.sln -c Release` **369/369 PASS**, 0 fail, 0 skip. Gồm 344 test baseline và 25 test Payroll mới. Theo project, Domain 1/1, Application 1/1, Infrastructure 287/287, API 80/80.

## T. Main Database Migration Status

**MAIN PAYROLL PREVIEW: BLOCKED BY PENDING MIGRATIONS**

Audit chỉ đọc trên `LAPTOP-UI1V2NBG / HRShiftManagementDb` xác nhận 7 dòng migration, đến `20261202090215_AddShiftChangeRequests`, phiên bản 9.0.2. Ba cột nullable `RejectionReason`, `ReviewedAtUtc` và `ReviewedByUserId` đã có, nhưng `20261206032034_AddLeaveRequestReview` chưa được ghi trong history. Bảng `dbo.EmployeeSalaryRates` và history `20261214025313_AddEmployeeSalaryRates` đều chưa có. `AddEmployeeSalaryRates.sql` kiểm tra prerequisite `AddLeaveRequestReview`. Cần đối chiếu và xử lý lệch schema/history trong đợt triển khai được phê duyệt riêng. Main live preview chưa chạy.

## U. Files Created/Modified

- Tạo `PayrollPreviewDtos.cs`, `IPayrollService.cs`, `PayrollController.cs`, `PayrollService.cs` và `PayrollCalculator.cs`.
- Tạo `PayrollServiceTests.cs`, `PayrollPreviewApiTests.cs` và báo cáo này.
- Thêm DI trong `InfrastructureServiceRegistration.cs`. Mở rộng fixture chung trong `SalaryRatesApiTests.cs` cho test Payroll với cùng cấu hình JWT.

## V. Data & Git Preservation

Bắt đầu trên nhánh `Manh`, HEAD `085b9ae96e7b82acb9ab1116770eb0bee64bd38a` với thay đổi Phase 6.1 trong working tree. Kiểm tra Main chỉ dùng SELECT metadata. Không có SQL deployment, database QA, thay đổi Git index hay thao tác commit/push.

## W. Remaining Risks

Hiệu năng và tác động giữ khóa của lượt đọc Serializable trên SQL Server với dữ liệu lớn chưa được đo. Phạm vi Manager hiện theo role chung. Chi tiết của ca đã bị gỡ trước khi có snapshot sẽ cần nguồn lịch sử riêng nếu nghiệp vụ yêu cầu. Các quy tắc tạm ở mục D cần chốt trước Phase Confirm. PreviewHash hỗ trợ đối chiếu thay đổi và không xác thực nguồn dữ liệu.

## X. Acceptance Status

**PHASE 6.2 – PAYROLL PREVIEW: OFFLINE VERIFIED**

**MAIN LIVE PREVIEW: NOT VERIFIED – PENDING DATABASE MIGRATIONS**

## Giải thích cho sinh viên

1. **Payroll Engine** gom ngày công, đơn giá và cảnh báo thành bảng lương tạm theo tháng.
2. **Decimal** biểu diễn số tiền thập phân chính xác hơn kiểu số dấu phẩy động nhị phân.
3. Làm tròn giờ trước khi nhân có thể làm mất phút công. Chỉ làm tròn tiền sau phép tính.
4. **WorkDate** là ngày bắt đầu ca. Một ca đêm có thể kết thúc tháng sau nhưng vẫn thuộc kỳ của ngày bắt đầu.
5. **MissingCheckIn** là ca đã kết thúc mà chưa có bản ghi vào ca. **MissingCheckOut** là đã vào ca nhưng chưa có giờ ra hợp lệ.
6. **Approved Leave** có thể bao phủ một phần hoặc toàn bộ ca. Ghép khoảng nghỉ với khoảng công để phát hiện chồng lấn và xác định phần cần rà soát.
7. **EffectiveYear/EffectiveMonth** xác định tháng bắt đầu dùng đơn giá. Chọn mức gần nhất không sau tháng của ngày công.
8. **Locked** là trạng thái tài khoản hiện tại. Số phút đã làm trong quá khứ vẫn có giá trị.
9. **Warning** thông báo điều cần lưu ý. **Blocker** đánh dấu vấn đề phải giải quyết trước khi coi kết quả có thể chốt.
10. **PreviewHash** là dấu vân tay của dữ liệu và kết quả tính để phát hiện thay đổi giữa hai lượt.
11. Hash cần **deterministic** để dữ liệu nghiệp vụ giống nhau luôn cho cùng kết quả, dù giờ tạo hoặc thứ tự truy vấn thay đổi.
12. Chốt khi thiếu dữ liệu có thể bỏ sót ngày công, áp nhầm đơn giá hoặc tính trùng phút.
