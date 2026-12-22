import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, computed, inject, signal } from '@angular/core';
import { rxResource, toSignal } from '@angular/core/rxjs-interop';
import { NonNullableFormBuilder, ReactiveFormsModule, Validators } from '@angular/forms';
import { firstValueFrom } from 'rxjs';
import { LedgerApi } from '../../core/api/ledger-api';
import { Transaction } from '../../core/api/models';
import { Button, DateTimeInput, DialogLayout, FormField, Input, MoneyPipe, ReasonField, nowIso } from '../../ui';
import { TagPicker } from '../shared/tag-picker';

export type MovementKind = 'income' | 'expense';

/** A kind to record a new one, or the transaction to correct. */
export type MovementDialogData = MovementKind | { kind: MovementKind; edit: Transaction };

/**
 * Records money coming into (income) or going out of (expense) a wallet. In edit mode it records
 * a corrected version (the current one is reversed, never modified) and asks why.
 */
@Component({
  selector: 'app-movement-dialog',
  imports: [ReactiveFormsModule, DialogLayout, FormField, Input, Button, MoneyPipe, DateTimeInput, ReasonField, TagPicker],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <form [formGroup]="form" (ngSubmit)="save()">
      <ui-dialog [heading]="heading">
        <div class="grid gap-4">
          <ui-form-field i18n-label="@@movement.wallet" label="Wallet">
            <select uiInput formControlName="walletId">
              <option value="" disabled i18n="@@ui.choose">Choose…</option>
              @for (wallet of wallets.value(); track wallet.id) {
                <option [value]="wallet.id">{{ wallet.name }} · {{ wallet.balance | money: wallet.currency }}</option>
              }
            </select>
          </ui-form-field>
          <ui-form-field [label]="amountLabel()">
            <input uiInput type="number" min="0.01" step="0.01" formControlName="amount" />
          </ui-form-field>
          <ui-form-field i18n-label="@@movement.category" label="Category"
                         i18n-hint="@@movement.categoryHint" hint="Optional. Create categories in the Categories page.">
            <select uiInput formControlName="categoryId">
              <option value="" i18n="@@movement.uncategorized">Uncategorized</option>
              @for (category of categories(); track category.id) {
                <option [value]="category.id">{{ category.name }}</option>
              }
            </select>
          </ui-form-field>
          <ui-form-field i18n-label="@@movement.description" label="Description">
            <input uiInput formControlName="description" maxlength="500" />
          </ui-form-field>
          <app-tag-picker [(selected)]="tagIds" />
          <ui-form-field i18n-label="@@ui.when" label="When">
            <ui-datetime-input formControlName="occurredAt" />
          </ui-form-field>
          @if (editing) {
            <ui-reason-field formControlName="reason" />
          }
        </div>
        <div dialog-actions class="contents">
          <button uiButton variant="secondary" type="button" (click)="ref.close()" i18n="@@ui.cancel">Cancel</button>
          <button uiButton type="submit" [disabled]="form.invalid" [loading]="saving()" i18n="@@ui.save">Save</button>
        </div>
      </ui-dialog>
    </form>
  `,
})
export class MovementDialog {
  private readonly api = inject(LedgerApi);
  private readonly data = inject<MovementDialogData>(DIALOG_DATA);
  protected readonly kind: MovementKind = typeof this.data === 'string' ? this.data : this.data.kind;
  protected readonly editing: Transaction | null = typeof this.data === 'string' ? null : this.data.edit;
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);
  protected readonly saving = signal(false);
  protected readonly tagIds = signal<string[]>(this.editing?.tags.map((t) => t.id) ?? []);

  protected readonly heading = this.editing
    ? this.kind === 'income'
      ? $localize`:@@movement.editIncomeTitle:Correct income`
      : $localize`:@@movement.editExpenseTitle:Correct expense`
    : this.kind === 'income'
      ? $localize`:@@movement.incomeTitle:Record income`
      : $localize`:@@movement.expenseTitle:Record expense`;

  protected readonly wallets = rxResource({ stream: () => this.api.wallets() });
  private readonly allCategories = rxResource({ stream: () => this.api.categories() });

  protected readonly categories = computed(() =>
    (this.allCategories.value() ?? []).filter((c) => c.type === (this.kind === 'income' ? 'Income' : 'Expense')),
  );

  protected readonly form = inject(NonNullableFormBuilder).group({
    walletId: ['', Validators.required],
    amount: [null as number | null, [Validators.required, Validators.min(0.01)]],
    categoryId: [''],
    description: [''],
    occurredAt: [nowIso(), Validators.required],
    reason: ['', this.editing ? [Validators.required, Validators.pattern(/\S/)] : []],
  });

  private readonly walletId = toSignal(this.form.controls.walletId.valueChanges, { initialValue: '' });

  protected readonly amountLabel = computed(() => {
    const currency = this.wallets.value()?.find((w) => w.id === this.walletId())?.currency;
    return currency ? $localize`:@@movement.amountIn:Amount (${currency}:currency:)` : $localize`:@@movement.amount:Amount`;
  });

  constructor() {
    if (this.editing) this.form.patchValue(movementValues(this.editing));
  }

  protected async save(): Promise<void> {
    if (this.form.invalid) return;

    const value = this.form.getRawValue();
    const body = {
      walletId: value.walletId,
      amount: value.amount!,
      categoryId: value.categoryId || null,
      description: value.description.trim() || null,
      occurredAt: value.occurredAt,
    };

    this.saving.set(true);

    try {
      if (this.editing) {
        // Tags belong to every version: first them, so a failure can be retried on the current one.
        await firstValueFrom(this.api.setTransactionTags(this.editing.id, this.tagIds()));
        await firstValueFrom(this.api.reviseTransaction(this.editing.id, { ...body, reason: value.reason.trim() }));
      } else {
        const tagged = { ...body, tagIds: this.tagIds() };
        await firstValueFrom(this.kind === 'income' ? this.api.recordIncome(tagged) : this.api.recordExpense(tagged));
      }
      this.ref.close(true);
    } catch {
      this.saving.set(false);
    }
  }
}

/** The form values of an existing income or expense, read from its postings. */
function movementValues(transaction: Transaction) {
  const wallet = transaction.postings.find((p) => p.walletId);

  return {
    walletId: wallet?.walletId ?? '',
    amount: wallet ? Math.abs(wallet.amount) : null,
    categoryId: transaction.postings.find((p) => p.categoryId)?.categoryId ?? '',
    description: transaction.description ?? '',
    occurredAt: transaction.occurredAt,
  };
}
