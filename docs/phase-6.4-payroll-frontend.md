# Phase 6.4 — Manager Payroll Frontend

## A. Executive Summary — PASS với API mock

Manager có ba khu vực Thiết lập mức lương, Tính lương và Lịch sử bảng lương. Preview giúp kiểm tra công và tiền do Backend tính, khóa xác nhận khi có blocker, và mở bảng lương snapshot sau khi Backend xác nhận. Development end-to-end **BLOCKED** bởi migration nền.

## B. Git and Project Baseline — PASS

Nhánh `Manh`, HEAD `085b9ae`. Các thay đổi Backend và SQL chưa commit của Phase 6.1–6.3 đã có từ trước. Baseline chạy trong phiên đạt 392/392 xUnit và 129/129 Vitest. Dùng cấu trúc Angular 21 standalone và Workspace hiện có.

## C. Backend API Contract Audit — PASS

| API | Tích hợp |
|---|---|
| GET /api/salary-rates | Search, page, pageSize, hasNextPage, đơn giá hiện hành |
| GET /api/salary-rates/{userId} | Lịch sử theo kỳ hiệu lực |
| POST /api/salary-rates | userId, hourlyRate, effectiveMonth và effectiveYear |
| PUT /api/salary-rates/{id} | Chỉ hourlyRate |
| GET /api/payroll/preview | year, month và toàn bộ Preview v2 |
| POST /api/payroll/confirm | year, month và previewHash. HTTP 201 trả PayrollSummary |
| GET /api/payroll | page, pageSize và bộ lọc year/month. hasMore xác định trang tiếp |
| GET /api/payroll/{id} | PayrollSummary, item snapshot và evidence v1 |

UserStatus, LeaveCoverage và WarningSeverity dùng giá trị số theo JSON hiện tại. GET lịch sử đơn giá có trường `isUsedInConfirmedPayroll` nhưng service hiện chiếu giá trị `false`. Trong UI, quyết định cuối về khóa rate vẫn đến từ 409 `SalaryRateAlreadyUsed`.

## D. Manager Payroll Navigation — PASS

Sidebar **Quản lý tiền lương** dùng Workspace hiện có và active trên toàn bộ tuyến con.

| Route | Màn hình |
|---|---|
| /manager/payroll | Chuyển tới /manager/payroll/preview |
| /manager/payroll/salary-rates | Thiết lập mức lương |
| /manager/payroll/preview | Tính lương |
| /manager/payroll/history | Lịch sử |
| /manager/payroll/history/:id | Kết quả chính thức |

Lazy routes dùng Manager guard. Đường dẫn chi tiết có breadcrumb và hoạt động khi tải lại.

## E. Angular Architecture — PASS

Module đặt trong `features/payroll`, gồm routes, workspace tabs, models, PayrollApi, formatter, session boundary, các trang cùng dialog và evidence dùng chung. Salary form dùng Reactive Forms. Các GET theo kỳ, trang và route hủy request cũ; subscription bị dừng khi rời component hoặc đổi phiên. API dùng environment và auth interceptor có sẵn.

## F. Salary Rate Management — PASS với mock

Danh sách, tìm kiếm và phân trang theo API. Lịch sử phân biệt mức tương lai, đang áp dụng và lịch sử. Form tạo nhận mức 0,01–100.000.000 VND/giờ, tối đa hai chữ số thập phân, tháng 1–12 và năm 2000–2100. Form sửa chỉ gửi hourlyRate. Nếu chưa biết kết quả lưu, ứng dụng tải lịch sử nhân viên và yêu cầu đối chiếu trước thao tác mới.

## G. Payroll Preview — PASS với mock

Mặc định tháng trước theo `Asia/Ho_Chi_Minh`. Chọn được kỳ hợp lệ đến tháng hiện tại. Đổi kỳ hủy GET cũ, xóa hash và đóng dialog. Tổng từ Backend bao phủ toàn bộ kỳ. Nhân viên có công nhưng thiếu đơn giá được hiển thị là chưa tính được. Tiền 0 do Backend trả hiển thị là 0 ₫. Khi có blocker, banner xác định tổng tiền chỉ là phần tạm tính có thể xác định.

## H. Employee Payroll Detail — PASS với mock

Dialog hiển thị đơn giá, kỳ hiệu lực, giờ công và số tiền. Bảng evidence hiển thị ngày công nghiệp vụ, giờ lịch, giờ vào/ra theo Việt Nam, phút ghi nhận, phút hợp lệ và tiền phân bổ, kể cả khi giờ kết thúc nằm ngày hôm sau. Các khoảng phép được hiển thị từ response.

## I. Warning Center — PASS với mock

Các nhóm được ánh xạ theo contract gồm thiếu Check-in, Check-out, phút, đơn giá, hồ sơ, mã hoặc tên; chồng lấn; giao phép; dữ liệu công không hợp lệ; sai phân công; ca chưa hết; kỳ chưa đóng, kỳ rỗng hoặc đã chốt; vượt giới hạn và tài khoản Locked. Code chưa biết hiển thị như text cùng message từ API. Severity của Backend phân biệt blocker với warning. Khu vực cảnh báo có thể mở rộng và có liên kết sang Chấm công hoặc Thiết lập mức lương khi phù hợp.

## J. Confirmation Workflow — PASS với mock

Confirm chỉ khả dụng với Preview đúng kỳ, hash 64 ký tự của version 2, `canConfirm === true` và kết quả chưa được chốt. Dialog tóm tắt dữ liệu và giải thích tính bất biến của bảng lương. Request chứa đúng ba trường hợp đồng. Trong lúc gửi, thao tác bị khóa. Khi thành công, UI hiển thị bảng lương chính thức và liên kết dùng PayrollId trong response.

## K. Conflict and Unknown Result Handling — PASS với mock

- `PayrollPreviewChanged` hoặc blocker trả 409 vô hiệu hóa hash cũ và tải lại Preview. Manager kiểm tra lại trước thao tác mới.
- `PayrollAlreadyConfirmed` tra cứu lịch sử đúng kỳ. Khi chưa đọc được bản chính thức, UI giữ Confirm bị khóa.
- Timeout, lỗi mạng, phản hồi 5xx hoặc response thành công sai cấu trúc giữ trạng thái chưa xác định. UI chỉ tra cứu GET history theo kỳ. Nếu chưa thấy bảng lương, yêu cầu đối chiếu và chủ động tải Preview mới, sau đó mở dialog mới nếu cần. Không retry POST hoặc PUT.
- Dấu theo dõi request chưa xác định chỉ ở bộ nhớ phiên ứng dụng, giữ qua điều hướng trong SPA. Sau tải lại toàn bộ trình duyệt, Manager cần tra lịch sử nếu lần trước mất kết nối. Backend vẫn bảo vệ một bảng lương chính thức mỗi kỳ.

## L. Payroll History — PASS với mock

Danh sách chính thức dùng phân trang của Backend và bộ lọc tháng/năm, hiển thị mã người xác nhận, thời điểm và trạng thái. Có loading, trạng thái rỗng, lỗi và làm mới.

## M. Confirmed Payroll Detail — PASS với mock

Trang dùng GET Detail để hiển thị mã, tên, rate và bằng chứng đã lưu. Đường dẫn tải lại trực tiếp giữ nguyên snapshot. UI chỉ có thao tác đọc bảng lương lịch sử.

## N. Money and Time Formatting — PASS

PayrollApi giữ chuỗi gốc của trường decimal tiền từ JSON, trước khi số JS có thể mất độ chính xác. Formatter dùng BigInt cho phần nguyên và giữ phần thập phân nếu có. Vitest xác minh giá trị 18 chữ số giữ nguyên. Đơn giá nhập nằm trong giới hạn 100 triệu với tối đa hai chữ số thập phân. UI gửi number đúng hợp đồng, còn số tiền chính thức lấy từ Backend. WorkDate giữ ngày nghiệp vụ. Đồng hồ hiển thị giờ Việt Nam và thời lượng dựa trên số phút Backend.

## O. Authorization and Privacy — PASS offline

Manager guard chặn truy cập trực tiếp từ Admin và Employee. Backend tiếp tục xác minh JWT và role độc lập. Logout ở cùng tab báo sự kiện trước khi thu hồi token. Đổi tài khoản ở tab khác hủy request, tháo nội dung Payroll và reset dấu theo dõi. Payroll không ghi Preview, hash, tiền lương hoặc thông tin nhân viên vào browser storage hay console. Các lỗi kỹ thuật hiển thị thông báo qua danh sách code đã biết.

## P. Responsive and Accessibility — PASS với Chrome mock

Kiểm tra 1920, 1366, 768 và 390 px. Card tự xuống dòng, bảng cuộn trong vùng riêng, dialog trong viewport. Kiểm tra focus bằng Tab và Escape, khôi phục focus sau đóng, tên vùng cuộn và labels form. Kiểm tra phần giao diện vẫn dùng một nút Đăng xuất trong Header. Trình đọc màn hình riêng **NOT EXECUTED**.

## Q. Vitest Results — PASS

161/161 test, gồm 129 có sẵn và 32 test mới. Coverage gồm CRUD đơn giá, kỳ hiệu lực, giá trị decimal, error và unknown result, Preview, blocker và ca đêm, stale/duplicate, xác nhận một lần, logout giữa request, history, snapshot và role.

## R. Chrome Verification — PASS với API mock

14 kịch bản × 4 chiều rộng = 56 lượt. Gồm danh sách và hai dialog đơn giá, Preview đủ dữ liệu/blocked, chi tiết nhân viên, dialog Confirm, thành công, stale, unknown, lịch sử, chi tiết chính thức, empty và error. Không phát hiện lỗi JavaScript console hoặc tràn ngang toàn trang. Chụp 28 ảnh ở 1366 và 390 px. Mock nằm ngoài runtime của repository, dùng cổng động và chặn truy cập Backend 7075.

Ảnh, số đo và mock harness được đóng gói trong `%TEMP%/HRShift-Phase64/Phase-6.4-Chrome-Mock.zip`. Ảnh sử dụng dữ liệu fixture và không đại diện kết quả SQL Server live.

## S. Full Regression — PASS

| Kiểm tra | Kết quả |
|---|---|
| Backend Release build | PASS, 0 warning, 0 error |
| xUnit | 392/392 PASS, 0 fail, 0 skip |
| Vitest | 161/161 PASS, 0 fail, 0 skip |
| Angular production build | PASS. Initial bundle 303,30 kB raw, khoảng 83,30 kB transfer |
| SCSS budget | Hai cảnh báo có sẵn tại users.scss và manager-leave-requests.scss. Payroll không có cảnh báo budget |

## T. Acceptance Criteria Traceability

| AC | Bằng chứng Frontend mock |
|---|---|
| Calculate 1 — Giờ từ Attendance | Thời lượng và evidence từ GET Preview |
| Calculate 2 — Mức hiệu lực và tiền | API Salary Rate và số tiền đã tính trong Preview |
| Calculate 3 — Kết quả mỗi nhân viên | Bảng và dialog evidence |
| Calculate 4 — Thiếu công | Warning center và Confirm bị khóa |
| Create 1 — Theo kỳ | Bộ chọn kỳ, history và Detail |
| Create 2 — Mã, họ tên, giờ, mức và tiền | Bảng Preview và snapshot |
| Create 3 — Kiểm tra trước Confirm | Dialog, summary, CanConfirm và PreviewHash |
| Create 4 — Lưu sau Confirm | Mock 201, link snapshot, history theo kỳ khi cần đối chiếu |

Backend verified bằng xUnit. Frontend mock verified bằng Vitest và Chrome. Development end-to-end **BLOCKED**.

## U. Files Created/Modified

Tạo module `src/Frontend/hr-shift-management-ui/src/app/features/payroll/`, gồm routes, workspace, models, API, session, styles, formatter, Salary Rates, Preview, dialog/evidence, History/Detail, template và Vitest. Sửa `app.routes.ts`, `workspace-layout.ts` và `auth.service.ts` để nối route, Sidebar và sự kiện đổi phiên. Tạo tài liệu này.

## V. Database and Git Safety — PASS

Chỉ đọc metadata Development. Trên `LAPTOP-UI1V2NBG / HRShiftManagementDb`, history có bảy dòng và thiếu cả ba migration Payroll prerequisite/Payroll được kiểm tra. Cột ReviewedAtUtc đã tồn tại. EmployeeSalaryRates và Payrolls chưa có. Không chạy migration hoặc tạo dữ liệu SQL. HEAD và index giữ nguyên. Không dùng cổng 7075 hoặc 4200 cho quy trình kiểm thử.

## W. Remaining Risks — DEFERRED

Chưa chạy luồng thật trên SQL Server và Chrome Development. Lịch sử đơn giá cho biết ngày hiệu lực. Backend xác nhận mức lương đã được dùng khi từ chối cập nhật bằng 409. History chỉ có mã người xác nhận vì API không trả tên. Không có dữ liệu Before của module mới, bằng chứng ảnh là After với mock.

## X. Readiness for Phase 6.5 — Chờ duyệt

Audit và reconciliation `20261206032034_AddLeaveRequestReview` trước, sau đó `20261214025313_AddEmployeeSalaryRates` rồi `20261215001219_AddPayrollManagement`, theo quy trình backup và xác minh trong `database/updateSQL.txt`. Sau đợt triển khai được phê duyệt, kiểm thử Manager trên Development bằng dữ liệu hợp lệ được phép sử dụng, xác minh Salary Rate, Preview, Confirm một lần, reload Detail, tra cứu sau mất phản hồi và từ chối khi Employee hoặc Admin truy cập.
