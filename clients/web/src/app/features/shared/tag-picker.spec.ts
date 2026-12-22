import { TestBed } from '@angular/core/testing';
import { of } from 'rxjs';
import { LedgerApi } from '../../core/api/ledger-api';
import { TagPicker } from './tag-picker';

describe('TagPicker', () => {
  const createTag = vi.fn(() => of({ id: 'new' }));

  async function render() {
    createTag.mockClear();
    TestBed.configureTestingModule({
      providers: [
        { provide: LedgerApi, useValue: { tags: () => of([{ id: 'rome', name: 'Rome', count: 0, totals: [] }]), createTag } },
      ],
    });
    const fixture = TestBed.createComponent(TagPicker);
    await fixture.whenStable();
    const element = fixture.nativeElement as HTMLElement;

    return {
      fixture,
      picker: fixture.componentInstance,
      chip: () => element.querySelector<HTMLButtonElement>('button[aria-pressed]')!,
      async add(name: string) {
        const input = element.querySelector('input')!;
        input.value = name;
        input.dispatchEvent(new Event('input'));
        input.dispatchEvent(new KeyboardEvent('keydown', { key: 'Enter' }));
        await fixture.whenStable();
      },
    };
  }

  it('chooses and removes a tag', async () => {
    const { fixture, picker, chip } = await render();

    chip().click();
    await fixture.whenStable();
    expect(picker.selected()).toEqual(['rome']);
    expect(chip().getAttribute('aria-pressed')).toBe('true');

    chip().click();
    expect(picker.selected()).toEqual([]);
  });

  it('creates a new tag and chooses it', async () => {
    const { picker, add } = await render();

    await add('  Beach ');
    expect(createTag).toHaveBeenCalledWith('Beach');
    expect(picker.selected()).toEqual(['new']);
  });

  it('chooses the tag I already have instead of creating it twice', async () => {
    const { picker, add } = await render();

    await add('rome');
    expect(createTag).not.toHaveBeenCalled();
    expect(picker.selected()).toEqual(['rome']);
  });
});
