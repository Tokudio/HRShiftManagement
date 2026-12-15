import { AfterViewInit, Component, ElementRef, OnDestroy, input, output, viewChild } from '@angular/core';

@Component({
  selector: 'app-payroll-dialog',
  styles: `
    dialog {
      width: min(54rem, calc(100% - 2rem)); max-height: calc(100dvh - 2rem);
      color: var(--pay-text); border: 1px solid var(--pay-line); border-radius: .75rem; padding: 0;
    }
    dialog::backdrop { background: rgb(15 23 42 / 56%); }
    .pay-dialog-header {
      position: sticky; top: 0; display: flex; justify-content: space-between; gap: .75rem;
      align-items: center; padding: .8rem 1rem; background: white; border-bottom: 1px solid var(--pay-line);
    }
    .pay-dialog-body { padding: 1rem; }
  `,
  template: `
    <dialog #dialog aria-labelledby="payroll-dialog-title" (cancel)="onCancel($event)" (keydown.escape)="onCancel($event)">
      <header class="pay-dialog-header">
        <h2 id="payroll-dialog-title">{{ title() }}</h2>
        <button type="button" class="pay-button" [disabled]="busy()" (click)="dismiss.emit()">Đóng</button>
      </header>
      <div class="pay-dialog-body"><ng-content /></div>
    </dialog>
  `,
})
export class PayrollDialog implements AfterViewInit, OnDestroy {
  readonly title = input.required<string>();
  readonly busy = input(false);
  readonly dismiss = output<void>();
  private readonly dialog = viewChild.required<ElementRef<HTMLDialogElement>>('dialog');
  private trigger?: HTMLElement;
  private openedDialog?: HTMLDialogElement;

  ngAfterViewInit(): void {
    const dialog = this.dialog().nativeElement;
    this.openedDialog = dialog;
    if (document.activeElement instanceof HTMLElement) this.trigger = document.activeElement;
    if (typeof dialog.showModal === 'function') dialog.showModal();
    else dialog.open = true;
  }
  onCancel(event: Event): void {
    event.preventDefault();
    if (!this.busy()) this.dismiss.emit();
  }
  ngOnDestroy(): void {
    if (this.openedDialog?.open && typeof this.openedDialog.close === 'function') this.openedDialog.close();
    const trigger = this.trigger;
    queueMicrotask(() => { if (trigger?.isConnected) trigger.focus(); });
  }
}
