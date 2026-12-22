import { ChangeDetectionStrategy, Component, inject } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { Router } from '@angular/router';
import { firstValueFrom } from 'rxjs';
import { LedgerApi } from '../../core/api/ledger-api';
import { Tag } from '../../core/api/models';
import { DataChanges } from '../../core/data-changes';
import { ToastService } from '../../core/notifications/toast.service';
import { ActionsMenu, Button, Card, ConfirmService, DialogService, EmptyState, Icon, MenuAction, MoneyPipe, PageHeader, RowAction, Spinner, Table } from '../../ui';
import { NameDialog, NameDialogData } from '../shared/name-dialog';
import { TAG_NAME_MAX_LENGTH } from '../shared/tag-picker';

/** My tags (e.g. a trip) with what I spent and earned in each. */
@Component({
  selector: 'app-tags-page',
  imports: [PageHeader, Card, Table, Button, Icon, EmptyState, Spinner, ActionsMenu, MoneyPipe, RowAction],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <ui-page-header i18n-heading="@@tags.title" heading="Tags"
                    i18n-subtitle="@@tags.subtitle" subtitle="Mark income, expenses and splits to see them together, like everything a trip cost you. Only you see your tags.">
      <button uiButton type="button" (click)="create()">
        <ui-icon name="plus" size="sm" /><ng-container i18n="@@tags.new">New tag</ng-container>
      </button>
    </ui-page-header>

    <ui-card [padded]="false">
      @if (tags.isLoading() && !tags.value()) {
        <div class="flex justify-center py-10"><ui-spinner /></div>
      } @else if (!tags.value()?.length) {
        <ui-empty-state i18n-message="@@tags.empty" message="No tags yet." />
      } @else {
        <ui-table>
          <thead>
            <tr>
              <th i18n="@@tags.name">Name</th>
              <th class="text-right" i18n="@@tags.count">Movements</th>
              <th class="text-right" i18n="@@tags.spent">Spent</th>
              <th class="text-right" i18n="@@tags.earned">Earned</th>
              <th><span class="sr-only" i18n="@@ui.actions">Actions</span></th>
            </tr>
          </thead>
          <tbody>
            @for (tag of tags.value(); track tag.id) {
              <tr uiRowAction (rowOpen)="show(tag)">
                <td class="font-medium">{{ tag.name }}</td>
                <td class="text-right tabular-nums">{{ tag.count }}</td>
                <td class="text-right tabular-nums">
                  @for (total of tag.totals; track total.currency) {
                    @if (total.expenses) {
                      <span class="block">{{ total.expenses | money: total.currency }}</span>
                    }
                  }
                </td>
                <td class="text-right tabular-nums">
                  @for (total of tag.totals; track total.currency) {
                    @if (total.income) {
                      <span class="block">{{ total.income | money: total.currency }}</span>
                    }
                  }
                </td>
                <td class="text-right"><ui-actions-menu [actions]="menu(tag)" /></td>
              </tr>
            }
          </tbody>
        </ui-table>
      }
    </ui-card>
  `,
})
export class TagsPage {
  private readonly api = inject(LedgerApi);
  private readonly changes = inject(DataChanges);
  private readonly dialogs = inject(DialogService);
  private readonly confirm = inject(ConfirmService);
  private readonly toasts = inject(ToastService);
  private readonly router = inject(Router);

  protected readonly tags = rxResource({
    params: () => this.changes.version(),
    stream: () => this.api.tags(),
  });

  protected menu(tag: Tag): MenuAction[] {
    return [
      { label: $localize`:@@tags.show:See transactions`, icon: 'list', run: () => this.show(tag) },
      { label: $localize`:@@ui.rename:Rename`, icon: 'pencil', run: () => this.rename(tag) },
      { label: $localize`:@@ui.delete:Delete`, icon: 'trash', run: () => this.remove(tag), danger: true },
    ];
  }

  protected show(tag: Tag): void {
    void this.router.navigate(['/transactions'], { queryParams: { tag: tag.id } });
  }

  protected async create(): Promise<void> {
    const name = await this.askName($localize`:@@tags.new:New tag`, '');
    if (!name) return;

    await firstValueFrom(this.api.createTag(name));
    this.toasts.success($localize`:@@tags.created:Tag created.`);
    this.changes.notify();
  }

  protected async rename(tag: Tag): Promise<void> {
    const name = await this.askName($localize`:@@tags.rename:Rename tag`, tag.name);
    if (!name || name === tag.name) return;

    await firstValueFrom(this.api.renameTag(tag.id, name));
    this.changes.notify();
  }

  protected async remove(tag: Tag): Promise<void> {
    const confirmed = await this.confirm.confirm({
      title: $localize`:@@tags.deleteTitle:Delete tag`,
      message: $localize`:@@tags.deleteMessage:"${tag.name}:name:" is removed from everything that had it. The transactions stay as they are.`,
      confirmLabel: $localize`:@@ui.delete:Delete`,
      danger: true,
    });
    if (!confirmed) return;

    await firstValueFrom(this.api.deleteTag(tag.id));
    this.toasts.success($localize`:@@tags.deleted:Tag deleted.`);
    this.changes.notify();
  }

  private askName(title: string, value: string): Promise<string | undefined> {
    return this.dialogs.open<string, NameDialogData>(NameDialog, {
      title,
      label: $localize`:@@tags.name:Name`,
      value,
      maxLength: TAG_NAME_MAX_LENGTH,
    });
  }
}
