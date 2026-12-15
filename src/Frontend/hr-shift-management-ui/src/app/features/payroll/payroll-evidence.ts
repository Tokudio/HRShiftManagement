import { Component, input } from '@angular/core';
import { duration, localTime, money, warningLabel, warningSeverity, workDate } from './payroll-format';
import { Evidence, Money, Rate } from './payroll.models';

@Component({
  selector: 'app-payroll-evidence',
  template: `
    <section class="pay-evidence">
      <div class="pay-metrics">
        <div class="pay-card"><p>Giờ làm hợp lệ</p><strong>{{ duration(minutes()) }}</strong></div>
        <div class="pay-card"><p>Đơn giá theo giờ</p><strong>{{ rate() ? money(rate()?.hourlyRate) : 'Chưa thiết lập' }}</strong>
          @if (rate(); as applied) { <p>Hiệu lực {{ applied.effectiveMonth }}/{{ applied.effectiveYear }}</p> }
        </div>
        <div class="pay-card"><p>{{ official() ? 'Tổng tiền đã lưu' : 'Tiền lương tạm tính' }}</p><strong>{{ money(amount()) }}</strong></div>
      </div>
      @if (evidence().warnings.length) {
        <section class="pay-alert">
          <h3>Cảnh báo</h3>
          <ul class="pay-warning-list">
            @for (item of evidence().warnings; track $index) {
              <li><strong>{{ severity(item) }} · {{ label(item.code) }}</strong>
                @if (item.workDate) { · {{ date(item.workDate) }} }
                <p>{{ item.message }}</p>
              </li>
            }
          </ul>
        </section>
      }
      <h3>Chi tiết chấm công</h3>
      @if (evidence().attendanceDetails.length) {
        <div class="pay-table" tabindex="0" role="region" aria-label="Chi tiết chấm công, cuộn ngang">
          <table>
            <thead><tr><th scope="col">Ngày công / Ca</th><th scope="col">Giờ theo lịch</th><th scope="col">Vào / Ra</th>
              <th scope="col" class="pay-number">Phút ghi / hợp lệ</th><th scope="col" class="pay-number">Thành tiền</th></tr></thead>
            <tbody>
              @for (row of evidence().attendanceDetails; track row.attendanceId ?? row.originalShiftAssignmentId) {
                <tr>
                  <td><strong>{{ date(row.workDate) }}</strong><br>{{ row.shiftName }}
                    @if (row.leaveCoverage === 2) { <p class="pay-muted">Phép cả ca</p> }
                    @if (row.leaveCoverage === 1) { <p class="pay-muted">Phép một phần</p> }
                    @for (warning of row.warnings; track $index) { <p class="pay-muted">{{ label(warning.code) }}</p> }
                  </td>
                  <td>{{ time(row.scheduledStartUtc) }}<br>{{ time(row.scheduledEndUtc) }}</td>
                  <td>{{ time(row.checkedInAtUtc) }}<br>{{ time(row.checkedOutAtUtc) }}</td>
                  <td class="pay-number">{{ row.recordedWorkingMinutes ?? '—' }} / {{ row.validWorkingMinutes }}</td>
                  <td class="pay-number">{{ money(row.estimatedAmount) }}</td>
                </tr>
              }
            </tbody>
          </table>
        </div>
      } @else { <p class="pay-state">Không có chi tiết chấm công trong kỳ.</p> }
      @if (evidence().approvedLeaves.length) {
        <h3>Khoảng nghỉ phép đã duyệt</h3>
        <ul class="pay-warning-list">
          @for (leave of evidence().approvedLeaves; track leave.id) {
            <li>{{ time(leave.startUtc) }} – {{ time(leave.endUtc) }}</li>
          }
        </ul>
      }
    </section>
  `,
})
export class PayrollEvidenceView {
  readonly evidence = input.required<Evidence>();
  readonly minutes = input.required<number>();
  readonly rate = input<Rate | null>(null);
  readonly amount = input<Money | null>(null);
  readonly official = input(false);
  protected readonly money = money;
  protected readonly duration = duration;
  protected readonly time = localTime;
  protected readonly date = workDate;
  protected readonly label = warningLabel;
  protected readonly severity = warningSeverity;
}
