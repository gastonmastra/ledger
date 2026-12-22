import { ChangeDetectionStrategy, Component, computed, inject, model, signal } from '@angular/core';
import { rxResource } from '@angular/core/rxjs-interop';
import { firstValueFrom } from 'rxjs';
import { LedgerApi } from '../../core/api/ledger-api';
import { Button, Icon, Input } from '../../ui';

export const TAG_NAME_MAX_LENGTH = 100;

/** Chooses any number of my tags; a new one can be created right there. */
@Component({
  selector: 'app-tag-picker',
  imports: [Button, Icon, Input],
  changeDetection: ChangeDetectionStrategy.OnPush,
  host: { class: 'block' },
  template: `
    <fieldset class="grid gap-2">
      <legend class="mb-1.5 text-sm font-medium" i18n="@@tags.title">Tags</legend>
      @if (tags.value()?.length) {
        <div class="flex flex-wrap gap-2">
          @for (tag of tags.value(); track tag.id) {
            <button type="button" class="cursor-pointer rounded-full border px-3 py-1 text-sm"
                    [attr.aria-pressed]="isSelected(tag.id)"
                    [class]="isSelected(tag.id) ? 'border-primary bg-primary text-primary-foreground' : 'border-border text-muted hover:text-foreground'"
                    (click)="toggle(tag.id)">{{ tag.name }}</button>
          }
        </div>
      }
      <div class="flex gap-2">
        <!-- Enter creates the tag instead of sending the form around it. -->
        <input uiInput #name [value]="newName()" (input)="newName.set(name.value)" (keydown.enter)="$event.preventDefault(); create()"
               [attr.maxlength]="maxLength" i18n-placeholder="@@tags.newPlaceholder" placeholder="New tag, e.g. Trip to Rome"
               i18n-aria-label="@@tags.newName" aria-label="New tag name" />
        <button uiButton variant="secondary" type="button" [disabled]="!canCreate()" [loading]="creating()" (click)="create()">
          <ui-icon name="plus" size="sm" /><ng-container i18n="@@tags.add">Add tag</ng-container>
        </button>
      </div>
      <p class="text-xs text-muted" i18n="@@tags.private">Only you see your tags.</p>
    </fieldset>
  `,
})
export class TagPicker {
  private readonly api = inject(LedgerApi);

  /** Ids of the chosen tags. */
  readonly selected = model<string[]>([]);

  protected readonly maxLength = TAG_NAME_MAX_LENGTH;
  protected readonly tags = rxResource({ stream: () => this.api.tags() });
  protected readonly newName = signal('');
  protected readonly creating = signal(false);
  protected readonly canCreate = computed(() => !!this.newName().trim() && !this.creating());

  protected isSelected(id: string): boolean {
    return this.selected().includes(id);
  }

  protected toggle(id: string): void {
    this.selected.update((ids) => (ids.includes(id) ? ids.filter((i) => i !== id) : [...ids, id]));
  }

  /** Creates the tag and chooses it; the name of one I already have just chooses it. */
  protected async create(): Promise<void> {
    if (!this.canCreate()) return;

    const name = this.newName().trim();
    const existing = this.tags.value()?.find((t) => t.name.toLowerCase() === name.toLowerCase());
    this.creating.set(true);

    try {
      const id = existing?.id ?? (await firstValueFrom(this.api.createTag(name))).id;
      if (!this.isSelected(id)) this.toggle(id);
      this.newName.set('');
      if (!existing) this.tags.reload();
    } catch {
      // The error is shown by the HTTP interceptor; the name stays to correct it.
    } finally {
      this.creating.set(false);
    }
  }
}
