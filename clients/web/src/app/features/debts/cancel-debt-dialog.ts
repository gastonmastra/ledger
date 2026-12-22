import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { LedgerApi } from '../../core/api/ledger-api';
import { Debt, OperationDetails } from '../../core/api/models';
import { OperationTracker } from '../../core/operations/operation-tracker';
import { Button, DateTimeInput, DialogLayout, FormField, Input, MoneyPipe, ReasonField, nowIso } from '../../ui';

/** The debt to cancel, or a cancellation to change. */
export type CancelDebtDialogData = { debt: Debt; edit?: undefined } | { edit: OperationDetails; debt?: undefined };

/**
 * Closes what is left of a debt that will not be paid. No wallet changes: it counts as an expense of whoever was
 * owed and as income of whoever owed. Opened with a cancellation, it records a new version (linked users confirm it).
 */
@Component({
  selector: 'app-cancel-debt-dialog',
  imports: [ReactiveFormsModule, DialogLayout, FormField, Input, Button, DateTimeInput, MoneyPipe, ReasonField],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form [formGroup]="form" (ngSubmit)="save()">
      <ui-dialog [heading]="heading">
        <div class="grid gap-4">
          <div class="flex items-baseline justify-between gap-4">
            <span class="text-sm text-muted">{{ who }}</span>
            <span class="text-2xl font-semibold tabular-nums">{{ amount | money: currency }}</span>
          </div>
          @if (owedToMe) {
            <p class="rounded-ui bg-surface-muted p-2 text-sm" i18n="@@cancelDebt.expense">Nobody pays it and your wallets do not change. It counts as an expense in your reports.</p>
          } @else {
            <p class="rounded-ui bg-surface-muted p-2 text-sm" i18n="@@cancelDebt.income">Nobody pays it and your wallets do not change. It counts as income in your reports.</p>
          }
          @if (mine) {
            <ui-form-field i18n-label="@@movement.category" label="Category">
              <select uiInput formControlName="categoryId">
                <option value="" i18n="@@movement.uncategorized">Uncategorized</option>
                @for (category of categories(); track category.id) {
                  <option [value]="category.id" [selected]="category.id === form.controls.categoryId.value">{{ category.name }}</option>
                }
              </select>
            </ui-form-field>
          }
          <ui-form-field i18n-label="@@movement.description" label="Description">
            <input uiInput formControlName="description" maxlength="500" />
          </ui-form-field>
          <ui-form-field i18n-label="@@ui.when" label="When">
            <ui-datetime-input formControlName="occurredAt" />
          </ui-form-field>
          @if (edit) {
            <ui-reason-field formControlName="reason" />
          }
        </div>
        <div dialog-actions class="contents">
          <button uiButton variant="secondary" type="button" (click)="ref.close()" i18n="@@ui.close">Close</button>
          <button uiButton type="submit" [disabled]="form.invalid" [loading]="saving()">{{ submitLabel }}</button>
        </div>
      </ui-dialog>
    </form>
  `,
})
export class CancelDebtDialog {
  private readonly api = inject(LedgerApi);
  private readonly tracker = inject(OperationTracker);
  private readonly data = inject<CancelDebtDialogData>(DIALOG_DATA);
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);
  protected readonly edit = this.data.edit;
  protected readonly saving = signal(false);

  /** The category belongs to whoever recorded it. */
  protected readonly mine = !this.edit || this.edit.recordedByMe;
  protected readonly amount = this.data.edit ? this.data.edit.total : this.data.debt.remaining;
  protected readonly currency = this.data.edit ? this.data.edit.currency : this.data.debt.currency;
  /** A cancellation goes from the debtor to the creditor. */
  protected readonly owedToMe = this.data.edit
    ? this.data.edit.fromPersonId === this.data.edit.counterpartyPersonId
    : this.data.debt.direction === 'OwedToMe';

  private readonly name = (this.data.edit ? this.data.edit.counterpartyName : this.data.debt.counterpartyName) ?? '';
  protected readonly who = this.owedToMe
    ? $localize`:@@debtDetail.owesYou:${this.name}:name: owes you`
    : $localize`:@@debtDetail.youOwe:You owe ${this.name}:name:`;

  protected readonly heading = this.edit
    ? $localize`:@@cancelDebt.editTitle:Change the cancelled debt`
    : $localize`:@@cancelDebt.title:Cancel this debt?`;
  protected readonly submitLabel = this.edit ? $localize`:@@ui.save:Save` : $localize`:@@debts.cancelDebt:Cancel debt`;

  private readonly allCategories = rxResource({ stream: () => this.api.categories() });
  protected readonly categories = computed(() =>
    (this.allCategories.value() ?? []).filter((c) => c.type === (this.owedToMe ? 'Expense' : 'Income')),
  );

  protected readonly form = inject(NonNullableFormBuilder).group({
    categoryId: [this.edit?.categoryId ?? ''],
    description: [this.edit?.description ?? ''],
    occurredAt: [this.edit?.occurredAt ?? nowIso(), Validators.required],
    reason: ['', this.edit ? [Validators.required, Validators.pattern(/\S/)] : []],
  });

  protected async save(): Promise<void> {
    if (this.form.invalid) return;

    const value = this.form.getRawValue();
    const body = {
      categoryId: value.categoryId || null,
      description: value.description.trim() || null,
      occurredAt: value.occurredAt,
    };
    this.saving.set(true);

    try {
      if (this.data.edit) {
        await this.tracker.submitChange(
          this.api.reviseOperation(this.data.edit.id, { ...body, reason: value.reason.trim() }),
          $localize`:@@change.applied:Change applied.`,
        );
      } else {
        await this.tracker.submit(
          this.api.cancelDebt(this.data.debt.id, body),
          $localize`:@@cancelDebt.saved:Debt cancelled.`,
        );
      }
      this.ref.close(true);
    } catch {
      this.saving.set(false);
    }
  }
}
