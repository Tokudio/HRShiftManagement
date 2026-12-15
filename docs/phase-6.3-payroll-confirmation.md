# Phase 6.3 — Payroll Creation, Confirmation & Historical Snapshot

## A. Executive Summary — PASS offline

Manager có thể xem Preview, xác nhận bảng lương một kỳ và tra cứu kết quả đã lưu. Nghiệm thu ở tầng Backend với SQLite in-memory, TestServer và EF Core SQL Server model. Main live đang bị chặn bởi các migration nền.

## B. Git and Project Baseline — PASS

Nhánh `Manh`, HEAD `085b9ae96e7b82acb9ab1116770eb0bee64bd38a`. Working tree đầu phiên đã có toàn bộ thay đổi Phase 6.1 và 6.2. Baseline Release thực tế **369/369 PASS**.

## C. Phase 6.2 Audit — PASS

Calculator hiện hữu cấp phút công từ Attendance đã Check-in/Check-out, áp dụng Carry-forward cho HourlyRate, đối chiếu phép Approved bằng UTC và phát hiện các khoảng công giao nhau. Attendance dùng WorkDate là ngày bắt đầu ca. Controller dùng Manager JWT và `no-store`. Phase 6.2 kết thúc transaction trước khi trả Preview. Phase 6.3 dùng chung pipeline trong transaction do từng thao tác sở hữu.

## D. Final MVP Business Rules — PASS offline

- Kỳ là năm 2000–2100 và tháng 1–12 theo `Asia/Ho_Chi_Minh`. Preview nhận tháng hiện tại và quá khứ. Confirm cần kỳ đã hết, có ít nhất một Employee và tất cả ca thuộc kỳ đã kết thúc, kể cả ca cuối tháng kết thúc sáng hôm sau.
- Employee Locked vẫn giữ ngày công và có warning thông tin. Phạm vi dùng role Employee hiện tại. Người từng là Employee nhưng đã đổi role chưa được tính trong Preview mới. Các bảng lương đã xác nhận vẫn giữ snapshot của họ.
- Hồ sơ, mã và họ tên là dữ liệu bắt buộc. Bản ghi Attendance không khớp nhân viên hoặc WorkDate của phân công liên kết bị chặn. Snapshot còn lại sau khi phân công bị gỡ vẫn được dùng.
- Thiếu Check-in, Check-out, phút công, đơn giá khi có phút trả lương, chồng lấn và giao phép cần xử lý đều chặn Confirm. Phép Approved đủ ca miễn MissingCheckIn. Phép một phần cần rà soát. Không cộng paid leave. Nhân viên có 0 phút và thiếu đơn giá có thể xác nhận nếu hết blocker khác. Tiền và phút là 0, đơn giá snapshot là null.

## E. Salary Rounding Changes — PASS

Dùng decimal. Tính `minutes × hourlyRate / 60m`, sau đó làm tròn tổng từng nhân viên đến **một đồng VND**, midpoint ra xa 0. Ví dụ 61 phút × 25.000 VND/giờ cho 25.417 VND. Phân bổ chi tiết bằng chênh lệch tổng lũy kế đã làm tròn. Tổng Payroll là tổng tiền đã làm tròn của các Employee. HourlyRate tiếp tục dùng decimal(18,2).

## F. Payroll Domain Model — PASS

Payroll là aggregate đã xác nhận, gồm kỳ, totals, currency, hash, calculation version, thời điểm và người xác nhận. ConfirmedAtUtc đồng thời là thời điểm tạo. Status `Confirmed` được biểu diễn trên DTO vì hệ thống chỉ lưu bảng lương chính thức. PayrollItem giữ định danh, đơn giá, phút, tiền và bằng chứng của từng nhân viên.

```text
Users (Manager) 1 ───< Payrolls 1 ───< PayrollItems >─── 1 Users (Employee)
                                           │
                                           ├── 0..1 EmployeeSalaryRate
                                           └── Evidence JSON v1 (nhúng)
```

## G. Database Design and Constraints — PASS model

PK trên Id. Unique indexes trên (Year, Month) và (PayrollId, UserId). Index thêm phục vụ FK và tra cứu history. FK dùng NO ACTION. CHECK bảo vệ kỳ, VND, totals không âm, một kỳ có Employee và bộ snapshot đơn giá nhất quán. Tiền là decimal(18,0). Tổng vượt khả năng lưu trữ trở thành blocker trước thao tác ghi.

## H. Payroll Calculation Evidence — PASS offline

`EvidenceJson` v1 lưu AttendanceId, OriginalShiftAssignmentId, WorkDate, tên và giờ ca snapshot, thời điểm vào/ra, phút đã ghi, phút được tính, số tiền phân bổ, khoảng Approved Leave và warnings. Dữ liệu đọc cùng PayrollItem trong một lần tra cứu, có schema version để mở rộng và giữ bằng chứng ngay cả khi dữ liệu nguồn thay đổi. Lý do nghỉ, lý do từ chối và thông tin liên hệ nằm ngoài snapshot.

## I. PreviewHash Improvements — PASS

SHA-256 canonical **calculation version 2** bao gồm mọi nhân viên của kỳ, mã và họ tên snapshot, lịch phân công, giờ ca snapshot, Attendance và phút, đơn giá hiệu lực, Approved Leave, blockers, trạng thái kỳ và các số tiền. Thứ tự ổn định theo ID, WorkDate và timestamp. Decimal chuẩn invariant. GeneratedAtUtc, message bản địa hóa, JWT và pagination nằm ngoài hash. Hash version 1 hoặc hash khác dữ liệu hiện hành dẫn tới PayrollPreviewChanged khi kỳ đủ điều kiện Confirm.

## J. Transaction and Concurrency Strategy — PASS offline, SQL Server live DEFERRED

- Preview đọc và tính trong một transaction Serializable chỉ đọc. Confirm dùng cùng hàm đọc và calculator trong một transaction Serializable duy nhất, xuyên suốt tính lại, xác minh hash, insert aggregate và commit. Trả 201 sau commit.
- Confirm và cả Create/Update SalaryRate lấy application lock SQL Server `HRShiftManagement:PayrollAndSalaryRate`, mode Exclusive, owner Transaction, timeout 5 giây. Khóa dùng chung bao phủ kiểm tra hồi tố và duplicate, với phạm vi toàn database.
- Attendance và Leave Approval không lấy application lock này. Serializable giữ các khóa đọc/range theo kế hoạch truy vấn SQL Server cho kỳ WorkDate, người dùng, thời gian nghỉ và mức lương. Attendance có unique theo OriginalShiftAssignmentId và index theo UserId/time. Rate có unique theo UserId/kỳ. Query kỳ và các phép giao khoảng có thể lock rộng khi index không đủ chọn lọc. SQL Server có thể chọn scan hoặc lock escalation và có thể deadlock với các luồng ghi nguồn.
- Confirm dịch deadlock, lock timeout và command timeout SQL đã phân loại thành 503. Không retry POST. Khi mất phản hồi, tra cứu kỳ để xác minh trạng thái. SQLite kiểm chứng rollback và tính nhất quán dữ liệu. SQL Server live khóa range, timeout và race chưa chạy.

## K. Payroll Confirmation Implementation — PASS offline

`POST /api/payroll/confirm` nhận đúng `year`, `month`, `previewHash` (64 ký tự hex). Payload thừa bị trả 400. Backend xác minh lại Manager đang Active, kiểm tra kỳ, duplicate, blockers và hash rồi tự tạo toàn bộ snapshot. Kiểm tra totals giữa Preview và các item trước SaveChanges. Lỗi sau khi insert và trước commit đã được thử bằng interceptor, header và items đều rollback.

## L. Duplicate Confirmation Protection — PASS offline

Confirm lấy khóa trước tra cứu kỳ. Unique index database bảo vệ cùng kỳ ngay cả ở ngoài luồng service. Chỉ lỗi SQL 2601/2627 đúng index kỳ mới được map thành PayrollAlreadyConfirmed. Test xác nhận lặp qua service và HTTP trả conflict. Hai kết nối SQLite in-memory chạy đồng thời xác nhận một kỳ, kết quả gồm một thành công và một conflict, với đúng một header và một item. Hai Confirm song song trên SQL Server thật **NOT EXECUTED**.

## M. Confirmed Payroll Immutability — PASS offline

History và Detail chỉ đọc bảng Payroll và PayrollItem. Test sửa tên, mã và Attendance sau Confirm, mở DbContext mới và xác nhận bản ghi cũ giữ nguyên. API chỉ có Preview, Confirm và các GET lịch sử.

## N. Salary Rate History Protection — PASS offline

Update rate đã được tham chiếu trả 409 `SalaryRateAlreadyUsed`. Create rate hồi tố trả cùng code nếu kỳ hiệu lực mới sẽ thay thế mức mà một item của nhân viên đã lưu, kể cả trường hợp snapshot chưa có mức. Mức mới ở tương lai hoặc cũ hơn mức đã áp dụng được phép. Check và ghi dữ liệu dùng khóa chung với Confirm.

## O. Payroll History and Detail APIs — PASS offline

| API | Contract |
|---|---|
| GET /api/payroll/preview?year=2026&month=10 | 200, tương thích các trường Preview cũ. Thêm employeeCode, blockingCodes, canConfirm, confirmedPayrollId và calculationVersion |
| POST /api/payroll/confirm | 201, PayrollSummary và Location của detail |
| GET /api/payroll?page=1&pageSize=20 | 200, items, page, pageSize, hasMore. Sắp xếp năm/tháng giảm dần. Có thể lọc year và month |
| GET /api/payroll/{id} | 200, PayrollSummary và toàn bộ Employee snapshots/evidence, hoặc 404 |

PayrollSummary có payrollId, year, month, periodStart, periodEndExclusive, status, số nhân viên, phút và giờ công, tổng tiền, currency, thời điểm và ID Manager xác nhận, hash và version.

## P. Authorization and Privacy — PASS offline

Manager JWT hợp lệ được truy cập. Guest và Manager Locked trả 401. Employee và Admin trả 403. ConfirmedByUserId lấy từ claims, tài khoản được kiểm tra lại trong transaction. Response Payroll có Cache-Control no-store. Identity trong payroll giới hạn ở ID, mã và tên cần hiển thị.

## Q. Backend Calculation and Service Tests — PASS offline

Kiểm thử formula, rounding và phân bổ, 0 công với nullable rate, overflow, các blocker, ca qua đêm, thay đổi employee identity và stale hash, snapshot bằng DbContext mới, bảo vệ rate, duplicate và rollback. Dùng SQLite in-memory, đồng hồ cố định và fixture kiểm soát lỗi.

## R. API Integration Tests — PASS offline

TestServer thực thi JWT, 201 Confirm, history/detail, 401/403, payload và pagination 400, 404, các conflict và header no-store. Các API tests Phase 6.1 và 6.2 được giữ, assertions Preview được cập nhật theo blocker và mức làm tròn mới.

## S. SQL Server Model Tests — PASS offline

Kiểm tra indexes, FK NO ACTION, precision, CHECK và model snapshot qua provider SQL Server. EF CLI 9.0.2 báo không có pending model changes. Cảnh báo design-time có sẵn 10631 về LeaveRequestConfiguration vẫn xuất hiện. Deployment và xác minh constraints live **NOT EXECUTED**.

## T. Full Regression Results — PASS

Release build **PASS**, 0 warning, 0 error. `dotnet test HRShiftManagement.sln -c Release` **392/392 PASS**, 0 fail, 0 skip. Gồm 369 baseline và 23 trường hợp mới. Domain 1/1, Application 1/1, Infrastructure 307/307, API 83/83. Vitest **NOT EXECUTED** vì Phase 6.3 chỉ kiểm thử Backend.

## U. Acceptance Criteria Traceability — PASS Backend

| AC | Bằng chứng |
|---|---|
| 1. Bảng lương theo kỳ | Preview, History filter và Detail qua TestServer |
| 2. Mã, tên, giờ và tiền | DTO, snapshot và test 61 phút × 25.000 VND/giờ |
| 3. Manager kiểm tra trước khi chốt | Blockers, hash deterministic, stale hash trả 409 |
| 4. Lưu sau xác nhận | HTTP 201 sau commit, truy vấn DbContext mới, rollback và duplicate guard |

Nghiệm thu end-to-end qua Angular và Development **DEFERRED**.

## V. Migration and SQL Script — PASS offline, deployment BLOCKED

EF sinh migration `20261215001219_AddPayrollManagement` với Up tạo hai bảng, Down đảo hai bảng, Designer và ModelSnapshot. Script `database/Scripts/AddPayrollManagement.sql` thêm xác minh đích, migration prerequisites, XACT_ABORT, transaction, khóa triển khai, kiểm tra schema và nhánh chạy lại. DDL khớp kết quả sinh từ EF. ScriptDom TSql160 parse 1 batch, 0 lỗi. Thử thực thi và idempotency trên SQL Server **NOT EXECUTED**.

Audit chỉ đọc `LAPTOP-UI1V2NBG / HRShiftManagementDb` cho thấy bảy dòng history. Ba cột Leave Review tồn tại, thiếu `20261206032034_AddLeaveRequestReview`. Bảng EmployeeSalaryRates và Payrolls chưa có. Thứ tự dự kiến gồm reconciliation Leave Review đã được duyệt, AddEmployeeSalaryRates, rồi AddPayrollManagement. Quy trình backup và thực thi nằm trong database/updateSQL.txt.

## W. Files Created/Modified — PASS

- Domain gồm Payroll và PayrollItem. Infrastructure gồm PayrollConfiguration, PayrollWriteLock, PayrollService và phần Confirmation, PayrollCalculator, SalaryRateService, DbContext và artifacts EF.
- Application gồm PayrollConfirmationDtos, PayrollPreviewDtos và IPayrollService. API gồm PayrollController và SalaryRatesController.
- Tests gồm PayrollConfirmationTests, PayrollSqlServerModelTests, PayrollConfirmationApiTests và cập nhật PayrollServiceTests, PayrollPreviewApiTests, fixture SalaryRatesApiTests.
- Handover gồm AddPayrollManagement.sql, database/updateSQL.txt và báo cáo này.

## X. Database and Git Safety — PASS

Main chỉ chạy SELECT metadata. Không tạo SQL Server database mới hay ghi dữ liệu Development. Không thay đổi cổng, chứng chỉ, Visual Studio, Angular hoặc cấu hình Production. HEAD và Git index giữ nguyên, `git diff --check` đạt.

## Y. Remaining Risks — DEFERRED

SQL Server live concurrency, kế hoạch truy vấn và thời gian lock chưa được đo. Lock chung làm tuần tự hóa mọi thao tác Confirm và ghi Salary Rate. Tính bất biến được bảo vệ bởi API, transaction, snapshot và FK NO ACTION. Quyền ghi SQL trực tiếp của DBA vẫn cần được quản trị riêng.

## Z. Handover to Phase 6.4 — DEFERRED

UI dùng Preview để xem cảnh báo và chỉ bật Confirm khi `canConfirm=true`. Nếu `confirmedPayrollId` có giá trị, đưa người dùng tới bảng lương chính thức. POST chỉ gửi year, month, previewHash. 409 `PayrollPeriodNotClosed`, `PayrollHasBlockingWarnings` hoặc `PayrollPreviewChanged` yêu cầu xem Preview mới. Nếu `PayrollAlreadyConfirmed`, 503 `PayrollConfirmationTemporarilyUnavailable` hoặc mất phản hồi, tra history theo kỳ trước khi thử lại. 404 nghĩa là ID không tồn tại. Manager truy cập Salary Rate PUT nhận `SalaryRateAlreadyUsed` cho mức đã sử dụng.
