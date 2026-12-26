import { HttpErrorResponse, provideHttpClient, withInterceptors } from '@angular/common/http';
import { HttpTestingController, provideHttpClientTesting } from '@angular/common/http/testing';
import { TestBed } from '@angular/core/testing';
import { firstValueFrom } from 'rxjs';
import { ToastService } from '../notifications/toast.service';
import { apiErrorInterceptor } from './http-interceptors';
import { LedgerApi } from './ledger-api';

describe('apiErrorInterceptor', () => {
  let api: LedgerApi;
  let http: HttpTestingController;
  let toasts: ToastService;

  beforeEach(() => {
    TestBed.configureTestingModule({
      providers: [provideHttpClient(withInterceptors([apiErrorInterceptor])), provideHttpClientTesting()],
    });
    api = TestBed.inject(LedgerApi);
    http = TestBed.inject(HttpTestingController);
    toasts = TestBed.inject(ToastService);
  });

  it('translates the error of a failed download, which comes as a Blob', async () => {
    const download = firstValueFrom(api.reportFileContent('r1')).catch((error: unknown) => error);
    http
      .expectOne('/api/report-files/r1/content')
      .flush(new Blob([JSON.stringify({ code: 'report.expired', detail: 'x' })]), { status: 400, statusText: 'Bad Request' });

    const error = (await download) as HttpErrorResponse;

    expect(error.status).toBe(400);
    expect(error.error.code).toBe('report.expired');
    expect(toasts.toasts().map((t) => t.message)).toEqual(['The report has expired. Request it again.']);
  });

  it('shows no toast while polling a report', async () => {
    const poll = firstValueFrom(api.reportFile('r1')).catch((error: unknown) => error);
    http.expectOne('/api/report-files/r1').flush(null, { status: 500, statusText: 'Server error' });

    expect(((await poll) as HttpErrorResponse).status).toBe(500);
    expect(toasts.toasts()).toEqual([]);
  });
});
