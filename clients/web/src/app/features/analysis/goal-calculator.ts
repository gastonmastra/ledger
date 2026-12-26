import { DatePipe } from '@angular/common';
import { ChangeDetectionStrategy, Component, computed, inject, input, linkedSignal, signal } from '@angular/core';
import { FormsModule } from '@angular/forms';
import { MASK, PrivacyService } from '../../core/privacy/privacy.service';
import { FormField, Input } from '../../ui';
import { goalResult } from './goal';

/** "When will I have X?" Nothing is saved: it is only a calculation. */
@Component({
  selector: 'app-goal-calculator',
  imports: [FormsModule, DatePipe, FormField, Input],
  changeDetection: ChangeDetectionStrategy.OnPush,
  template: `
    <h3 class="mb-3 text-sm font-medium" i18n="@@analysis.goalTitle">When will I have that money?</h3>
    <div class="grid items-end gap-3 sm:grid-cols-3">
      <ui-form-field label="{{ targetLabel }} ({{ currency() }})">
        @if (privacy.hidden()) {
          <input uiInput type="text" disabled [value]="target() === null ? '' : mask" />
        } @else {
          <input uiInput type="number" inputmode="decimal" min="0" step="0.01" [ngModel]="target()" (ngModelChange)="target.set($event)" />
        }
      </ui-form-field>
      <ui-form-field label="{{ savedLabel }} ({{ currency() }})">
        @if (privacy.hidden()) {
          <input uiInput type="text" disabled [value]="saved() === null ? '' : mask" />
        } @else {
          <input uiInput type="number" inputmode="decimal" min="0" step="0.01" [ngModel]="saved()" (ngModelChange)="saved.set($event)" />
        }
      </ui-form-field>
      <ui-form-field label="{{ monthlyLabel }} ({{ currency() }})">
        @if (privacy.hidden()) {
          <input uiInput type="text" disabled [value]="monthly() === null ? '' : mask" />
        } @else {
          <input uiInput type="number" inputmode="decimal" step="0.01" [ngModel]="monthly()" (ngModelChange)="monthly.set($event)" />
        }
      </ui-form-field>
    </div>

    <p class="mt-3 text-sm" aria-live="polite">
      @let goal = result();
      @switch (goal?.status) {
        @case ('reached') {
          <span class="text-success" i18n="@@analysis.goalReached">You already have it.</span>
        }
        @case ('never') {
          <span class="text-danger" i18n="@@analysis.goalNever">You will not get there at this pace.</span>
        }
        @case ('months') {
          @if (goal?.status === 'months') {
            <strong><ng-container i18n="@@analysis.goalMonths">{goal.months, plural, =1 {In 1 month} other {In {{ goal.months }} months}}</ng-container></strong>:
            {{ goal.date | date: 'MMMM y' }}
          }
        }
        @default {
          <span class="text-muted" i18n="@@analysis.goalHint">Write how much you need. Change what you save each month to try other plans.</span>
        }
      }
    </p>
  `,
})
export class GoalCalculator {
  protected readonly privacy = inject(PrivacyService);
  protected readonly mask = MASK;

  readonly currency = input.required<string>();
  /** Average savings of the last complete months; null without history. */
  readonly average = input.required<number | null>();

  protected readonly targetLabel = $localize`:@@analysis.goalTarget:I need`;
  protected readonly savedLabel = $localize`:@@analysis.goalSaved:Already saved`;
  protected readonly monthlyLabel = $localize`:@@analysis.goalMonthly:Saved each month`;

  protected readonly target = signal<number | null>(null);
  protected readonly saved = signal<number | null>(null);
  /** Starts with the average; it can be changed to try "what if I save more". */
  protected readonly monthly = linkedSignal(() => this.average());

  protected readonly result = computed(() => goalResult(this.target(), this.saved(), this.monthly()));
}
