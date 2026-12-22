import { DIALOG_DATA, DialogRef } from '@angular/cdk/dialog';
import { ChangeDetectionStrategy, Component, inject, signal } from '@angular/core';
import { firstValueFrom } from 'rxjs';
import { LedgerApi } from '../../core/api/ledger-api';
import { Transaction } from '../../core/api/models';
import { transactionKindLabel } from '../../core/i18n/labels';
import { Button, DialogLayout } from '../../ui';
import { TagPicker } from './tag-picker';

/** Changes the tags of an income, an expense or my part of a split. Closes with true when saved. */
@Component({
  selector: 'app-tags-dialog',
  imports: [DialogLayout, Button, TagPicker],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-dialog [heading]="heading">
      <app-tag-picker [(selected)]="tagIds" />
      <div dialog-actions class="contents">
        <button uiButton variant="secondary" type="button" (click)="ref.close()" i18n="@@ui.cancel">Cancel</button>
        <button uiButton type="button" [loading]="saving()" (click)="save()" i18n="@@ui.save">Save</button>
      </div>
    </ui-dialog>
  `,
})
export class TagsDialog {
  private readonly api = inject(LedgerApi);
  private readonly transaction = inject<Transaction>(DIALOG_DATA);
  protected readonly ref = inject<DialogRef<boolean>>(DialogRef);
  protected readonly heading = this.transaction.description || transactionKindLabel(this.transaction.kind);
  protected readonly tagIds = signal(this.transaction.tags.map((t) => t.id));
  protected readonly saving = signal(false);

  protected async save(): Promise<void> {
    this.saving.set(true);

    try {
      await firstValueFrom(this.api.setTransactionTags(this.transaction.id, this.tagIds()));
      this.ref.close(true);
    } catch {
      this.saving.set(false);
    }
  }
}
