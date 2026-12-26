import { LOCALE_ID, Pipe, PipeTransform, inject } from '@angular/core';
import { PrivacyService, maskNumber } from '../../core/privacy/privacy.service';

/** 0.25 → "25%" ("•••••%" with "hide amounts" on); "—" when there is nothing to compare with. Not pure, like `money`. */
@Pipe({ name: 'ratio', pure: false })
export class RatioPipe implements PipeTransform {
  private readonly privacy = inject(PrivacyService);
  private readonly locale = inject(LOCALE_ID);
  private readonly plain = new Intl.NumberFormat(this.locale, { style: 'percent', maximumFractionDigits: 0 });
  private readonly signed = new Intl.NumberFormat(this.locale, {
    style: 'percent',
    maximumFractionDigits: 0,
    signDisplay: 'exceptZero',
  });

  transform(ratio: number | null, signed = false): string {
    if (ratio === null) return '—';

    const format = signed ? this.signed : this.plain;
    return this.privacy.hidden() ? maskNumber(format, ratio) : format.format(ratio);
  }
}
